// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

using Rota.Api.Client.Models;
using Microsoft.Kiota.Abstractions.Serialization;

namespace Rota.ClientApp.Services;

/// <summary>
/// Sunucudan gelen doğrulama hatalarını, teknik jargonu olmayan Türkçe mesajlara çevirir.
///
/// İki sorunu birden çözer:
/// 1) ASP.NET Identity hataları <c>Detail</c> alanında DEĞİL, <c>Errors</c> sözlüğünde gelir —
///    yalnızca Detail'e bakan sayfalar bu yüzden hep "Doğrulama başarısız" gösteriyordu.
/// 2) Identity'nin varsayılan açıklamaları İngilizcedir; hata KODUNA göre Türkçeye çevrilir.
/// </summary>
public static class ApiErrorMessage
{
    private const string GenericFallback = "İşlem tamamlanamadı. Bilgileri kontrol edip tekrar deneyin.";

    /// <summary>İstek sunucuya hiç ulaşamadığında gösterilir (ham exception metni değil).</summary>
    public const string NetworkFailureTitle = "Bağlantı kurulamadı";

    public const string NetworkFailureDetail =
        "Sunucuya ulaşamadık. İnternet bağlantınızı kontrol edip tekrar deneyin.";

    /// <summary>Sunucu beklenmedik bir yanıt döndüğünde gösterilir (İngilizce ReasonPhrase yerine).</summary>
    public const string ServerFailureTitle = "İşlem tamamlanamadı. Birazdan tekrar deneyin.";

    /// <summary>Identity hata kodu → yeni başlayan bir kullanıcının anlayacağı Türkçe karşılık.</summary>
    private static readonly Dictionary<string, string> CodeMessages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DuplicateUserName"] = "Bu e-posta adresi zaten kayıtlı. Giriş yapmayı deneyin.",
        ["DuplicateEmail"] = "Bu e-posta adresi zaten kayıtlı. Giriş yapmayı deneyin.",
        ["InvalidUserName"] = "Bu kullanıcı adı kullanılamıyor. Farklı bir tane deneyin.",
        ["InvalidEmail"] = "Bu e-posta adresi geçerli görünmüyor. Örnek: ornek@eposta.com",
        ["PasswordTooShort"] = "Şifre en az 8 karakter olmalı.",
        ["PasswordRequiresUpper"] = "Şifreniz en az bir büyük harf içermeli.",
        ["PasswordRequiresLower"] = "Şifreniz en az bir küçük harf içermeli.",
        ["PasswordRequiresDigit"] = "Şifreniz en az bir rakam içermeli.",
        ["PasswordRequiresNonAlphanumeric"] = "Şifreniz en az bir özel karakter içermeli (örn. !, ?, *).",
        ["PasswordMismatch"] = "Şifre hatalı.",
        ["InvalidToken"] = "Bu bağlantı geçersiz veya süresi dolmuş. Yeni bir bağlantı isteyin.",
        ["UserAlreadyHasPassword"] = "Hesabınızda zaten bir şifre tanımlı.",
        ["UserNotFound"] = "Bu bilgilerle bir hesap bulamadık.",
        ["UserLockoutNotEnabled"] = "Bu işlem şu an yapılamıyor.",
        ["DuplicateRoleName"] = "Bu rol adı zaten kullanılıyor."
    };

    /// <summary>Doğrulama hatasını okunabilir tek bir mesaja çevirir.</summary>
    public static string From(HttpValidationProblemDetails? problem, string? fallback = null)
    {
        if (problem is null) return fallback ?? GenericFallback;

        var messages = (problem.Errors?.AdditionalData ?? new Dictionary<string, object>())
            .SelectMany(kvp => Translate(kvp.Key, kvp.Value))
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct()
            .ToList();

        if (messages.Count > 0)
            return string.Join(" ", messages);

        return problem.Detail ?? problem.Title ?? fallback ?? GenericFallback;
    }

    /// <summary>Bir hata anahtarı (Identity kodu) + değerini Türkçe mesaj(lar)a çevirir.</summary>
    private static IEnumerable<string> Translate(string code, object? value)
    {
        // Kod tanınıyorsa sunucunun İngilizce açıklamasını yok say, Türkçesini kullan.
        if (CodeMessages.TryGetValue(code, out var translated))
        {
            yield return translated;
            yield break;
        }

        // Tanınmayan kodlarda sunucunun kendi (çoğunlukla Türkçe yazdığımız) mesajına düş.
        foreach (var text in Flatten(value))
            yield return text;
    }

    /// <summary>
    /// Kiota, tanımsız alanları <see cref="UntypedNode"/> ağacı olarak verir. Taban sınıfın
    /// <c>GetValue()</c>'su NotImplementedException fırlattığı için yalnızca somut alt tipler
    /// açılır; tanınmayan bir düğüm mesaj üretmez (hata ekranında istisna atmaktansa sessiz kalır).
    /// </summary>
    private static IEnumerable<string> Flatten(object? value)
    {
        switch (value)
        {
            case null or UntypedNull:
                yield break;
            case string s:
                yield return s;
                yield break;
            case UntypedString us when us.GetValue() is { } text:
                yield return text;
                yield break;
            case UntypedArray array:
                foreach (var item in array.GetValue())
                    foreach (var s in Flatten(item)) yield return s;
                yield break;
            case UntypedObject obj:
                foreach (var item in obj.GetValue().Values)
                    foreach (var s in Flatten(item)) yield return s;
                yield break;
            case UntypedNode:
                // Sayı/boolean gibi düğümler kullanıcıya gösterilecek bir mesaj taşımaz.
                yield break;
            case System.Collections.IEnumerable list:
                foreach (var item in list)
                    foreach (var s in Flatten(item)) yield return s;
                yield break;
            default:
                yield return value.ToString() ?? string.Empty;
                yield break;
        }
    }
}
