using Microsoft.EntityFrameworkCore;
using Rota.Infrastructure.Persistence;

namespace Rota.Api.Endpoints;

/// <summary>Vitrinin açılışta hangi mağazaya bakacağını söyleyen yanıt.</summary>
public sealed record StorefrontResolveResponse(
    string Key, string StoreName, string Slug, string Currency, bool Online);

/// <summary>
/// Mağaza çözümleme (<c>/storefront/v1/store</c>).
///
/// <para>Kurumsal portalda olduğu gibi: vitrin tek bir dağıtımdan bütün mağazalara hizmet
/// verebilsin diye. Mağaza başına ayrı yapılandırma ve ayrı dağıtım, elli mağazada elli
/// kurulum demekti.</para>
///
/// <para><b>Neden anonim:</b> çözülen şey zaten mağaza anahtarının kendisi — istek
/// yapıldığı anda elde anahtar yok. Anahtar gizli bir değer değil; vitrin sayfasıyla
/// birlikte her ziyaretçinin tarayıcısına iniyor ve yalnızca hangi mağaza olduğunu
/// söylüyor. Hız sınırlı: aksi hâlde bu uç, hangi mağazaların sistemde olduğunu taramak
/// için kullanılabilirdi.</para>
///
/// <para>Kapalı mağaza da dönüyor (<c>Online=false</c>): vitrin "şu an kapalıyız" diyebilmeli,
/// bulunamadı demek yerine.</para>
/// </summary>
public sealed class StorefrontResolveEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/storefront/v1/store", async (
                ApplicationDbContext db, string? host = null, string? slug = null) =>
            {
                var normalizedHost = host?.Trim().ToLowerInvariant();
                var normalizedSlug = slug?.Trim().ToLowerInvariant();

                if (string.IsNullOrWhiteSpace(normalizedHost) && string.IsNullOrWhiteSpace(normalizedSlug))
                    return Results.BadRequest(new { error = "host ya da slug verilmeli." });

                // Kiracı henüz bilinmediğinden global süzgeç atlanıyor; sorgu tek bir
                // mağazaya kilitli ve yalnızca vitrinin açılması için gerekeni dönüyor.
                var query = db.Stores.IgnoreQueryFilters().Where(s => s.Deleted == null);

                query = normalizedHost is { Length: > 0 }
                    ? query.Where(s => s.Host == normalizedHost)
                    : query.Where(s => s.Slug == normalizedSlug);

                var store = await query
                    .Select(s => new StorefrontResolveResponse(s.Key, s.Name, s.Slug, s.Currency, s.Online))
                    .FirstOrDefaultAsync();

                return store is null ? Results.NotFound() : Results.Ok(store);
            })
            .AllowAnonymous()
            .RequireRateLimiting("auth")
            .Produces<StorefrontResolveResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithTags("storefront-public")
            .WithSummary("Vitrin mağazasını çöz")
            .WithDescription("Alan adından ya da kısa addan mağazayı bulur ve vitrin anahtarını döner.");
    }
}
