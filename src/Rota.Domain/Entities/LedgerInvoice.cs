using Rota.Domain.Common;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Domain.Entities;

/// <summary>
/// Satış faturası (Fleetbase Ledger <c>Invoice</c> karşılığı, TR KDV'ye uyarlanmış). Tutarlar
/// <b>kuruş</b>tur. Toplamlar kalemlerden hesaplanır (<see cref="Recalculate"/>) — istemciden gelen
/// toplama güvenilmez. e-Fatura/e-Arşiv gönderimi bu kayıttan üretilir.
/// </summary>
public sealed class LedgerInvoice : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial, IVersioned
{
    /// <summary>
    /// İyimser kilit sürümü. Kaydetme sırasında interceptor artırır; iki eşzamanlı
    /// güncellemeden ikincisi <c>DbUpdateConcurrencyException</c> alır ve sessizce
    /// üzerine yazamaz.
    /// </summary>
    public int Version { get; set; }

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Fatura numarası (ör. <c>RTA2026000001</c>) — GİB için seri+sıra biçimindedir.</summary>
    public string Number { get; private set; } = null!;

    /// <summary>Müşteri (Fleet-Ops <see cref="Contact"/> veya <see cref="Vendor"/>).</summary>
    public Guid? CustomerId { get; private set; }

    /// <summary>Müşteri tipi: <c>contact</c> | <c>vendor</c>.</summary>
    public string? CustomerType { get; private set; }

    /// <summary>Faturanın kaynaklandığı Fleet-Ops siparişi.</summary>
    public Guid? OrderId { get; private set; }

    public DateOnly IssueDate { get; private set; }
    public DateOnly? DueDate { get; private set; }

    /// <summary>KDV hariç ara toplam (kuruş).</summary>
    public long Subtotal { get; private set; }

    /// <summary>Hesaplanan KDV — matrahın tamamı üzerinden (kuruş). Tevkifat bunu azaltmaz.</summary>
    public long TaxTotal { get; private set; }

    // ── KDV tevkifatı ───────────────────────────────────────────────────────

    /// <summary>Tevkifat kodu (GİB tevkifat türü); tevkifatsız faturada boş.</summary>
    public string? WithholdingCode { get; private set; }

    /// <summary>Tevkifat oranının payı (2/10'daki 2). Sıfır ise tevkifat yok.</summary>
    public int WithholdingNumerator { get; private set; }

    /// <summary>Tevkifat oranının paydası (2/10'daki 10).</summary>
    public int WithholdingDenominator { get; private set; }

    /// <summary>
    /// Alıcının tevkif ettiği KDV (kuruş). Satıcı bu tutarı tahsil etmez ve 391'e yazmaz;
    /// alıcı kendi beyanıyla doğrudan idareye öder.
    /// </summary>
    public long WithheldVat { get; private set; }

    /// <summary>Satıcının tahsil edeceği KDV — 391'e yazılan tutar (kuruş).</summary>
    public long CollectedVat => TaxTotal - WithheldVat;

    /// <summary>
    /// Genel toplam = ara toplam + <b>tahsil edilecek</b> KDV (kuruş). Tevkif edilen kısım
    /// faturada gösterilir ama toplama girmez; girseydi müşteriden fazla para istenir ve
    /// alacak bakiyesi hiç kapanmazdı.
    /// </summary>
    public long Total { get; private set; }

    /// <summary>Tahsil edilen tutar (kuruş).</summary>
    public long AmountPaid { get; private set; }

    /// <summary>Kalan bakiye (kuruş).</summary>
    public long Balance { get; private set; }

    public string Currency { get; private set; } = "TRY";
    public InvoiceStatus Status { get; private set; } = InvoiceStatus.Draft;

    public string? Notes { get; private set; }
    public string? Terms { get; private set; }

    public DateTime? SentAt { get; private set; }
    public DateTime? ViewedAt { get; private set; }
    public DateTime? PaidAt { get; private set; }

    /// <summary>Gelir tahakkuku yevmiyesi yazıldı mı — mükerrer gelir kaydını engeller.</summary>
    public bool RevenueRecognized { get; private set; }

    // ── Şüpheli alacak (VUK 323) ────────────────────────────────────────────

    /// <summary>Alacağın şüpheli hâle getirildiği an; boşsa normal alacak.</summary>
    public DateTime? DoubtfulAt { get; private set; }

    public string? DoubtfulReason { get; private set; }

    /// <summary>Ayrılan karşılık (kuruş). Teminatlı kısım için karşılık ayrılmaz.</summary>
    public long ProvisionAmount { get; private set; }

    /// <summary>Tahsili kesin olarak imkânsızlaşıp kayıttan düşüldüğü an.</summary>
    public DateTime? WrittenOffAt { get; private set; }

    public bool IsDoubtful => DoubtfulAt is not null && WrittenOffAt is null;

    // ── e-Fatura / e-Arşiv (GİB) ────────────────────────────────────────────────

    /// <summary>Evrensel Tekil Tanımlama Numarası (ETTN) — GİB'in UUID alanı.</summary>
    public Guid? Ettn { get; private set; }

    /// <summary>Senaryo: <c>efatura</c> (mükellef alıcı) | <c>earsiv</c> (mükellef olmayan).</summary>
    public string? EInvoiceScenario { get; private set; }

    /// <summary>GİB gönderim durumu: <c>pending</c>/<c>sent</c>/<c>accepted</c>/<c>rejected</c>/<c>error</c>.</summary>
    public string? EInvoiceStatus { get; private set; }

    public DateTime? EInvoiceSentAt { get; private set; }
    public string? EInvoiceError { get; private set; }

    public string? Meta { get; private set; }

    private LedgerInvoice() { }

    public static LedgerInvoice Create(
        string number, DateOnly issueDate, Guid? customerId = null, string? customerType = null,
        Guid? orderId = null, DateOnly? dueDate = null, string currency = "TRY",
        string? notes = null, string? terms = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);

        return new LedgerInvoice
        {
            PublicId = PublicIdGenerator.New("invoice"),
            Number = number.Trim(),
            IssueDate = issueDate,
            DueDate = dueDate,
            CustomerId = customerId,
            CustomerType = customerType?.Trim().ToLowerInvariant(),
            OrderId = orderId,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            Notes = notes?.Trim(),
            Terms = terms?.Trim(),
        };
    }

    /// <summary>Kalemlerden toplamları yeniden hesaplar. Tahsilat sonrası bakiye de burada güncellenir.</summary>
    public void Recalculate(IEnumerable<LedgerInvoiceItem> items)
    {
        Subtotal = items.Sum(i => i.LineTotal);
        TaxTotal = items.Sum(i => i.TaxAmount);

        var breakdown = VatWithholding.Calculate(
            TaxTotal, WithholdingNumerator, WithholdingDenominator);

        WithheldVat = breakdown.WithheldVat;
        Total = Subtotal + breakdown.CollectedVat;
        Balance = Total - AmountPaid;
    }

    /// <summary>
    /// Tevkifat oranını belirler ve toplamları tazeler. Deftere işlenmiş faturada
    /// değiştirilemez: tevkifat KDV beyanını doğrudan etkiler, sonradan değişmesi
    /// verilmiş beyanla defteri çelişkiye düşürür.
    /// </summary>
    public void SetWithholding(
        string? code, int numerator, int denominator, IEnumerable<LedgerInvoiceItem> items)
    {
        if (RevenueRecognized)
            throw new InvalidOperationException(
                "Deftere işlenmiş faturanın tevkifatı değiştirilemez; iptal edip yeniden düzenleyin.");

        if (!VatWithholding.IsValidRate(numerator, denominator))
            throw new ArgumentException("Tevkifat oranı geçersiz.", nameof(numerator));

        WithholdingCode = string.IsNullOrWhiteSpace(code) ? null : code.Trim();
        WithholdingNumerator = numerator;
        WithholdingDenominator = denominator;

        Recalculate(items);
    }

    public void MarkSent(DateTime at)
    {
        if (Status == InvoiceStatus.Draft) Status = InvoiceStatus.Sent;
        SentAt = at;
    }

    public void MarkViewed(DateTime at)
    {
        if (Status is InvoiceStatus.Sent) Status = InvoiceStatus.Viewed;
        ViewedAt ??= at;
    }

    /// <summary>
    /// Tahsilat işler; kalan bakiyeye göre durumu <c>Partial</c> veya <c>Paid</c> yapar.
    /// Fazla tahsilatı reddeder — muhasebe tarafında bakiyenin negatife düşmesini engeller.
    /// </summary>
    public bool RecordPayment(long amount, DateTime at)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        if (amount > Balance) return false;

        AmountPaid += amount;
        Balance = Total - AmountPaid;

        if (Balance == 0)
        {
            Status = InvoiceStatus.Paid;
            PaidAt = at;
        }
        else
        {
            Status = InvoiceStatus.Partial;
        }

        return true;
    }

    /// <summary>
    /// İşlenmiş tahsilatı geri alır — banka eşleşmesi bozulduğunda kullanılır.
    ///
    /// <para>Geri alma yolu olmadan eşleşme bozulunca fatura ödenmiş kalıyordu: para
    /// bankadan geri çıkmış olmasına rağmen fatura kapalı görünür, bir daha tahsilat
    /// beklenmezdi.</para>
    ///
    /// <para>Durum <c>Partial</c>'a ya da kalan sıfırsa <c>Sent</c>'e döner; ödeme tarihi
    /// silinir. Vade geçmişse bir sonraki <see cref="MarkOverdueIfDue"/> onu yeniden
    /// işaretler.</para>
    /// </summary>
    public bool ReversePayment(long amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        if (amount > AmountPaid) return false;

        AmountPaid -= amount;
        Balance = Total - AmountPaid;

        if (AmountPaid == 0)
        {
            Status = InvoiceStatus.Sent;
            PaidAt = null;
        }
        else
        {
            Status = InvoiceStatus.Partial;
            PaidAt = null;
        }

        return true;
    }

    /// <summary>Vadesi geçmiş gönderilmiş faturayı işaretler.</summary>
    public bool MarkOverdueIfDue(DateOnly today)
    {
        if (Status is not (InvoiceStatus.Sent or InvoiceStatus.Viewed or InvoiceStatus.Partial)) return false;
        if (DueDate is not { } due || due >= today) return false;

        Status = InvoiceStatus.Overdue;
        return true;
    }


    // ── Döviz ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Belgenin kaydedildiği kur (yerel parada 1). Deftere hangi TL tutarının yazıldığını
    /// belirler; sonradan değişen kur bu değeri <b>bozmaz</b>, farkı doğurur.
    /// </summary>
    public decimal ExchangeRate { get; private set; } = 1m;

    /// <summary>Son dönem sonu değerlemesinde kullanılan kur — hiç değerlenmediyse null.</summary>
    public decimal? RevaluedRate { get; private set; }

    public DateOnly? RevaluedAt { get; private set; }

    /// <summary>Değerlemenin başlangıç noktası: son değerleme kuru, yoksa kayıt kuru.</summary>
    public decimal EffectiveRate => RevaluedRate ?? ExchangeRate;

    /// <summary>Kayıt kurunu belirler; yalnızca deftere girmeden önce anlamlıdır.</summary>
    public void SetExchangeRate(decimal rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rate);
        ExchangeRate = rate;
    }

    /// <summary>
    /// Değerleme sonrası yeni kuru işaretler. Bir sonraki değerleme buradan devam eder;
    /// aynı dönem iki kez çalıştırılırsa fark sıfır çıkar ve kayıt üretilmez.
    /// </summary>
    public void ApplyRevaluation(decimal rate, DateOnly asOf)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rate);
        RevaluedRate = rate;
        RevaluedAt = asOf;
    }

    public void Cancel() => Status = InvoiceStatus.Canceled;
    public void MarkRevenueRecognized() => RevenueRecognized = true;

    // ── Şüpheli alacak geçişleri ────────────────────────────────────────────

    /// <summary>
    /// Alacağı şüpheli hâle getirir. Tahsil edilmiş ya da iptal edilmiş faturada
    /// anlamsızdır; kalan bakiye yoksa taşınacak bir şey de yoktur.
    /// </summary>
    public bool MarkDoubtful(string reason, long provisionAmount, DateTime at)
    {
        if (Balance <= 0 || DoubtfulAt is not null || Status == InvoiceStatus.Canceled) return false;

        DoubtfulAt = at;
        DoubtfulReason = string.IsNullOrWhiteSpace(reason) ? "Gerekçe belirtilmedi." : reason.Trim();

        // Karşılık alacağı aşamaz: aşarsa gider şişer ve dönem kârı olduğundan düşük çıkar.
        ProvisionAmount = Math.Clamp(provisionAmount, 0, Balance);
        return true;
    }

    /// <summary>Şüpheli alacak tahsil edildi; karşılık tahsil edilen kadar çözülür.</summary>
    public bool RecoverDoubtful(long amount, DateTime at)
    {
        if (!IsDoubtful || amount <= 0 || amount > Balance) return false;

        RecordPayment(amount, at);
        ProvisionAmount = Math.Max(0, ProvisionAmount - amount);

        // Tamamı tahsil edildiyse alacak artık şüpheli değil.
        if (Balance == 0) DoubtfulAt = null;

        return true;
    }

    /// <summary>
    /// Alacak kayıttan düşülür. Karşılık ayrılırken zaten gider yazıldığı için kayıttan
    /// düşme yeni bir gider doğurmaz — iki kez giderleştirmek dönem kârını çifte düşürür.
    /// </summary>
    public bool WriteOff(DateTime at)
    {
        if (!IsDoubtful) return false;

        WrittenOffAt = at;
        return true;
    }

    public void SetEInvoice(Guid ettn, string scenario, string status, DateTime? sentAt = null, string? error = null)
    {
        Ettn = ettn;
        EInvoiceScenario = scenario.Trim().ToLowerInvariant();
        EInvoiceStatus = status.Trim().ToLowerInvariant();
        EInvoiceSentAt = sentAt;
        EInvoiceError = error;
    }
}

/// <summary>
/// Fatura kalemi. KDV kalem bazında hesaplanır (TR'de farklı oranlar aynı faturada bulunabilir):
/// <c>satır tutarı = birim fiyat × miktar − iskonto</c>, <c>KDV = satır tutarı × oran</c>.
/// </summary>
public sealed class LedgerInvoiceItem : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid InvoiceId { get; private set; }
    public string Description { get; private set; } = null!;

    public decimal Quantity { get; private set; } = 1;
    public string? Unit { get; private set; }

    /// <summary>Birim fiyat (kuruş, KDV hariç).</summary>
    public long UnitPrice { get; private set; }

    /// <summary>İskonto (kuruş).</summary>
    public long Discount { get; private set; }

    /// <summary>KDV oranı yüzde olarak (TR: 20 / 10 / 1 / 0).</summary>
    public decimal TaxRate { get; private set; }

    /// <summary>Satır tutarı (kuruş, KDV hariç, iskonto düşülmüş).</summary>
    public long LineTotal { get; private set; }

    /// <summary>Satır KDV tutarı (kuruş).</summary>
    public long TaxAmount { get; private set; }

    public int Sequence { get; private set; }

    private LedgerInvoiceItem() { }

    public static LedgerInvoiceItem Create(
        Guid invoiceId, string description, long unitPrice, decimal quantity = 1,
        decimal taxRate = VatRates.Standard, long discount = 0, string? unit = null, int sequence = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentOutOfRangeException.ThrowIfNegative(unitPrice);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        var item = new LedgerInvoiceItem
        {
            InvoiceId = invoiceId,
            Description = description.Trim(),
            UnitPrice = unitPrice,
            Quantity = quantity,
            TaxRate = taxRate,
            Discount = discount,
            Unit = unit?.Trim(),
            Sequence = sequence,
        };

        item.Recalculate();
        return item;
    }

    /// <summary>
    /// Satır ve KDV tutarını hesaplar. Kuruş tam sayı olduğundan yuvarlama <c>MidpointRounding.AwayFromZero</c>
    /// ile yapılır — TR fatura pratiğinde yaygın olan yön budur.
    /// </summary>
    private void Recalculate()
    {
        var gross = decimal.Round(UnitPrice * Quantity, 0, MidpointRounding.AwayFromZero);
        LineTotal = Math.Max(0, (long)gross - Discount);
        TaxAmount = (long)decimal.Round(LineTotal * TaxRate / 100m, 0, MidpointRounding.AwayFromZero);
    }
}

/// <summary>Türkiye KDV oranları (yüzde).</summary>
public static class VatRates
{
    /// <summary>Genel oran — %20.</summary>
    public const decimal Standard = 20m;

    /// <summary>İndirimli oran — %10 (gıda, konaklama vb.).</summary>
    public const decimal Reduced = 10m;

    /// <summary>Süper indirimli oran — %1 (temel gıda, gazete vb.).</summary>
    public const decimal SuperReduced = 1m;

    /// <summary>İstisna / %0.</summary>
    public const decimal Zero = 0m;

    public static IReadOnlyList<decimal> All { get; } = [Standard, Reduced, SuperReduced, Zero];
}
