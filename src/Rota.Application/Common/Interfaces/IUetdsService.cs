using Rota.Domain.Compliance;
using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Bildirim işleminin sonucu; başarısızsa gerekçesi.</summary>
public sealed record UetdsResult(bool Success, string? Error = null, IReadOnlyList<string>? Missing = null)
{
    public static UetdsResult Ok { get; } = new(true);
    public static UetdsResult Fail(string error) => new(false, error);
    public static UetdsResult Incomplete(IReadOnlyList<string> missing) =>
        new(false, "Bildirim eksik bilgiyle gönderilemez.", missing);
}

/// <summary>Bir kuyruk turunun sonucu.</summary>
public sealed record UetdsRunResult(int Processed, int Sent, int Confirmed, int Failed)
{
    public static UetdsRunResult None { get; } = new(0, 0, 0, 0);
}

/// <summary>
/// U-ETDS (Ulaştırma Elektronik Takip ve Denetim Sistemi) eşya bildirimi.
///
/// <para><b>Neden zorunlu:</b> yetki belgeli (K1/C2/L2…) bir taşımacı her eşya taşımasını
/// hareket öncesinde Ulaştırma Bakanlığı'na elektronik bildirmekle yükümlüdür.
/// Bildirmemenin idari para cezası ve yetki belgesi uyarı puanı vardır; uyarı puanı
/// birikince belge askıya alınır, yani şirket taşıma yapamaz hâle gelir.</para>
///
/// <para><b>Akış:</b> sefer başlatılırken bildirim hazırlanır ve kuyruğa alınır. Arka plan
/// işi önce bakanlıkta seferi açar (referans numarası alır), sonraki turda bildirimi
/// sonlandırır. Sonlandırılmamış bildirim resmen yapılmış sayılmaz.</para>
/// </summary>
public interface IUetdsService
{
    /// <summary>
    /// Seferin bildirim içeriğini kurar ve doğrular; hiçbir şey göndermez. Sefer ekranı
    /// hareket öncesinde "bildirime hazır değil" uyarısını buradan alır.
    /// </summary>
    Task<(UetdsSefer? Sefer, UetdsDogrulama Dogrulama)> PrepareAsync(
        Guid manifestId, CancellationToken ct = default);

    /// <summary>
    /// Bildirimi kaydeder ve kuyruğa alır. Eksik varsa kuyruğa alınmaz; eksikler
    /// sonuçta döner ve bildirim taslak olarak kalır.
    /// </summary>
    Task<UetdsResult> QueueAsync(Guid manifestId, CancellationToken ct = default);

    /// <summary>Zamanı gelmiş bildirimleri işler (arka plan turu).</summary>
    Task<UetdsRunResult> ProcessDueAsync(int limit = 50, CancellationToken ct = default);

    /// <summary>Başarısız bildirimi elle kuyruğa geri alır.</summary>
    Task<UetdsResult> RequeueAsync(Guid notificationId, CancellationToken ct = default);

    /// <summary>Seferin bildirimini bakanlıkta iptal eder.</summary>
    Task<UetdsResult> CancelAsync(Guid manifestId, string? reason = null, CancellationToken ct = default);

    /// <summary>Seferin bildirimi (yoksa <c>null</c>).</summary>
    Task<UetdsNotification?> GetAsync(Guid manifestId, CancellationToken ct = default);
}
