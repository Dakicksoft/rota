namespace Rota.Domain.Credit;

/// <summary>Carinin tahsilat durumu.</summary>
public enum BillingStatus
{
    /// <summary>Sorun yok.</summary>
    Current = 0,

    /// <summary>İzlemede — geçmişte gecikmesi olmuş, yeni iş dikkatle alınır.</summary>
    Watch = 1,

    /// <summary>Bloke — tahsilat yapılana kadar yeni sipariş alınmaz.</summary>
    OnHold = 2,

    /// <summary>Kara liste — kalıcı olarak çalışılmıyor.</summary>
    Blacklisted = 3,
}

/// <summary>Kredi kontrolünün kararı; büyüğü ağır basar.</summary>
public enum CreditDecision
{
    Allow = 0,

    /// <summary>Sipariş alınır ama operasyona uyarı gösterilir.</summary>
    Warn = 1,

    /// <summary>Sipariş alınabilir, ancak yetkili onayına düşer.</summary>
    RequireApproval = 2,

    /// <summary>Sipariş alınmaz.</summary>
    Block = 3,
}

/// <summary>
/// Müşterinin o andaki risk tablosu. Tutarlar kuruş ve <b>yerel para biriminde</b>.
///
/// <para>Yabancı para faturası çevrilmeden toplanırsa risk gerçeğin çok altında çıkar:
/// 12.500 dolarlık fatura 12.500 lira sayılıyor ve limitini kat kat aşmış müşteri
/// "sınırlar içinde" görünüyordu. Limit yerel parada tanımlandığı için karşılaştırmanın
/// iki tarafı da aynı birimde olmak zorunda.</para>
/// </summary>
/// <param name="OpenBalance">Kesilmiş, tahsil edilmemiş fatura bakiyesi toplamı.</param>
/// <param name="OverdueBalance">Bunun vadesi geçmiş kısmı.</param>
/// <param name="OverdueInvoiceCount">Vadesi geçmiş fatura adedi.</param>
/// <param name="OldestOverdueDays">En eski vadesi geçmiş faturanın gecikme günü.</param>
public sealed record CreditExposure(
    long OpenBalance = 0, long OverdueBalance = 0,
    int OverdueInvoiceCount = 0, int OldestOverdueDays = 0)
{
    public static CreditExposure None { get; } = new();
}

/// <summary>Kredi kontrolünün sonucu — karar, gerekçe ve sayısal tablo.</summary>
public sealed record CreditCheckResult(
    CreditDecision Decision, string Reason, long? Limit, long Exposure,
    long? Available, double UtilizationPercent, CreditExposure Detail)
{
    public bool IsBlocked => Decision == CreditDecision.Block;
    public bool NeedsAttention => Decision >= CreditDecision.Warn;
}

/// <summary>
/// Cari risk kuralı — saf, yan-etkisiz.
///
/// <para><b>Neden gerekli:</b> vadeli çalışan müşterinin ödenmemiş faturası birikirken
/// sipariş almaya devam etmek, tahsilat riskini sessizce büyütür. Limiti sistemin
/// bilmesi, "bu müşteriye iş alalım mı" kararını satış temsilcisinin hafızasından
/// çıkarır.</para>
/// </summary>
public static class CreditPolicy
{
    /// <summary>Bu doluluk oranından sonra uyarı gösterilir.</summary>
    public const double WarnThresholdPercent = 85;

    /// <summary>
    /// Bu kadar gün geciken borç, limit dolmasa bile onaya düşürür. Vade + birkaç günlük
    /// ödeme gecikmesi olağandır; iki haftayı geçen gecikme tahsilat sorunudur.
    /// </summary>
    public const int OverdueApprovalDays = 14;

    /// <summary>Yeni işin müşterinin kredi durumuna göre alınıp alınamayacağını değerlendirir.</summary>
    /// <param name="creditLimit">Müşterinin limiti; null ise limitsiz.</param>
    /// <param name="newOrderAmount">Alınmak istenen yeni işin tutarı (kuruş).</param>
    public static CreditCheckResult Evaluate(
        long? creditLimit, BillingStatus status, CreditExposure exposure, long newOrderAmount = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(newOrderAmount);

        var total = exposure.OpenBalance + newOrderAmount;
        var available = creditLimit is { } limit ? limit - total : (long?)null;

        var utilization = creditLimit is { } l && l > 0
            ? Math.Round(total * 100.0 / l, 2)
            : 0;

        // Kara liste ve bloke, rakamlara bakılmaksızın kapalıdır.
        if (status == BillingStatus.Blacklisted)
            return Result(CreditDecision.Block, "Müşteri kara listede.");

        if (status == BillingStatus.OnHold)
            return Result(CreditDecision.Block, "Cari bloke — tahsilat yapılmadan yeni sipariş alınmaz.");

        var decision = CreditDecision.Allow;
        var reason = "Risk sınırları içinde.";

        // İzlemedeki müşteri en az uyarı üretir; geçmişi temiz sayılmaz.
        if (status == BillingStatus.Watch)
        {
            decision = CreditDecision.Warn;
            reason = "Müşteri izlemede.";
        }

        if (exposure.OverdueBalance > 0)
        {
            if (exposure.OldestOverdueDays >= OverdueApprovalDays)
                Raise(CreditDecision.RequireApproval,
                    $"{exposure.OverdueInvoiceCount} fatura {exposure.OldestOverdueDays} gündür ödenmedi.");
            else
                Raise(CreditDecision.Warn,
                    $"Vadesi geçmiş {exposure.OverdueInvoiceCount} fatura var.");
        }

        if (creditLimit is { } max)
        {
            if (total > max)
                Raise(CreditDecision.RequireApproval,
                    $"Kredi limiti aşılıyor: limit {Money(max)}, risk {Money(total)}.");
            else if (utilization >= WarnThresholdPercent)
                Raise(CreditDecision.Warn, $"Limit doluluğu %{utilization:0.#}.");
        }

        return Result(decision, reason);

        void Raise(CreditDecision candidate, string candidateReason)
        {
            // En ağır karar kazanır ve gerekçesi gösterilir; hafif olanı yazmak
            // operasyonu yanıltır.
            if (candidate <= decision) return;
            decision = candidate;
            reason = candidateReason;
        }

        CreditCheckResult Result(CreditDecision d, string r) =>
            new(d, r, creditLimit, total, available, utilization, exposure);
    }

    private static string Money(long kurus) =>
        (kurus / 100m).ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) + " TL";
}
