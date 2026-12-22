namespace Rota.Application.Common.Interfaces;

/// <summary>SMS gönderim sonucu.</summary>
public sealed record SmsResult(bool Success, string? MessageId = null, string? Error = null, bool IsPermanent = false)
{
    /// <summary>Geçici hata — yeniden denenebilir (ağ, sağlayıcı kesintisi).</summary>
    public static SmsResult Transient(string error) => new(false, Error: error);

    /// <summary>Kalıcı hata — yeniden denemek anlamsız (geçersiz numara, bakiye yok).</summary>
    public static SmsResult Permanent(string error) => new(false, Error: error, IsPermanent: true);
}

/// <summary>
/// SMS gönderimi. Türkiye'de operasyonel bildirimin asıl kanalı budur — müşteri e-postayı
/// okumaz ama SMS'i görür.
///
/// <para>Sağlayıcı yapılandırılmamışsa gönderim <b>atlanır</b> (hata değil): geliştirme
/// ortamında SMS kredisi harcamamak ve uygulamayı çalışır tutmak için.</para>
/// </summary>
public interface ISmsService
{
    /// <summary>Sağlayıcı yapılandırılmış ve gönderim açık mı?</summary>
    bool IsConfigured { get; }

    Task<SmsResult> SendAsync(string phoneNumber, string message, CancellationToken ct = default);

    /// <summary>
    /// Telefon numarasını sağlayıcının beklediği biçime çevirir (TR: 5xxxxxxxxx, 10 hane).
    /// Geçersizse <c>null</c>.
    /// </summary>
    static string? NormalizePhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;

        var digits = new string(phone.Where(char.IsDigit).ToArray());

        // +90 5xx…, 0090 5xx…, 0 5xx… ve 5xx… biçimlerinin hepsi 10 haneye indirgenir.
        if (digits.StartsWith("0090")) digits = digits[4..];
        else if (digits.StartsWith("90") && digits.Length == 12) digits = digits[2..];
        else if (digits.StartsWith('0')) digits = digits[1..];

        // TR cep numarası 5 ile başlar ve 10 hanedir.
        return digits.Length == 10 && digits[0] == '5' ? digits : null;
    }
}
