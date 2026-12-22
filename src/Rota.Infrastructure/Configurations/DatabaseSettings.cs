using System.ComponentModel.DataAnnotations;

namespace Rota.Infrastructure.Configurations;

/// <summary>
/// Veritabanı bölümünün yapılandırma sarmalayıcısı.
///
/// <para><b>Doğrulama açılışta çalışır</b> (<c>ValidateOnStart</c>). Eksik ayarı tembel
/// doğrulamak, hatanın ilk sorguya kadar gizlenmesi demekti: uygulama sağlıklı görünüp
/// ilk kullanıcı isteğinde patlıyordu. Yanlış yapılandırılmış bir sürüm hiç ayağa
/// kalkmamalı ki dağıtım orada dursun.</para>
/// </summary>
public class DatabaseSettings : IValidatableObject
{
    public const string Key = nameof(DatabaseSettings);

    /// <summary>Desteklenen sağlayıcılar. Bilinmeyen sağlayıcı açılışta reddedilir.</summary>
    private static readonly string[] SupportedProviders = ["postgresql"];

    /// <summary>Bağlanılacak veritabanı sağlayıcısı (<c>postgresql</c>).</summary>
    public string DBProvider { get; set; } = string.Empty;

    /// <summary>Sağlayıcıya bağlanmak için kullanılan bağlantı dizesi.</summary>
    public string ConnectionString { get; set; } = string.Empty;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(DBProvider))
        {
            yield return new ValidationResult(
                $"{Key}:{nameof(DBProvider)} tanımlı değil. Desteklenen değer: "
                + string.Join(", ", SupportedProviders),
                [nameof(DBProvider)]);
        }
        else if (!SupportedProviders.Contains(DBProvider.Trim().ToLowerInvariant()))
        {
            // Bilinmeyen sağlayıcı eskiden ancak DbContext ilk kez kurulurken patlıyordu;
            // yani uygulama açılıp isteği karşılarken.
            yield return new ValidationResult(
                $"{Key}:{nameof(DBProvider)} değeri '{DBProvider}' desteklenmiyor. "
                + "Desteklenen değer: " + string.Join(", ", SupportedProviders),
                [nameof(DBProvider)]);
        }

        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            yield return new ValidationResult(
                $"{Key}:{nameof(ConnectionString)} tanımlı değil. Bağlantı dizesini "
                + "appsettings ya da ortam değişkeniyle "
                + $"({Key}__{nameof(ConnectionString)}) verin.",
                [nameof(ConnectionString)]);
        }
    }
}
