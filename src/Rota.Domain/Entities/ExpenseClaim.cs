using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Gider türü. Her tür bir Tekdüzen gider hesabına düşer; hangi hesaba yazılacağı
/// tartışma konusu olmasın diye eşleme tek yerde durur.
/// </summary>
public enum ExpenseCategory
{
    /// <summary>Akaryakıt — sefere bağlanamayan ikmal (jeneratör, servis aracı).</summary>
    Fuel = 0,

    /// <summary>Araç bakım, onarım, lastik.</summary>
    VehicleMaintenance = 1,

    /// <summary>Sigorta ve kasko primi.</summary>
    Insurance = 2,

    /// <summary>Muayene, ruhsat, harç, vergi ve resmî ödemeler.</summary>
    Statutory = 3,

    /// <summary>Ofis kirası, aidat, elektrik, su, doğalgaz.</summary>
    Office = 4,

    /// <summary>Telefon, internet, yazılım aboneliği.</summary>
    Communication = 5,

    /// <summary>Kırtasiye, temizlik, sarf malzemesi.</summary>
    Supplies = 6,

    /// <summary>Danışmanlık, mali müşavir, avukatlık.</summary>
    Professional = 7,

    /// <summary>Reklam, tanıtım, fuar.</summary>
    Marketing = 8,

    /// <summary>Personel yemek, servis, eğitim.</summary>
    Personnel = 9,

    /// <summary>Banka masrafı, komisyon, faiz.</summary>
    Financial = 10,

    /// <summary>Harcırah — sefere bağlanmamış konaklama/yemek.</summary>
    Travel = 11,

    /// <summary>Diğer — açıklama zorunlu.</summary>
    Other = 99,
}

/// <summary>
/// Harcamanın belgesi.
///
/// <para><b>Neden önemli:</b> KDV indirimi belgeye bağlıdır. Fatura ve serbest meslek
/// makbuzundaki KDV indirilebilir; perakende satış fişinde kural dar olduğu için
/// varsayılan olarak indirilmez. Varsayılan yalnızca başlangıç değeridir — mali müşavir
/// aksini söylerse satır bazında değiştirilebilir.</para>
/// </summary>
public enum ExpenseDocumentKind
{
    /// <summary>Fatura.</summary>
    Invoice = 0,

    /// <summary>Perakende satış fişi / ÖKC fişi.</summary>
    Receipt = 1,

    /// <summary>Serbest meslek makbuzu.</summary>
    SelfEmployedVoucher = 2,

    /// <summary>Gider pusulası — belgesiz alımda düzenlenir.</summary>
    ExpenseNote = 3,

    /// <summary>Belge yok (ceza, harç dekontu vb.).</summary>
    None = 4,
}

/// <summary>Masraf fişinin durumu.</summary>
public enum ExpenseClaimStatus
{
    /// <summary>Hazırlanıyor — sahibi değiştirebilir.</summary>
    Draft = 0,

    /// <summary>Onaya gönderildi — artık değiştirilemez.</summary>
    Submitted = 1,

    /// <summary>Onaylandı, muhasebeye yazıldı.</summary>
    Approved = 2,

    /// <summary>Reddedildi — gerekçesiyle sahibine döner.</summary>
    Rejected = 3,

    /// <summary>Ödendi ya da avanstan mahsup edildi.</summary>
    Settled = 4,
}

/// <summary>Masrafın kimin kesesinden çıktığı — muhasebe karşılığını belirler.</summary>
public enum ExpensePaymentMethod
{
    /// <summary>Personel kendi cebinden ödedi; şirket ona borçlanır (335).</summary>
    Reimbursable = 0,

    /// <summary>Şirket kasasından nakit ödendi (100).</summary>
    CompanyCash = 1,

    /// <summary>Şirket banka hesabından ödendi (102).</summary>
    CompanyBank = 2,

    /// <summary>Tedarikçiye borçlanıldı, sonra ödenecek (320).</summary>
    OnAccount = 3,

    /// <summary>Verilmiş yol avansından harcandı (196).</summary>
    FromAdvance = 4,
}

/// <summary>
/// Masraf fişi — sefere bağlanamayan giderlerin toplandığı belge.
///
/// <para><b>Neden gerekli:</b> sistemde yalnızca sefer gideri vardı
/// (<see cref="TripExpense"/>) ve o bile deftere yazılmıyordu. Ofis kirası, sigorta,
/// mali müşavir ücreti gibi giderlerin girileceği hiçbir yer yoktu; şirketin gerçek
/// gider tablosu bu yüzden eksikti.</para>
///
/// <para>Fiş bir <b>onay belgesidir</b>: gönderildikten sonra değişmez, onaylandığında
/// muhasebeleşir, ödendiğinde kapanır. Her adım ayrı bir yevmiye kaydı doğurur.</para>
/// </summary>
public sealed class ExpenseClaim : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Belge numarası (<c>MSR-2026-0001</c>).</summary>
    public string Number { get; private set; } = null!;

    /// <summary>Fişi düzenleyen — personel kullanıcısı.</summary>
    public Guid? SubmitterId { get; private set; }

    /// <summary>Sürücü masrafıysa sürücü kaydı.</summary>
    public Guid? DriverId { get; private set; }

    /// <summary>Masraf bir araca aitse (bakım, sigorta) araç kaydı.</summary>
    public Guid? VehicleId { get; private set; }

    public string Title { get; private set; } = null!;
    public DateOnly ClaimDate { get; private set; }

    public ExpenseClaimStatus Status { get; private set; } = ExpenseClaimStatus.Draft;
    public ExpensePaymentMethod PaymentMethod { get; private set; } = ExpensePaymentMethod.Reimbursable;

    /// <summary><see cref="ExpensePaymentMethod.FromAdvance"/> ise mahsup edilecek avans.</summary>
    public Guid? CashAdvanceId { get; private set; }

    /// <summary>KDV hariç toplam (kuruş).</summary>
    public long Subtotal { get; private set; }

    /// <summary>İndirilebilir KDV toplamı (kuruş).</summary>
    public long DeductibleVat { get; private set; }

    /// <summary>
    /// İndirilemeyen KDV (kuruş). Gidere eklenir — indirilemeyen KDV maliyetin
    /// parçasıdır, ayrı bir varlık değildir.
    /// </summary>
    public long NonDeductibleVat { get; private set; }

    /// <summary>Ödenecek genel toplam (kuruş).</summary>
    public long Total { get; private set; }

    public string Currency { get; private set; } = "TRY";

    public DateTime? SubmittedAt { get; private set; }
    public DateTime? ApprovedAt { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTime? SettledAt { get; private set; }

    public string? RejectionReason { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>Muhasebe kaydı yazıldı mı — mükerrer kayıt engeli.</summary>
    public bool Posted { get; private set; }

    private ExpenseClaim() { }

    public static ExpenseClaim Create(
        string number, string title, DateOnly claimDate,
        ExpensePaymentMethod paymentMethod = ExpensePaymentMethod.Reimbursable,
        Guid? submitterId = null, Guid? driverId = null, Guid? vehicleId = null,
        Guid? cashAdvanceId = null, string currency = "TRY", string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        if (paymentMethod == ExpensePaymentMethod.FromAdvance && cashAdvanceId is null)
            throw new ArgumentException("Avanstan mahsup için avans kaydı gerekli.", nameof(cashAdvanceId));

        return new ExpenseClaim
        {
            PublicId = PublicIdGenerator.New("expense"),
            Number = number.Trim(),
            Title = title.Trim(),
            ClaimDate = claimDate,
            PaymentMethod = paymentMethod,
            SubmitterId = submitterId,
            DriverId = driverId,
            VehicleId = vehicleId,
            CashAdvanceId = cashAdvanceId,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            Notes = notes?.Trim(),
        };
    }

    /// <summary>Kalemlerden toplamları yeniden hesaplar.</summary>
    public void Recalculate(IEnumerable<ExpenseClaimLine> lines)
    {
        var list = lines.ToList();

        Subtotal = list.Sum(l => l.NetAmount);
        DeductibleVat = list.Where(l => l.IsVatDeductible).Sum(l => l.VatAmount);
        NonDeductibleVat = list.Where(l => !l.IsVatDeductible).Sum(l => l.VatAmount);
        Total = Subtotal + DeductibleVat + NonDeductibleVat;
    }

    /// <summary>Taslak dışındaki fiş değiştirilemez — onaya giden belge sabit kalmalı.</summary>
    public bool CanEdit => Status == ExpenseClaimStatus.Draft;

    public bool Submit(DateTime at)
    {
        if (Status is not (ExpenseClaimStatus.Draft or ExpenseClaimStatus.Rejected)) return false;
        if (Total <= 0) return false;

        Status = ExpenseClaimStatus.Submitted;
        SubmittedAt = at;
        RejectionReason = null;
        return true;
    }

    public bool Approve(Guid approvedBy, DateTime at)
    {
        if (Status != ExpenseClaimStatus.Submitted) return false;

        Status = ExpenseClaimStatus.Approved;
        ApprovedBy = approvedBy;
        ApprovedAt = at;
        return true;
    }

    public bool Reject(string reason, DateTime at)
    {
        if (Status != ExpenseClaimStatus.Submitted) return false;

        Status = ExpenseClaimStatus.Rejected;
        RejectionReason = string.IsNullOrWhiteSpace(reason) ? "Gerekçe belirtilmedi." : reason.Trim();
        SubmittedAt = at;
        return true;
    }

    public void MarkPosted() => Posted = true;

    public bool Settle(DateTime at)
    {
        if (Status != ExpenseClaimStatus.Approved) return false;

        Status = ExpenseClaimStatus.Settled;
        SettledAt = at;
        return true;
    }

    /// <summary>Personelin cebinden çıktıysa geri ödenecek; şirket ödediyse ödeme adımı yoktur.</summary>
    public bool RequiresPayout => PaymentMethod == ExpensePaymentMethod.Reimbursable;

    /// <summary>
    /// Giderin karşı hesabı: kimin kesesinden çıktıysa oraya yazılır.
    /// </summary>
    public string CounterAccount => PaymentMethod switch
    {
        ExpensePaymentMethod.Reimbursable => ChartOfAccounts.EmployeePayables,
        ExpensePaymentMethod.CompanyCash => ChartOfAccounts.Cash,
        ExpensePaymentMethod.CompanyBank => ChartOfAccounts.Bank,
        ExpensePaymentMethod.OnAccount => ChartOfAccounts.AccountsPayable,
        ExpensePaymentMethod.FromAdvance => ChartOfAccounts.EmployeeAdvances,
        _ => ChartOfAccounts.AccountsPayable,
    };

    public static string Label(ExpenseClaimStatus status) => status switch
    {
        ExpenseClaimStatus.Draft => "Taslak",
        ExpenseClaimStatus.Submitted => "Onay bekliyor",
        ExpenseClaimStatus.Approved => "Onaylandı",
        ExpenseClaimStatus.Rejected => "Reddedildi",
        ExpenseClaimStatus.Settled => "Kapandı",
        _ => status.ToString(),
    };

    public static string Label(ExpensePaymentMethod method) => method switch
    {
        ExpensePaymentMethod.Reimbursable => "Personel ödedi",
        ExpensePaymentMethod.CompanyCash => "Şirket kasası",
        ExpensePaymentMethod.CompanyBank => "Şirket bankası",
        ExpensePaymentMethod.OnAccount => "Cari hesaba",
        ExpensePaymentMethod.FromAdvance => "Avanstan mahsup",
        _ => method.ToString(),
    };

    public static string Label(ExpenseCategory category) => category switch
    {
        ExpenseCategory.Fuel => "Akaryakıt",
        ExpenseCategory.VehicleMaintenance => "Araç bakım/onarım",
        ExpenseCategory.Insurance => "Sigorta",
        ExpenseCategory.Statutory => "Vergi, harç, muayene",
        ExpenseCategory.Office => "Ofis ve kira",
        ExpenseCategory.Communication => "İletişim ve yazılım",
        ExpenseCategory.Supplies => "Kırtasiye ve sarf",
        ExpenseCategory.Professional => "Danışmanlık ve müşavirlik",
        ExpenseCategory.Marketing => "Reklam ve tanıtım",
        ExpenseCategory.Personnel => "Personel giderleri",
        ExpenseCategory.Financial => "Banka ve finansman",
        ExpenseCategory.Travel => "Seyahat ve konaklama",
        ExpenseCategory.Other => "Diğer",
        _ => category.ToString(),
    };

    public static string Label(ExpenseDocumentKind kind) => kind switch
    {
        ExpenseDocumentKind.Invoice => "Fatura",
        ExpenseDocumentKind.Receipt => "Fiş",
        ExpenseDocumentKind.SelfEmployedVoucher => "Serbest meslek makbuzu",
        ExpenseDocumentKind.ExpenseNote => "Gider pusulası",
        ExpenseDocumentKind.None => "Belgesiz",
        _ => kind.ToString(),
    };
}

/// <summary>
/// Masraf fişinin tek kalemi. KDV kalem bazında hesaplanır: aynı fişte %20 akaryakıt
/// ile %10 yemek bir arada bulunabilir.
/// </summary>
public sealed class ExpenseClaimLine : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid ClaimId { get; private set; }
    public int Sequence { get; private set; }

    public ExpenseCategory Category { get; private set; }
    public string Description { get; private set; } = null!;
    public DateOnly IncurredOn { get; private set; }

    /// <summary>KDV hariç tutar (kuruş).</summary>
    public long NetAmount { get; private set; }

    public decimal VatRate { get; private set; }

    /// <summary>Hesaplanan KDV (kuruş).</summary>
    public long VatAmount { get; private set; }

    public ExpenseDocumentKind DocumentKind { get; private set; }
    public string? DocumentNo { get; private set; }

    /// <summary>Satıcının unvanı — belge dökümünde gerekir.</summary>
    public string? SupplierName { get; private set; }

    /// <summary>Satıcının VKN/TCKN'si.</summary>
    public string? SupplierTaxNumber { get; private set; }

    /// <summary>KDV bu kalemde indirilebilir mi.</summary>
    public bool IsVatDeductible { get; private set; }

    /// <summary>Fiş/fatura görseli — <see cref="StoredFile"/> referansı.</summary>
    public Guid? ReceiptFileId { get; private set; }

    private ExpenseClaimLine() { }

    public static ExpenseClaimLine Create(
        Guid claimId, ExpenseCategory category, string description, DateOnly incurredOn,
        long netAmount, decimal vatRate = 0.20m,
        ExpenseDocumentKind documentKind = ExpenseDocumentKind.Invoice,
        string? documentNo = null, string? supplierName = null, string? supplierTaxNumber = null,
        bool? vatDeductible = null, Guid? receiptFileId = null, int sequence = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentOutOfRangeException.ThrowIfNegative(netAmount);
        ArgumentOutOfRangeException.ThrowIfNegative(vatRate);

        var line = new ExpenseClaimLine
        {
            ClaimId = claimId,
            Category = category,
            Description = description.Trim(),
            IncurredOn = incurredOn,
            NetAmount = netAmount,
            VatRate = vatRate,
            DocumentKind = documentKind,
            DocumentNo = documentNo?.Trim(),
            SupplierName = supplierName?.Trim(),
            SupplierTaxNumber = supplierTaxNumber?.Trim(),
            IsVatDeductible = vatDeductible ?? IsDeductibleByDefault(documentKind),
            ReceiptFileId = receiptFileId,
            Sequence = sequence,
        };

        line.Recalculate();
        return line;
    }

    public void Update(long netAmount, decimal vatRate, string description, DateOnly incurredOn)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(netAmount);

        NetAmount = netAmount;
        VatRate = vatRate;
        Description = string.IsNullOrWhiteSpace(description) ? Description : description.Trim();
        IncurredOn = incurredOn;
        Recalculate();
    }

    public void SetVatDeductible(bool deductible) => IsVatDeductible = deductible;

    public void AttachReceipt(Guid fileId) => ReceiptFileId = fileId;

    public void Recalculate() =>
        VatAmount = (long)Math.Round(NetAmount * VatRate, MidpointRounding.AwayFromZero);

    /// <summary>Kaleme düşen toplam (KDV dahil).</summary>
    public long GrossAmount => NetAmount + VatAmount;

    /// <summary>
    /// Gider hesabı eşlemesi. Araç ve yakıt giderleri hizmet üretim maliyetine (740)
    /// yazılır — bunlar taşımanın doğrudan maliyetidir, genel yönetim gideri değil.
    /// </summary>
    public string LedgerAccountCode => Category switch
    {
        ExpenseCategory.Fuel or ExpenseCategory.VehicleMaintenance or ExpenseCategory.Travel
            => ChartOfAccounts.ServiceCost,
        ExpenseCategory.Marketing => ChartOfAccounts.MarketingExpenses,
        ExpenseCategory.Financial => ChartOfAccounts.FinancingExpenses,
        _ => ChartOfAccounts.AdminExpenses,
    };

    /// <summary>
    /// KDV indirimi belgeye bağlıdır: fatura ve serbest meslek makbuzunda indirilir,
    /// fişte ve belgesiz harcamada varsayılan olarak indirilmez.
    /// </summary>
    public static bool IsDeductibleByDefault(ExpenseDocumentKind kind) =>
        kind is ExpenseDocumentKind.Invoice or ExpenseDocumentKind.SelfEmployedVoucher;
}
