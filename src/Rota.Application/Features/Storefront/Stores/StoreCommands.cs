using System.Security.Cryptography;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Storefront.Stores;

/// <summary>
/// Mağaza public anahtarı üretir (<c>store_...</c>). Sır değildir — istemci uygulamalara gömülür ve
/// yalnızca mağazayı <i>tanımlar</i>; yetkilendirme müşteri oturumundan gelir. Yine de tahmin
/// edilememesi için kriptografik rastgelelik kullanılır.
/// </summary>
internal static class StoreKeyGenerator
{
    public static string New() =>
        "store_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(18))
            .Replace("+", "").Replace("/", "").Replace("=", "");
}

public sealed record CreateStoreCommand(
    string Name, string? Description = null, string Currency = "TRY",
    string TimeZoneId = "Europe/Istanbul", string? PodMethod = null, Guid? OrderConfigId = null,
    bool Online = true, string? Options = null)
    : IRequest<CreateStoreResult>, IRequiresValidation;

/// <summary>Anahtar yalnızca burada döner — konsolda mağaza ayarlarından tekrar okunabilir.</summary>
public sealed record CreateStoreResult(Guid Id, string PublicId, string Key);

public sealed class CreateStoreValidator : AbstractValidator<CreateStoreCommand>
{
    public CreateStoreValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Mağaza adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Currency).NotEmpty().Length(3).WithMessage("Para birimi 3 harfli olmalıdır (ör. TRY).");
    }
}

internal sealed class CreateStoreHandler(IApplicationDbContext db)
    : IRequestHandler<CreateStoreCommand, CreateStoreResult>
{
    public async ValueTask<CreateStoreResult> Handle(CreateStoreCommand request, CancellationToken cancellationToken)
    {
        var store = Store.Create(
            request.Name, StoreKeyGenerator.New(), request.Description, request.Currency,
            request.TimeZoneId, request.PodMethod, request.OrderConfigId, request.Online);

        if (!string.IsNullOrWhiteSpace(request.Options)) store.SetOptions(request.Options);

        db.Stores.Add(store);
        await db.SaveChangesAsync(cancellationToken);
        return new CreateStoreResult(store.Id, store.PublicId, store.Key);
    }
}

public sealed record UpdateStoreCommand(
    Guid Id, string Name, string? Description, string Currency, string TimeZoneId,
    string? PodMethod, bool Online, Guid? OrderConfigId = null, string? Options = null)
    : IRequest<bool>, IRequiresValidation;

public sealed class UpdateStoreValidator : AbstractValidator<UpdateStoreCommand>
{
    public UpdateStoreValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Mağaza adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Currency).NotEmpty().Length(3).WithMessage("Para birimi 3 harfli olmalıdır (ör. TRY).");
    }
}

internal sealed class UpdateStoreHandler(IApplicationDbContext db) : IRequestHandler<UpdateStoreCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateStoreCommand request, CancellationToken cancellationToken)
    {
        var store = await db.Stores.FirstOrDefaultAsync(s => s.Id == request.Id, cancellationToken);
        if (store is null) return false;

        store.Update(request.Name, request.Description, request.Currency, request.TimeZoneId, request.PodMethod);
        store.SetOnline(request.Online);
        store.SetOrderConfig(request.OrderConfigId);
        if (request.Options is not null) store.SetOptions(request.Options);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteStoreCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteStoreHandler(IApplicationDbContext db) : IRequestHandler<DeleteStoreCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteStoreCommand request, CancellationToken cancellationToken)
    {
        var store = await db.Stores.FirstOrDefaultAsync(s => s.Id == request.Id, cancellationToken);
        if (store is null) return false;

        db.Stores.Remove(store);   // interceptor soft-delete uygular
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Şubeler ve çalışma saatleri ─────────────────────────────────────────────────

public sealed record CreateStoreLocationCommand(Guid StoreId, Guid PlaceId, string Name)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateStoreLocationValidator : AbstractValidator<CreateStoreLocationCommand>
{
    public CreateStoreLocationValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty().WithMessage("Mağaza zorunludur.");
        RuleFor(x => x.PlaceId).NotEmpty().WithMessage("Adres (Place) zorunludur.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Şube adı zorunludur.").MaximumLength(256);
    }
}

internal sealed class CreateStoreLocationHandler(IApplicationDbContext db)
    : IRequestHandler<CreateStoreLocationCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateStoreLocationCommand request, CancellationToken cancellationToken)
    {
        var location = StoreLocation.Create(request.StoreId, request.PlaceId, request.Name);
        db.StoreLocations.Add(location);
        await db.SaveChangesAsync(cancellationToken);
        return location.Id;
    }
}

public sealed record DeleteStoreLocationCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteStoreLocationHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteStoreLocationCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteStoreLocationCommand request, CancellationToken cancellationToken)
    {
        var location = await db.StoreLocations.FirstOrDefaultAsync(l => l.Id == request.Id, cancellationToken);
        if (location is null) return false;

        db.StoreLocations.Remove(location);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

/// <summary>Bir şubenin haftalık çalışma saatlerini toptan değiştirir (eskiler silinir).</summary>
public sealed record SetStoreHoursCommand(Guid StoreLocationId, IReadOnlyList<StoreHourInput> Hours) : IRequest<int>;

public sealed record StoreHourInput(DayOfWeek DayOfWeek, TimeOnly Start, TimeOnly End);

internal sealed class SetStoreHoursHandler(IApplicationDbContext db) : IRequestHandler<SetStoreHoursCommand, int>
{
    public async ValueTask<int> Handle(SetStoreHoursCommand request, CancellationToken cancellationToken)
    {
        var existing = await db.StoreHours
            .Where(h => h.StoreLocationId == request.StoreLocationId)
            .ToListAsync(cancellationToken);
        db.StoreHours.RemoveRange(existing);

        foreach (var h in request.Hours)
            db.StoreHours.Add(StoreHour.Create(request.StoreLocationId, h.DayOfWeek, h.Start, h.End));

        await db.SaveChangesAsync(cancellationToken);
        return request.Hours.Count;
    }
}

/// <summary>
/// Mağazanın vitrin adresindeki kısa adını değiştirir.
///
/// <para>Tekillik <b>global</b>: vitrin, kiracıyı bilmeden gelen bir istekte mağazayı bu
/// addan çözüyor, dolayısıyla iki şirketin aynı kısa adı olamaz. Bu yüzden kontrol
/// kiracı süzgeci atlanarak yapılıyor — yalnızca kendi şirketine bakmak, başka bir
/// şirketin adını seçmeye izin verip vitrini çözülemez hâle getirirdi.</para>
/// </summary>
public sealed record ChangeStoreSlugCommand(Guid Id, string Slug) : IRequest<SlugChangeResult>;

public sealed record SlugChangeResult(bool Ok, string? Slug = null, string? Error = null)
{
    public static SlugChangeResult Fail(string error) => new(false, Error: error);
}

internal sealed class ChangeStoreSlugHandler(IApplicationDbContext db)
    : IRequestHandler<ChangeStoreSlugCommand, SlugChangeResult>
{
    public async ValueTask<SlugChangeResult> Handle(
        ChangeStoreSlugCommand request, CancellationToken cancellationToken)
    {
        var store = await db.Stores.FirstOrDefaultAsync(s => s.Id == request.Id, cancellationToken);
        if (store is null) return SlugChangeResult.Fail("Mağaza bulunamadı.");

        var desired = request.Slug?.Trim().ToLowerInvariant();

        if (string.Equals(store.Slug, desired, StringComparison.Ordinal))
            return new SlugChangeResult(true, store.Slug);

        var taken = await db.Stores.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(s => s.Slug == desired && s.Id != request.Id && s.Deleted == null, cancellationToken);

        if (taken) return SlugChangeResult.Fail("Bu kısa ad başka bir mağaza tarafından kullanılıyor.");

        try
        {
            store.ChangeSlug(request.Slug ?? "");
        }
        catch (ArgumentException ex)
        {
            return SlugChangeResult.Fail(ex.Message);
        }

        // Kontrolle kayıt arasında başka bir şirket aynı adı almış olabilir; benzersiz
        // indeks son sözü söylüyor ve mesaj kullanıcının anlayacağı hâle çevriliyor.
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return SlugChangeResult.Fail("Bu kısa ad az önce başkası tarafından alındı, başka bir ad deneyin.");
        }

        return new SlugChangeResult(true, store.Slug);
    }
}

/// <summary>
/// Mağazanın kendi vitrin alan adını belirler; boş verilirse kaldırılır.
///
/// <para>Alan adı tanımlıysa vitrin mağazayı doğrudan ondan çözüyor ve yol parçasına
/// gerek kalmıyor: müşteri <c>magaza.firmaniz.com</c> adresini kendi markası olarak
/// kullanabiliyor. CORS listesi de bu sütundan besleniyor, yani alan adı tanımlandığı
/// anda (en geç beş dakika içinde) API o adresten gelen isteklere açılıyor.</para>
/// </summary>
public sealed record ChangeStoreHostCommand(Guid Id, string? Host) : IRequest<HostChangeResult>;

public sealed record HostChangeResult(bool Ok, string? Host = null, string? Error = null)
{
    public static HostChangeResult Fail(string error) => new(false, Error: error);
}

internal sealed class ChangeStoreHostHandler(IApplicationDbContext db, IPlatformHosts platform)
    : IRequestHandler<ChangeStoreHostCommand, HostChangeResult>
{
    public async ValueTask<HostChangeResult> Handle(
        ChangeStoreHostCommand request, CancellationToken cancellationToken)
    {
        var store = await db.Stores.FirstOrDefaultAsync(s => s.Id == request.Id, cancellationToken);
        if (store is null) return HostChangeResult.Fail("Mağaza bulunamadı.");

        // Doğrulama ve normalleştirme alan modelinde: yapıştırılan "https://…/" biçimi
        // burada çıplak ana bilgisayar adına iniyor.
        try
        {
            store.SetHost(request.Host);
        }
        catch (ArgumentException ex)
        {
            return HostChangeResult.Fail(ex.Message);
        }

        if (store.Host is { } host)
        {
            // Platformun kendi adresleri kiracıya kapalı: ortak vitrinin alan adını kendi
            // mağazasına bağlayan bir kiracı, o adresten hizmet alan bütün diğer
            // mağazaların yerine geçerdi.
            if (platform.IsReserved(host))
                return HostChangeResult.Fail("Bu alan adı platforma ait, kullanılamaz.");

            // Tekillik global: vitrin kiracıyı bilmeden mağazayı bu addan çözüyor.
            // Portal alan adlarıyla da çakışamaz — ikisi aynı adı gösterirse hangi
            // uygulamanın açılacağı DNS'e kalırdı ve kiracılar birbirinin adresini
            // gölgeleyebilirdi.
            var takenByStore = await db.Stores.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(s => s.Host == host && s.Id != request.Id && s.Deleted == null, cancellationToken);

            var takenByPortal = await db.Companies.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(c => c.PortalHost == host && c.Deleted == null, cancellationToken);

            if (takenByStore || takenByPortal)
                return HostChangeResult.Fail("Bu alan adı başka bir kayda tanımlı.");
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return HostChangeResult.Fail("Bu alan adı az önce başkası tarafından alındı.");
        }

        return new HostChangeResult(true, store.Host);
    }
}
