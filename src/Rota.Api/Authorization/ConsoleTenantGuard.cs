using System.Security.Claims;
using CleanArchitecture.Blazor.Infrastructure.Extensions;

namespace Rota.Api.Authorization;

/// <summary>
/// Konsol API'sinin (<c>/int/v1</c>) kiracı kapısı: şirket talebi taşımayan bir oturum
/// buraya hiç giremiyor.
///
/// <para><b>Neden gerekli:</b> çok-kiracılık süzgeci <c>CurrentCompanyId == null</c>
/// olduğunda <b>her şeyi geçiriyor</b> — bu bilinçli, çünkü gece bakımı ve seed gibi
/// kiracısız bağlamların tüm kiracıları görmesi gerekiyor. Ama aynı "null" durumu bir
/// HTTP isteğinde de oluşabiliyor: konsoldan şirketten çıkarılan bir kullanıcının hesabı
/// duruyor, girişi çalışıyor ve üyeliği olmadığı için principal'ına <c>CompanyId</c> talebi
/// basılmıyor. İzin isteyen uçlar rolü de gitmiş olduğu için 403 veriyor, ama izin
/// istemeyen uçlar (geri bildirim, geocoder) süzgeçsiz çalışıyordu — yani başka
/// kiracıların kayıtları okunabiliyor ve yazılabiliyordu.</para>
///
/// <para><b>Neden uç başına izin değil:</b> o uçların izinsiz olması bir eksiklik değil,
/// tasarım — geri bildirim gönderebilmek için ayrı bir yetki istemek anlamsız. Sorun
/// yetkide değil kiracıda, o yüzden kontrol de kiracı üzerinden ve yüzeyin tamamına
/// konuyor: sonradan eklenen izinsiz bir konsol ucu da kendiliğinden kapsam içinde
/// kalıyor.</para>
///
/// <para><b>Neden yol üzerinden:</b> rota kalıbı yerine istek yolu okunuyor. Kalıp
/// eşleştirmesi grup önekleri ve <c>RawText</c>'in biçimine bağlı; eşleşmeyen bir uç
/// sessizce korumasız kalırdı. Yol öneki böyle bir belirsizlik taşımıyor.</para>
/// </summary>
public static class ConsoleTenantGuard
{
    /// <summary>Konsol API'sinin kökü. Diğer yüzeyler (vitrin, portal, public, sürücü) kapsam dışı.</summary>
    private const string ConsoleRoot = "/int/v1";

    /// <summary>
    /// <see cref="Microsoft.AspNetCore.Builder.AuthorizationAppBuilderExtensions.UseAuthorization"/>
    /// sonrasına konmalı: kimlik çözülmeden talep okunamaz ve kimliksiz istek zaten 401 alır.
    /// </summary>
    public static IApplicationBuilder UseConsoleTenantGuard(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (RequiresTenant(context))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;

                await context.Response.WriteAsJsonAsync(new
                {
                    error = "Bu hesap bir şirkete bağlı değil. Yöneticinizle görüşün.",
                });

                return;
            }

            await next();
        });

    private static bool RequiresTenant(HttpContext context) =>
        context.Request.Path.StartsWithSegments(ConsoleRoot, StringComparison.OrdinalIgnoreCase)
        && context.User.Identity is { IsAuthenticated: true }
        // Şirket talebi kullanıcı oturumlarında üyelikten, makine şemalarında (API/mağaza/
        // portal anahtarı) anahtarın kendisinden geliyor. İkisi de yoksa kiracı belirsiz.
        && string.IsNullOrEmpty(context.User.GetCompanyId());
}
