using FluentValidation;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Storefront.Addresses;

/// <summary>Arama sonucu bir adres adayı — henüz kaydedilmiş bir şey değil.</summary>
public sealed record AddressSuggestionDto(
    string DisplayName, double Longitude, double Latitude,
    string? Street, string? Neighborhood, string? District,
    string? City, string? Province, string? PostalCode);

/// <summary>
/// Serbest metin adresten koordinat adayları üretir.
///
/// <para>Teslimat ücreti mesafeye bağlı olduğu için adres tek başına yetmiyor; sipariş
/// koordinat olmadan ne fiyatlanabiliyor ne de sürücüye verilebiliyor.</para>
/// </summary>
public sealed record SearchDeliveryAddressQuery(string Query, int Limit = 5)
    : IRequest<IReadOnlyList<AddressSuggestionDto>>, IRequiresValidation;

public sealed class SearchDeliveryAddressValidator : AbstractValidator<SearchDeliveryAddressQuery>
{
    public SearchDeliveryAddressValidator()
    {
        // Üç harften kısa sorgu, sağlayıcıya gitmeye değmeyecek kadar geniş sonuç döndürüyor.
        RuleFor(x => x.Query).NotEmpty().WithMessage("Aranacak adres zorunludur.")
            .MinimumLength(3).WithMessage("En az 3 harf yazın.")
            .MaximumLength(250);

        RuleFor(x => x.Limit).InclusiveBetween(1, 10);
    }
}

internal sealed class SearchDeliveryAddressHandler(IGeocodingService geocoding)
    : IRequestHandler<SearchDeliveryAddressQuery, IReadOnlyList<AddressSuggestionDto>>
{
    public async ValueTask<IReadOnlyList<AddressSuggestionDto>> Handle(
        SearchDeliveryAddressQuery request, CancellationToken cancellationToken)
    {
        var results = await geocoding.ForwardAsync(request.Query.Trim(), request.Limit, cancellationToken);

        return results.Select(r => new AddressSuggestionDto(
            r.DisplayName, r.Longitude, r.Latitude,
            r.Street, r.Neighborhood, r.District,
            r.City, r.Province, r.PostalCode)).ToList();
    }
}

/// <summary>
/// Seçilen adresi teslimat noktası olarak kaydeder ve teklif/ödeme adımlarının kullandığı
/// <see cref="Place"/> kimliğini döndürür.
///
/// <para><b>Koordinatı istemci gönderiyor.</b> Bunun sebebi haritadan iğne sürükleyerek
/// düzeltme: coğrafi kodlama Türkiye'de kapı numarasını sık ıskalıyor ve müşterinin
/// konumu düzeltebilmesi gerekiyor. Koordinatı küçülterek teslimat ücretini düşürmek
/// teoride mümkün ama kendi kendini bozan bir hile — sürücü o koordinata gidiyor, yani
/// yalan söyleyen kişi yükünü yanlış yere ısmarlamış oluyor.</para>
/// </summary>
public sealed record CreateDeliveryAddressCommand(
    string Label,
    string DisplayName,
    double Longitude,
    double Latitude,
    string? Street = null,
    string? Neighborhood = null,
    string? District = null,
    string? City = null,
    string? Province = null,
    string? PostalCode = null,
    string? Building = null,
    string? Phone = null,
    Guid? CustomerId = null)
    : IRequest<DeliveryAddressResult>, IRequiresValidation;

public sealed record DeliveryAddressResult(Guid PlaceId, string PublicId, string DisplayName);

public sealed class CreateDeliveryAddressValidator : AbstractValidator<CreateDeliveryAddressCommand>
{
    public CreateDeliveryAddressValidator()
    {
        RuleFor(x => x.Label).NotEmpty().WithMessage("Adres başlığı zorunludur.").MaximumLength(120);
        RuleFor(x => x.DisplayName).NotEmpty().WithMessage("Adres zorunludur.").MaximumLength(500);

        // Sıfır/sıfır (Gine Körfezi) koordinatsız bir kaydın tipik izi: teklif buradan
        // hesaplanırsa ücret gerçekçi olmayacak kadar yüksek çıkar ve sipariş kaybedilir.
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).WithMessage("Boylam geçersiz.");
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).WithMessage("Enlem geçersiz.");
        RuleFor(x => x).Must(x => Math.Abs(x.Longitude) > 0.0001 || Math.Abs(x.Latitude) > 0.0001)
            .WithMessage("Adresin konumu alınamadı — haritadan seçin.");

        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.Building).MaximumLength(120);
    }
}

internal sealed class CreateDeliveryAddressHandler(IApplicationDbContext db)
    : IRequestHandler<CreateDeliveryAddressCommand, DeliveryAddressResult>
{
    public async ValueTask<DeliveryAddressResult> Handle(
        CreateDeliveryAddressCommand request, CancellationToken cancellationToken)
    {
        var address = new PlaceAddress(
            Street1: request.Street,
            Neighborhood: request.Neighborhood,
            District: request.District,
            City: request.City,
            Province: request.Province,
            PostalCode: request.PostalCode,
            Building: request.Building,
            Country: "TR");

        var place = Place.Create(request.Label.Trim(), address, type: "delivery", phone: request.Phone?.Trim());
        place.SetLocation(request.Longitude, request.Latitude);

        db.Places.Add(place);
        await db.SaveChangesAsync(cancellationToken);

        return new DeliveryAddressResult(place.Id, place.PublicId, request.DisplayName.Trim());
    }
}
