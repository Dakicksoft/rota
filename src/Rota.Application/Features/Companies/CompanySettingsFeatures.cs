using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;

namespace Rota.Application.Features.Companies;

/// <summary>Şirket ayarları ekranının gösterdiği alanlar.</summary>
/// <param name="PublicId">Dış sistemlerde şirketi tanımlayan sabit kimlik; değiştirilemez.</param>
public sealed record CompanySettingsDto(
    Guid Id, string Name, string? TaxNumber, string PublicId,
    string Country, string Currency, string Timezone, string? PortalKey, string? PortalHost);

public sealed record GetCompanySettingsQuery : IRequest<CompanySettingsDto?>;

internal sealed class GetCompanySettingsHandler(
    IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<GetCompanySettingsQuery, CompanySettingsDto?>
{
    public async ValueTask<CompanySettingsDto?> Handle(
        GetCompanySettingsQuery request, CancellationToken cancellationToken)
    {
        // Company kiracı kökü olduğu için global süzgeç onu kapsamıyor; aktif şirket
        // açıkça kimlikle çekiliyor. Aksi hâlde sorgu bütün şirketleri görürdü.
        var companyId = currentUser.CompanyId;
        if (companyId is null) return null;

        return await db.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new CompanySettingsDto(
                c.Id, c.Name, c.TaxNumber, c.PublicId, c.Country, c.Currency, c.Timezone,
                c.PortalKey, c.PortalHost))
            .FirstOrDefaultAsync(cancellationToken);
    }
}

/// <summary>
/// Portal anahtarını üretir ya da yeniler.
///
/// <para>Yenileme mevcut portal oturumlarını düşürmüyor — oturumlar şirkete bağlı,
/// anahtara değil. Anahtar yalnızca portalın hangi kiracıya bakacağını söylüyor.</para>
/// </summary>
public sealed record RegeneratePortalKeyCommand : IRequest<string?>;

internal sealed class RegeneratePortalKeyHandler(
    IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<RegeneratePortalKeyCommand, string?>
{
    public async ValueTask<string?> Handle(
        RegeneratePortalKeyCommand request, CancellationToken cancellationToken)
    {
        var companyId = currentUser.CompanyId;
        if (companyId is null) return null;

        var company = await db.Companies
            .FirstOrDefaultAsync(c => c.Id == companyId, cancellationToken);

        if (company is null) return null;

        var key = company.RegeneratePortalKey();
        await db.SaveChangesAsync(cancellationToken);

        return key;
    }
}

/// <summary>Şirket ayarlarını günceller. Yalnızca sahip çağırabilir.</summary>
public sealed record UpdateCompanySettingsCommand(
    string Name, string TaxNumber, string Timezone) : IRequest<UpdateCompanySettingsResult>;

/// <summary>Şirket ayarlarını güncelleme sonucu.</summary>
/// <param name="Error">
/// Kullanıcıya gösterilecek hata. Null ise işlem başarılı.
/// </param>
public sealed record UpdateCompanySettingsResult(bool Updated, string? Error = null)
{
    public static readonly UpdateCompanySettingsResult Ok = new(true);
    public static UpdateCompanySettingsResult Fail(string error) => new(false, error);
}

internal sealed class UpdateCompanySettingsHandler(
    IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<UpdateCompanySettingsCommand, UpdateCompanySettingsResult>
{
    public async ValueTask<UpdateCompanySettingsResult> Handle(
        UpdateCompanySettingsCommand request, CancellationToken cancellationToken)
    {
        var companyId = currentUser.CompanyId;
        if (companyId is null)
            return UpdateCompanySettingsResult.Fail("Aktif şirket bulunamadı.");

        var company = await db.Companies
            .FirstOrDefaultAsync(c => c.Id == companyId, cancellationToken);

        if (company is null)
            return UpdateCompanySettingsResult.Fail("Şirket bulunamadı.");

        var taxNumber = request.TaxNumber?.Trim() ?? "";

        if (!TurkishIdentifiers.IsValidVkn(taxNumber))
            return UpdateCompanySettingsResult.Fail(
                "Vergi kimlik numarası geçerli değil. 10 haneli VKN'yi kontrol edin.");

        // VKN kiracıyı tanımlayan anahtar; başka bir şirkete aitse değiştirilemez.
        // Asıl koruma yine kısmi tekil indekste — buradaki sorgu kullanıcıya
        // veritabanı hatası yerine anlamlı bir mesaj verebilmek için.
        var taken = await db.Companies
            .AsNoTracking()
            .AnyAsync(c => c.TaxNumber == taxNumber && c.Id != companyId, cancellationToken);

        if (taken)
            return UpdateCompanySettingsResult.Fail(
                "Bu vergi kimlik numarası başka bir şirkete kayıtlı.");

        try
        {
            company.Rename(request.Name);
            company.SetTaxNumber(taxNumber);
            company.SetTimezone(request.Timezone);
        }
        catch (ArgumentException ex)
        {
            // Domain doğrulaması (boş unvan, tanınmayan saat dilimi) kullanıcı hatası;
            // 500 değil, alanı düzeltmesi için anlaşılır bir mesaj dönüyor.
            return UpdateCompanySettingsResult.Fail(ex.Message);
        }

        await db.SaveChangesAsync(cancellationToken);

        return UpdateCompanySettingsResult.Ok;
    }
}

/// <summary>
/// Şirkete özel portal alan adını belirler; boş verilirse kaldırılır.
///
/// <para>Tanımlıysa portal kiracıyı doğrudan ondan çözüyor ve müşteri kendi markasındaki
/// adresi kullanabiliyor. CORS listesi de bu sütundan besleniyor, yani alan adı
/// tanımlandığı anda API o adresten gelen isteklere açılıyor.</para>
///
/// <para>Yalnızca sahip çağırabiliyor: adres müşterinin markası ve değiştirmek
/// paylaşılmış bağlantıları kırıyor.</para>
/// </summary>
public sealed record SetPortalHostCommand(string? Host) : IRequest<PortalHostResult>;

public sealed record PortalHostResult(bool Ok, string? Host = null, string? Error = null)
{
    public static PortalHostResult Fail(string error) => new(false, Error: error);
}

internal sealed class SetPortalHostHandler(
    IApplicationDbContext db, ICurrentUserAccessor currentUser, IPlatformHosts platform)
    : IRequestHandler<SetPortalHostCommand, PortalHostResult>
{
    public async ValueTask<PortalHostResult> Handle(
        SetPortalHostCommand request, CancellationToken cancellationToken)
    {
        var companyId = currentUser.CompanyId;
        if (companyId is null) return PortalHostResult.Fail("Şirket bulunamadı.");

        var company = await db.Companies
            .FirstOrDefaultAsync(c => c.Id == companyId, cancellationToken);

        if (company is null) return PortalHostResult.Fail("Şirket bulunamadı.");

        try
        {
            company.SetPortalHost(request.Host);
        }
        catch (ArgumentException ex)
        {
            return PortalHostResult.Fail(ex.Message);
        }

        if (company.PortalHost is { } host)
        {
            // Platformun kendi adresleri kiracıya kapalı: ortak portal dağıtımının alan
            // adını kendi şirketine bağlayan bir kiracı, o adresten hizmet alan bütün
            // diğer müşterilerin yerine geçerdi.
            if (platform.IsReserved(host))
                return PortalHostResult.Fail("Bu alan adı platforma ait, kullanılamaz.");

            // Tekillik global: portal kiracıyı bilmeden bu addan çözüyor. Mağaza vitrin
            // adlarıyla da çakışamaz — ikisi aynı adı gösterirse hangi uygulamanın
            // açılacağı DNS'e kalırdı ve kiracılar birbirinin adresini gölgeleyebilirdi.
            var takenByCompany = await db.Companies.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(c => c.PortalHost == host && c.Id != companyId && c.Deleted == null,
                    cancellationToken);

            var takenByStore = await db.Stores.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(s => s.Host == host && s.Deleted == null, cancellationToken);

            if (takenByCompany || takenByStore)
                return PortalHostResult.Fail("Bu alan adı başka bir kayda tanımlı.");
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return PortalHostResult.Fail("Bu alan adı az önce başkası tarafından alındı.");
        }

        return new PortalHostResult(true, company.PortalHost);
    }
}
