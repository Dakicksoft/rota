using Microsoft.EntityFrameworkCore;
using Rota.Infrastructure.Persistence;

namespace Rota.Api.Endpoints;

/// <summary>Portalın açılışta hangi kiracıya bakacağını söyleyen yanıt.</summary>
public sealed record PortalTenantResponse(string Key, string CompanyName, string Slug);

/// <summary>
/// Kiracı çözümleme (<c>/portal/v1/tenant</c>).
///
/// <para><b>Neden var:</b> portal tek bir dağıtımdan bütün kiracılara hizmet verebilsin
/// diye. Kiracı başına ayrı yapılandırma ve ayrı dağıtım, otuz müşteride otuz kurulum
/// demekti. Portal açılışta kendi adresine bakıp buraya soruyor.</para>
///
/// <para><b>Neden anonim:</b> çözülen şey zaten portal anahtarının kendisi — istek
/// yapıldığı anda henüz elde bir anahtar yok. Anahtar gizli bir değer değil; tarayıcıya
/// iniyor ve yetkiyi giriş veriyor. Yine de hız sınırlı: aksi hâlde bu uç, hangi
/// şirketlerin sistemde olduğunu taramak için kullanılabilirdi.</para>
///
/// <para>Portalı açılmamış (anahtarı üretilmemiş) şirket için 404 dönüyor — "bu firma
/// için portal etkin değil" mesajı portalda oradan çıkıyor.</para>
/// </summary>
public sealed class PortalTenantEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/portal/v1/tenant", async (
                ApplicationDbContext db, string? host = null, string? slug = null) =>
            {
                var normalizedHost = host?.Trim().ToLowerInvariant();
                var normalizedSlug = slug?.Trim().ToLowerInvariant();

                if (string.IsNullOrWhiteSpace(normalizedHost) && string.IsNullOrWhiteSpace(normalizedSlug))
                    return Results.BadRequest(new { error = "host ya da slug verilmeli." });

                // Kiracı henüz bilinmediğinden global süzgeç atlanıyor; sorgu zaten tek bir
                // şirkete kilitli ve yalnızca portalın açılması için gereken alanları dönüyor.
                var query = db.Companies.IgnoreQueryFilters().Where(c => c.Deleted == null);

                // Alan adı önce: kendi markasında adres kullanan kurumsal müşteri, yol
                // parçası yazmak zorunda kalmamalı.
                query = normalizedHost is { Length: > 0 }
                    ? query.Where(c => c.PortalHost == normalizedHost)
                    : query.Where(c => c.Slug == normalizedSlug);

                var company = await query
                    .Select(c => new { c.Name, c.Slug, c.PortalKey })
                    .FirstOrDefaultAsync();

                if (company?.PortalKey is not { Length: > 0 } key)
                    return Results.NotFound();

                return Results.Ok(new PortalTenantResponse(key, company.Name, company.Slug));
            })
            .AllowAnonymous()
            .RequireRateLimiting("auth")
            .Produces<PortalTenantResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithTags("portal-auth")
            .WithSummary("Portal kiracısını çöz")
            .WithDescription("Alan adından ya da kısa addan şirketi bulur ve portal anahtarını döner. Portalı açılmamış şirket için 404.");
    }
}
