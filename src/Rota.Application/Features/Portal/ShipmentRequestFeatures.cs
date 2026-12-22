using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Portal;

/// <summary>Portalda listelenen taşıma talebi.</summary>
public sealed record ShipmentRequestDto(
    Guid Id, string PublicId, string Status, string StatusLabel,
    string PickupAddress, string DropoffAddress, string CargoDescription,
    DateTime? RequestedPickupAt, double? WeightKg, int? PieceCount,
    string? Notes, string? RejectionReason, Guid? OrderId, DateTime? Created);

// ── Oluşturma ───────────────────────────────────────────────────────────────

/// <summary>
/// Müşterinin taşıma talebi.
///
/// <para><c>CustomerId</c> istekte taşınmıyor; uç onu oturumdan koyuyor. Talep gövdesinde
/// olsaydı müşteri başkasının adına talep açabilirdi.</para>
/// </summary>
public sealed record CreateShipmentRequestCommand(
    Guid CustomerId, string PickupAddress, string DropoffAddress, string CargoDescription,
    string? PickupContact, string? DropoffContact, DateTime? RequestedPickupAt,
    double? WeightKg, int? PieceCount, string? Notes)
    : IRequest<Guid>, IRequiresValidation;

internal sealed class CreateShipmentRequestValidator : AbstractValidator<CreateShipmentRequestCommand>
{
    public CreateShipmentRequestValidator()
    {
        RuleFor(x => x.PickupAddress).NotEmpty().WithMessage("Alım adresini girin.")
            .MaximumLength(500);

        RuleFor(x => x.DropoffAddress).NotEmpty().WithMessage("Teslim adresini girin.")
            .MaximumLength(500);

        RuleFor(x => x.CargoDescription).NotEmpty().WithMessage("Yükün ne olduğunu yazın.")
            .MaximumLength(500);

        RuleFor(x => x.WeightKg).GreaterThan(0).When(x => x.WeightKg is not null)
            .WithMessage("Ağırlık sıfırdan büyük olmalı.");

        RuleFor(x => x.PieceCount).GreaterThan(0).When(x => x.PieceCount is not null)
            .WithMessage("Parça adedi sıfırdan büyük olmalı.");

        // Geçmişe alım talebi operasyonda karşılığı olmayan bir kayıt üretir.
        RuleFor(x => x.RequestedPickupAt)
            .GreaterThan(_ => DateTime.UtcNow.Date)
            .When(x => x.RequestedPickupAt is not null)
            .WithMessage("Alım tarihi bugünden önce olamaz.");
    }
}

internal sealed class CreateShipmentRequestHandler(IApplicationDbContext db)
    : IRequestHandler<CreateShipmentRequestCommand, Guid>
{
    public async ValueTask<Guid> Handle(
        CreateShipmentRequestCommand request, CancellationToken cancellationToken)
    {
        var entity = ShipmentRequest.Create(
            request.CustomerId, request.PickupAddress, request.DropoffAddress,
            request.CargoDescription, request.PickupContact, request.DropoffContact,
            request.RequestedPickupAt, request.WeightKg, request.PieceCount, request.Notes);

        db.ShipmentRequests.Add(entity);
        await db.SaveChangesAsync(cancellationToken);

        return entity.Id;
    }
}

// ── Müşterinin kendi talepleri ──────────────────────────────────────────────

public sealed record GetMyShipmentRequestsQuery(Guid CustomerId)
    : IRequest<IReadOnlyList<ShipmentRequestDto>>;

internal sealed class GetMyShipmentRequestsHandler(IApplicationDbContext db)
    : IRequestHandler<GetMyShipmentRequestsQuery, IReadOnlyList<ShipmentRequestDto>>
{
    public async ValueTask<IReadOnlyList<ShipmentRequestDto>> Handle(
        GetMyShipmentRequestsQuery request, CancellationToken cancellationToken)
    {
        var rows = await db.ShipmentRequests.AsNoTracking()
            .Where(r => r.CustomerId == request.CustomerId)
            .OrderByDescending(r => r.Created)
            .ToListAsync(cancellationToken);

        return rows.Select(Map).ToList();
    }

    internal static ShipmentRequestDto Map(ShipmentRequest r) => new(
        r.Id, r.PublicId, r.Status.ToString(), StatusLabel(r.Status),
        r.PickupAddress, r.DropoffAddress, r.CargoDescription,
        r.RequestedPickupAt, r.WeightKg, r.PieceCount,
        r.Notes, r.RejectionReason, r.OrderId, r.Created);

    internal static string StatusLabel(ShipmentRequestStatus status) => status switch
    {
        ShipmentRequestStatus.Pending => "Değerlendiriliyor",
        ShipmentRequestStatus.Converted => "Kabul edildi",
        ShipmentRequestStatus.Rejected => "Reddedildi",
        ShipmentRequestStatus.Canceled => "İptal edildi",
        _ => status.ToString(),
    };
}

// ── Müşterinin iptali ───────────────────────────────────────────────────────

/// <summary>
/// Müşteri kendi talebini geri çeker. Sahiplik burada doğrulanıyor: başkasının talebinin
/// kimliğini yazan biri hiçbir şey değiştiremiyor.
/// </summary>
public sealed record CancelShipmentRequestCommand(Guid Id, Guid CustomerId) : IRequest<bool>;

internal sealed class CancelShipmentRequestHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<CancelShipmentRequestCommand, bool>
{
    public async ValueTask<bool> Handle(
        CancelShipmentRequestCommand request, CancellationToken cancellationToken)
    {
        var entity = await db.ShipmentRequests
            .FirstOrDefaultAsync(
                r => r.Id == request.Id && r.CustomerId == request.CustomerId, cancellationToken);

        // Taşıyıcı karar verdiyse geri çekilemiyor; domain bunu zaten reddediyor ama
        // kullanıcıya 500 yerine "olmadı" demek için burada da bakılıyor.
        if (entity is null || entity.Status != ShipmentRequestStatus.Pending) return false;

        entity.CancelByCustomer(dateTime.Now);
        await db.SaveChangesAsync(cancellationToken);

        return true;
    }
}
