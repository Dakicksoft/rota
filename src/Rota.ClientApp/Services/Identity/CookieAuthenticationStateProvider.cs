// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Security.Claims;
using Rota.Api.Client;
using Rota.Api.Client.Models;
using Rota.ClientApp.Services.JsInterop;
using Microsoft.AspNetCore.Components.Authorization;



using Microsoft.Kiota.Abstractions;


namespace Rota.ClientApp.Services.Identity;

public class CookieAuthenticationStateProvider(ApiClient apiClient, UserProfileStore profileStore, IServiceProvider serviceProvider) : AuthenticationStateProvider, ISignInManagement
{
    private const string CACHEKEY_CREDENTIAL = "_Credential";
    private bool authenticated = false;
    private readonly ClaimsPrincipal unauthenticated = new(new ClaimsIdentity());
    /// <summary>
    /// Oturum durumunu profil ucundan çözer.
    ///
    /// <para><b>"Çıkış yapmış" ile "öğrenemedim" ayrı şeyler.</b> Eskiden her hata sessizce
    /// yutuluyor ve kullanıcı oturumsuz sayılıyordu; yeni sürüm yayınlandıktan sonraki ilk
    /// açılışta API henüz ayağa kalkmamışsa ya da ağ bir an takılırsa uygulama, oturumu açık
    /// kullanıcıyı giriş ekranına yolluyordu. Sonraki denemede istek başarılı olunca geri
    /// dönülüyor, adres çubuğu bu yüzden gidip geliyordu.</para>
    ///
    /// <para>Ayrım yanıtın kendisinden yapılır: 401/403 sunucunun "bu kullanıcı yok" demesidir,
    /// kesindir — önbellek de temizlenir. Ağ hatası, 5xx ya da çevrimdışılık ise cevapsızlıktır;
    /// o durumda son bilinen profil kullanılır. Zaten yazılıyordu, okunmuyordu.</para>
    /// </summary>
    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var indexedDb = serviceProvider.GetRequiredService<IndexedDbCache>();
        var onlineStatusInterop = serviceProvider.GetRequiredService<OnlineStatusInterop>();

        authenticated = false;
        var user = unauthenticated;
        ProfileResponse? profileResponse = null;

        try
        {
            var isOnline = await onlineStatusInterop.GetOnlineStatusAsync();

            if (isOnline)
            {
                // Uç güvenli: oturum yoksa 401 döner.
                profileResponse = await apiClient.Account.Profile.GetAsync();

                if (profileResponse != null)
                    await indexedDb.SaveDataAsync(
                        IndexedDbCache.DATABASENAME, CACHEKEY_CREDENTIAL, profileResponse);
            }
            else
            {
                profileResponse = await CachedProfileAsync(indexedDb);
            }
        }
        catch (ApiException ex) when (ex.ResponseStatusCode is 401 or 403)
        {
            // Kesin cevap: oturum yok. Bayat profili tutmak, çıkış yapmış kullanıcıyı
            // girmiş göstermek olurdu.
            await ForgetCachedProfileAsync(indexedDb);
        }
        catch
        {
            // Cevapsızlık. Elde son bilinen profil varsa oturum açık sayılır; yanlış
            // sayarsak kullanıcıyı sebepsiz giriş ekranına atmış oluruz. Yetkinin gerçek
            // denetimi zaten sunucuda, her istekte yapılıyor.
            profileResponse = await CachedProfileAsync(indexedDb);
        }

        profileStore.Set(profileResponse);

        if (profileResponse != null)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, profileResponse.UserId),
                new(ClaimTypes.Name, profileResponse.Username),
                new(ClaimTypes.Email, profileResponse.Email),
                new(ClaimTypes.Locality, profileResponse.TimeZoneId),
            };

            var id = new ClaimsIdentity(claims, nameof(CookieAuthenticationStateProvider));
            user = new ClaimsPrincipal(id);
            authenticated = true;
        }

        return new AuthenticationState(user);
    }

    /// <summary>Son bilinen profil; okunamıyorsa null — önbellek hatası oturumu düşürmemeli.</summary>
    private static async Task<ProfileResponse?> CachedProfileAsync(IndexedDbCache indexedDb)
    {
        try
        {
            return await indexedDb.GetDataAsync<ProfileResponse?>(
                IndexedDbCache.DATABASENAME, CACHEKEY_CREDENTIAL);
        }
        catch
        {
            return null;
        }
    }

    private static async Task ForgetCachedProfileAsync(IndexedDbCache indexedDb)
    {
        try
        {
            await indexedDb.DeleteDataAsync(IndexedDbCache.DATABASENAME, CACHEKEY_CREDENTIAL);
        }
        catch
        {
            // Silinemediyse yapacak bir şey yok; bir sonraki 401 yine deneyecek.
        }
    }

    public async Task LoginAsync(LoginRequest request, bool remember = true, CancellationToken cancellationToken = default)
    {
        var indexedDb = serviceProvider.GetRequiredService<IndexedDbCache>();
        var onlineStatusInterop = serviceProvider.GetRequiredService<OnlineStatusInterop>();
        try
        {
            var isOnline = await onlineStatusInterop.GetOnlineStatusAsync();
            if (isOnline)
            {
                // Online login
                var response = await apiClient.Account.Login2fa.PostAsync(request, options =>
                {
                    options.QueryParameters.UseCookies = remember;
                    options.QueryParameters.UseSessionCookies = !remember;
                }, cancellationToken);
               
            }
           
            // Refresh authentication state
            NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
        }
        catch (ProblemDetails)
        {
            throw;
        }
        catch (ApiException)
        {
            // Log and re-throw API exception
            throw;
        }
        catch (Exception)
        {
            // Log and re-throw general exception
            throw;
        }
    }


    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        await apiClient.Account.Logout.PostAsync(cancellationToken: cancellationToken);

        // Önbellek burada da temizleniyor. Profil ucu 401 dönünce zaten temizlenir ama çıkıştan
        // hemen sonraki istek ağ hatası alırsa geri dönüş yolu önbellek olur ve kullanıcı
        // girmiş görünmeye devam ederdi. Çıkış niyeti belli; tahmine yer bırakmıyoruz.
        await ForgetCachedProfileAsync(serviceProvider.GetRequiredService<IndexedDbCache>());

        NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
    }

    public async Task LoginWithGoogle(string authorizationCode, string state, CancellationToken cancellationToken = default)
    {
        try
        {
            await apiClient.Account.Google.SignIn.PostAsync(q=>
            {
                q.QueryParameters.Code = authorizationCode;
                q.QueryParameters.State = state;
            }, cancellationToken);
            NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
        }
        catch(ProblemDetails)
        {
            // Log and re-throw problem details exception
            throw;
        }
        catch(ApiException)
        {
            // Log and re-throw API exception
            throw;
        }
        catch(Exception)
        {
            // Log and re-throw general exception
            throw;
        }
    }

    public async Task LoginWithMicrosoft(string authorizationCode, string state, CancellationToken cancellationToken = default)
    {
        try
        {
            await apiClient.Account.Microsoft.SignIn.PostAsync(q =>
            {
                q.QueryParameters.Code = authorizationCode;
                q.QueryParameters.State = state;
            }, cancellationToken);
            NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());

        }
        catch (ProblemDetails)
        {

            throw;
        }
        catch (ApiException)
        {

            throw;
        }
        catch (Exception)
        {

            throw;
        }
    }
}

