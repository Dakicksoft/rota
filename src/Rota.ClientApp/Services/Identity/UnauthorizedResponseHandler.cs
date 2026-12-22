// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Rota.ClientApp.Services.Identity;

/// <summary>
/// API'den 401 (Unauthorized) döndüğünde kullanıcıyı giriş sayfasına yönlendirir — oturum
/// süresi dolduğunda sayfa sessizce hata vermek yerine kullanıcıyı yeniden girişe götürür.
///
/// <para><c>/account/...</c> uçları hariç tutulur: onlar zaten kimlik doğrulama akışının
/// kendisi ve anonim kullanıcı için 401 dönmesi normaldir.</para>
///
/// <para><b>Neden yönlendirme try/catch içinde:</b> bu sınıf bir <c>DelegatingHandler</c>
/// ve <c>IHttpClientFactory</c> işleyicileri <b>kendi DI kapsamında</b> kuruyor — bileşenin
/// devresine (circuit) ait kapsamda değil. WebAssembly'de tek kapsam olduğu için fark
/// etmiyor, ama sunucu tarafında çalışan bir devrede buradan alınan
/// <c>RemoteNavigationManager</c> hiçbir devreye bağlanmamış oluyor ve <c>NavigateTo</c>
/// "has not been initialized" diyerek atıyor. O istisna bir mesaj işleyicisinin içinde
/// yakalanmadığı için <b>devrenin tamamını düşürüyor</b>: kullanıcı oturumu bittiği için
/// değil, oturumun bittiğini söylemeye çalışırken ekranı kaybediyordu.</para>
///
/// <para><b>Bilinen sınır:</b> sunucu devresinde yönlendirme yapılamıyor, yalnızca
/// günlüğe yazılıyor. Kullanıcı orada 401'i sayfanın kendi hata mesajı olarak görüyor ve
/// bir sonraki kimlik kontrolünde <c>AuthorizeView</c> üzerinden girişe düşüyor. Bunu
/// düzeltmek 401 işlemesini mesaj işleyicisinden çıkarmayı gerektiriyor; ayrı bir iş.</para>
/// </summary>
public class UnauthorizedResponseHandler(
    IServiceProvider services,
    ILogger<UnauthorizedResponseHandler> logger) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized && !IsAccountEndpoint(request.RequestUri))
            TryRedirectToSignIn();

        return response;
    }

    private void TryRedirectToSignIn()
    {
        try
        {
            services.GetRequiredService<NavigationManager>().NavigateTo("/account/signin");
        }
        catch (InvalidOperationException ex)
        {
            // Yönlendirme yapılamadı; ama bir HTTP yanıtını işlerken atmak, kullanıcının
            // ekranını komple kaybetmesi demek. Yanıt olduğu gibi geri dönüyor ve çağıran
            // kendi hata yolunu işletiyor.
            logger.LogDebug(ex, "401 sonrası giriş sayfasına yönlendirilemedi (devre dışı kapsam).");
        }
    }

    private static bool IsAccountEndpoint(Uri? uri) =>
        uri is not null && uri.AbsolutePath.StartsWith("/account/", StringComparison.OrdinalIgnoreCase);
}
