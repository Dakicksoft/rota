using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Application.Common.Interfaces;

/// <summary>İşlemin sonucu; başarısızsa gerekçesi.</summary>
public sealed record ReconciliationResult(bool Success, string? Error = null)
{
    public static ReconciliationResult Ok { get; } = new(true);
    public static ReconciliationResult Fail(string error) => new(false, error);
}

/// <summary>Karşı tarafın jetonla gördüğü özet — iç bilgi sızdırmaz.</summary>
public sealed record ReconciliationView(
    string Number, string CompanyName, string PartyName, string Kind,
    int Year, int Month, long OurAmount, string Status, bool CanRespond,
    long? TheirAmount, string? ResponseNote);

/// <summary>
/// Cari ve Ba/Bs mutabakatı.
///
/// <para><b>Neden servis:</b> mutabakat tutarı ekranda elle yazılırsa mutabakatın anlamı
/// kalmaz. Tutar defterden okunur: cari mutabakatta açık bakiye, Ba/Bs mutabakatında
/// dönemin bildirime giren toplamı.</para>
/// </summary>
public interface IReconciliationService
{
    /// <summary>
    /// Dönem için mutabakat talepleri üretir — bakiyesi ya da dönem hareketi olan her
    /// cari için bir talep. Aynı dönem ve cari için açık talep varsa yenisi açılmaz.
    /// </summary>
    Task<IReadOnlyList<ReconciliationRequest>> GenerateAsync(
        ReconciliationKind kind, int year, int month, CancellationToken ct = default);

    /// <summary>Talebi gönderildi olarak işaretler ve e-posta adresine bağlantı yollar.</summary>
    Task<ReconciliationResult> SendAsync(Guid requestId, CancellationToken ct = default);

    /// <summary>Jetonla talebin özetini döndürür; jeton geçersizse null.</summary>
    Task<ReconciliationView?> ViewByTokenAsync(string token, CancellationToken ct = default);

    /// <summary>Karşı tarafın yanıtını jetonla kaydeder.</summary>
    Task<ReconciliationResult> RespondAsync(
        string token, long theirAmount, string? note = null, CancellationToken ct = default);

    /// <summary>Süresi dolan talepleri işaretler; kaç talebin kapandığını döndürür.</summary>
    Task<int> ExpireOverdueAsync(CancellationToken ct = default);
}

/// <summary>Bir dönemin Ba ve Bs bildirimi.</summary>
public sealed record BaBsReport(BaBsSection Purchases, BaBsSection Sales, DateOnly DueDate);

/// <summary>
/// Form Ba/Bs üretimi.
///
/// <para>Kaynaklar: Bs satış faturalarından, Ba taşıyıcı hakedişleri ve masraf fişi
/// kalemlerinden derlenir. Masraf fişinde yalnızca faturaya dayanan kalemler bildirime
/// girer — fiş ve gider pusulası Ba'ya yazılmaz.</para>
/// </summary>
public interface IBaBsService
{
    Task<BaBsReport> BuildAsync(
        int year, int month, long? threshold = null, bool excludeElectronic = true,
        CancellationToken ct = default);
}
