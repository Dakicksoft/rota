namespace Rota.ClientApp.Configurations;

public class ClientAppSettings
{
    public const string KEY = nameof(ClientAppSettings);
    public string AppName { get; set; } = "Rota";
    public string Version { get; set; } = "1.0.2";
    /// <summary>
    /// API'nin kök adresi. Varsayılan <c>app.rota.solutions</c>'tı — o uygulamanın kendi
    /// alan adı, API'nin değil. Yapılandırma okunamadığında bütün çağrılar sessizce yanlış
    /// sunucuya gideceği için varsayılan da API'yi gösteriyor.
    /// </summary>
    public string ServiceBaseUrl { get; set; } = "https://api.rota.solutions";

    /// <summary>
    /// E-ticaret vitrininin kök adresi. Mağaza sahibine müşterileriyle paylaşacağı bağlantıyı
    /// göstermek için gerekiyor: adres <c>{StorefrontBaseUrl}/{mağazanın slug'ı}</c> biçiminde.
    /// </summary>
    public string StorefrontBaseUrl { get; set; } = "https://store.rota.solutions";
}

