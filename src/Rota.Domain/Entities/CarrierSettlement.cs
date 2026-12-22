using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Hakedişin yaşam döngüsü.</summary>
public enum SettlementStatus
{
    /// <summary>Taslak — satırlar düzenlenebilir, muhasebeye yansımaz.</summary>
    Draft = 0,

    /// <summary>Onaylandı — gider tahakkuk etti (740 borç / 320 alacak), satırlar kilitlendi.</summary>
    Approved = 1,

    /// <summary>Kısmen ödendi.</summary>
    PartiallyPaid = 2,

    /// <summary>Tamamı ödendi.</summary>
    Paid = 3,

    /// <summary>İptal edildi — onaylıysa ters kayıtla nötrlenir.</summary>
    Cancelled = 4,
}

/// <summary>Hakediş satırının niteliği.</summary>
public enum SettlementLineType
{
    /// <summary>Sefer navlunu — taşerona ödenen ana taşıma bedeli.</summary>
    Linehaul = 0,

    /// <summary>Ek hizmet — bekleme, ekstra durak, hamaliye.</summary>
    Accessorial = 1,

    /// <summary>Yakıt farkı — taşerona yansıtılan motorin zammı.</summary>
    FuelSurcharge = 2,

    /// <summary>Kesinti — hasar, ceza, eksik teslim. Tutar hakedişten düşülür.</summary>
    Deduction = 3,

    /// <summary>Avans mahsubu — önceden ödenen tutarın düşülmesi.</summary>
    AdvanceOffset = 4,

    /// <summary>Diğer — açıklama zorunlu.</summary>
    Other = 99,
}

/// <summary>
/// Taşıyıcı hakedişi — taşerona/tedarikçiye dönem sonunda ödenecek tutarın belgesi.
///
/// <para>Taşeron çalıştıran her nakliyecinin ayda bir yaptığı iş; Excel'de yapılıyorsa kaçak
/// vardır. Sistemde muhasebe altyapısı (320 Satıcılar) hazırdı ama <b>belge ve akış yoktu</b>:
/// cüzdandaki <c>payout</c> sürücü ödemesi içindir, taşıyıcı cari hesabı için değil.</para>
///
/// <para><b>Onay eşiği:</b> taslakken satırlar serbestçe düzenlenir ve muhasebeye hiçbir şey
/// yansımaz. Onaylandığı anda gider tahakkuk eder (740 borç / 320 alacak) ve satırlar kilitlenir —
/// tahakkuk etmiş bir gideri sessizce değiştirmek mizanı bozar.</para>
/// </summary>
public sealed class CarrierSettlement : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial, IVersioned
{
    /// <summary>
    /// İyimser kilit sürümü. Kaydetme sırasında interceptor artırır; iki eşzamanlı
    /// güncellemeden ikincisi <c>DbUpdateConcurrencyException</c> alır ve sessizce
    /// üzerine yazamaz.
    /// </summary>
    public int Version { get; set; }

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Hakediş numarası (ör. <c>HAK2026000001</c>).</summary>
    public string Number { get; private set; } = null!;

    /// <summary>Taşıyıcı (Fleet-Ops <see cref="Vendor"/>).</summary>
    public Guid VendorId { get; private set; }

    /// <summary>Hakedişin kapsadığı dönem — bu aralıktaki seferler ve ücretler girer.</summary>
    public DateOnly PeriodStart { get; private set; }
    public DateOnly PeriodEnd { get; private set; }

    public SettlementStatus Status { get; private set; } = SettlementStatus.Draft;

    public DateOnly IssueDate { get; private set; }
    public DateOnly? DueDate { get; private set; }

    // ── Tutarlar (kuruş) ────────────────────────────────────────────────────

    /// <summary>Kesinti öncesi hakediş toplamı.</summary>
    public long Subtotal { get; private set; }

    /// <summary>Kesintiler ve avans mahsupları toplamı (pozitif tutulur, toplamdan düşülür).</summary>
    public long DeductionTotal { get; private set; }

    /// <summary>Ödenecek net tutar = <see cref="Subtotal"/> − <see cref="DeductionTotal"/>.</summary>
    public long Total { get; private set; }

    public long AmountPaid { get; private set; }

    public string Currency { get; private set; } = "TRY";

    public DateTime? ApprovedAt { get; private set; }
    public DateTime? PaidAt { get; private set; }
    public string? PaymentReference { get; private set; }

    /// <summary>Gider tahakkuku yevmiyesi — mükerrer tahakkuku engeller.</summary>
    public Guid? ExpenseJournalId { get; private set; }

    public string? Notes { get; private set; }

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


    private CarrierSettlement() { }

    public static CarrierSettlement Create(
        string number, Guid vendorId, DateOnly periodStart, DateOnly periodEnd,
        DateOnly issueDate, DateOnly? dueDate = null, string currency = "TRY", string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        if (periodEnd < periodStart)
            throw new ArgumentException("Dönem bitişi başlangıçtan önce olamaz.", nameof(periodEnd));

        return new CarrierSettlement
        {
            PublicId = PublicIdGenerator.New("settlement"),
            Number = number.Trim().ToUpperInvariant(),
            VendorId = vendorId,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            IssueDate = issueDate,
            DueDate = dueDate,
            Currency = currency,
            Notes = notes?.Trim(),
        };
    }

    /// <summary>Hakediş numarası: <c>HAK</c> + yıl + 6 haneli sıra.</summary>
    public static string BuildNumber(int year, int sequence) => $"HAK{year:0000}{sequence:000000}";

    /// <summary>Satırlar düzenlenebilir mi — yalnızca taslakta.</summary>
    public bool IsEditable => Status == SettlementStatus.Draft;

    /// <summary>Satır toplamlarından tutarları yeniden hesaplar.</summary>
    public void Recalculate(long subtotal, long deductionTotal)
    {
        EnsureEditable();

        Subtotal = Math.Max(0, subtotal);
        DeductionTotal = Math.Max(0, deductionTotal);

        // Kesintiler hakedişi aşarsa net sıfırlanır — taşıyıcıya negatif ödeme yapılmaz,
        // kalan bakiye sonraki döneme devreder (operatör notla takip eder).
        Total = Math.Max(0, Subtotal - DeductionTotal);
    }

    public void SetDueDate(DateOnly? dueDate)
    {
        EnsureEditable();
        DueDate = dueDate;
    }

    public void SetNotes(string? notes) => Notes = notes?.Trim();

    /// <summary>
    /// Hakedişi onaylar. Bu andan sonra satırlar kilitlenir ve gider muhasebeye yansır;
    /// yevmiye kaydını çağıran servis oluşturur ve kimliğini buraya işler.
    /// </summary>
    public void Approve(DateTime utcNow)
    {
        if (Status != SettlementStatus.Draft)
            throw new InvalidOperationException("Yalnızca taslak hakediş onaylanabilir.");
        if (Total <= 0)
            throw new InvalidOperationException("Sıfır tutarlı hakediş onaylanamaz.");

        Status = SettlementStatus.Approved;
        ApprovedAt = utcNow;
    }

    public void AttachExpenseJournal(Guid journalId) => ExpenseJournalId = journalId;

    /// <summary>
    /// Ödeme işler. Fazla ödeme reddedilir — taşıyıcıya borçtan fazlasını ödemek cari hesabı
    /// bozar ve muhasebede alacak bakiye üretir.
    /// </summary>
    public void RecordPayment(long amount, DateTime utcNow, string? reference = null)
    {
        if (Status is not (SettlementStatus.Approved or SettlementStatus.PartiallyPaid))
            throw new InvalidOperationException("Yalnızca onaylanmış hakedişe ödeme işlenebilir.");
        if (amount <= 0)
            throw new ArgumentException("Ödeme tutarı sıfırdan büyük olmalı.", nameof(amount));
        if (AmountPaid + amount > Total)
            throw new InvalidOperationException("Ödeme hakediş tutarını aşamaz.");

        AmountPaid += amount;
        if (!string.IsNullOrWhiteSpace(reference)) PaymentReference = reference.Trim();

        if (AmountPaid >= Total)
        {
            Status = SettlementStatus.Paid;
            PaidAt = utcNow;
        }
        else
        {
            Status = SettlementStatus.PartiallyPaid;
        }
    }

    /// <summary>
    /// İşlenmiş ödemeyi geri alır — banka eşleşmesi bozulduğunda kullanılır.
    ///
    /// <para>Geri alma yolu olmadan eşleşme bozulunca hakediş ödenmiş kalıyor, hem cari
    /// hesap hem ödeme listesi taşıyıcıya borcu kapanmış gösteriyordu.</para>
    /// </summary>
    public bool ReversePayment(long amount)
    {
        if (amount <= 0 || amount > AmountPaid) return false;

        AmountPaid -= amount;

        // Onaylı duruma dönüyor: ödeme kalmadıysa hiç ödenmemiş, kaldıysa kısmi.
        Status = AmountPaid == 0 ? SettlementStatus.Approved : SettlementStatus.PartiallyPaid;
        PaidAt = null;

        return true;
    }

    /// <summary>
    /// İptal eder. Ödeme yapılmışsa engellenir — para çıkmışsa belge iptal edilemez,
    /// iade işlemi ayrı yürütülür.
    /// </summary>
    public void Cancel()
    {
        if (AmountPaid > 0)
            throw new InvalidOperationException("Ödemesi yapılmış hakediş iptal edilemez.");
        if (Status == SettlementStatus.Cancelled) return;

        Status = SettlementStatus.Cancelled;
    }

    public long OutstandingAmount => Math.Max(0, Total - AmountPaid);

    private void EnsureEditable()
    {
        if (!IsEditable)
            throw new InvalidOperationException("Onaylanmış hakediş değiştirilemez.");
    }
}

/// <summary>
/// Hakediş satırı. Kesinti satırları (<see cref="SettlementLineType.Deduction"/>,
/// <see cref="SettlementLineType.AdvanceOffset"/>) tutarı <b>pozitif</b> tutar; toplamdan
/// düşülmeleri <see cref="IsDeduction"/> ile belirlenir — negatif tutar taşımak yuvarlama ve
/// raporlamada işaret hatalarına yol açar.
/// </summary>
public sealed class CarrierSettlementLine : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid SettlementId { get; private set; }
    public int Sequence { get; private set; }

    public SettlementLineType Type { get; private set; }

    /// <summary>Kaynak sefer — navlun satırlarında dolu.</summary>
    public Guid? ManifestId { get; private set; }

    /// <summary>Kaynak sipariş — ek hizmet satırlarında dolu.</summary>
    public Guid? OrderId { get; private set; }

    /// <summary>Kaynak ücret kalemi; iki kez hakedişe girmesini engeller.</summary>
    public Guid? OrderChargeId { get; private set; }

    public string Description { get; private set; } = null!;

    public decimal Quantity { get; private set; } = 1;
    public long UnitPrice { get; private set; }
    public long Amount { get; private set; }

    public string? Notes { get; private set; }

    private CarrierSettlementLine() { }

    public static CarrierSettlementLine Create(
        Guid settlementId, int sequence, SettlementLineType type, string description,
        long amount, decimal quantity = 1, long? unitPrice = null,
        Guid? manifestId = null, Guid? orderId = null, Guid? orderChargeId = null,
        string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        if (amount < 0) throw new ArgumentException("Tutar negatif olamaz — kesinti de pozitif girilir.", nameof(amount));

        return new CarrierSettlementLine
        {
            SettlementId = settlementId,
            Sequence = sequence,
            Type = type,
            Description = description.Trim(),
            Amount = amount,
            Quantity = quantity,
            UnitPrice = unitPrice ?? (quantity == 0 ? amount : (long)Math.Round(amount / quantity)),
            ManifestId = manifestId,
            OrderId = orderId,
            OrderChargeId = orderChargeId,
            Notes = notes?.Trim(),
        };
    }

    /// <summary>Bu satır hakedişten düşülüyor mu?</summary>
    public bool IsDeduction =>
        Type is SettlementLineType.Deduction or SettlementLineType.AdvanceOffset;

    public void Update(string description, long amount, decimal quantity, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        if (amount < 0) throw new ArgumentException("Tutar negatif olamaz.", nameof(amount));

        Description = description.Trim();
        Amount = amount;
        Quantity = quantity;
        UnitPrice = quantity == 0 ? amount : (long)Math.Round(amount / quantity);
        Notes = notes?.Trim();
    }
}
