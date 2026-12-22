using Rota.Domain.Common;
using Rota.Domain.Enums;

namespace Rota.Domain.Entities;

/// <summary>
/// Muhasebe hesabı (Fleetbase Ledger <c>Account</c> karşılığı). <see cref="Code"/> Türkiye
/// <b>Tekdüzen Hesap Planı</b> kodudur (100 Kasa, 120 Alıcılar, 600 Yurt İçi Satışlar…), şirket
/// içinde tekildir. <see cref="Balance"/> önbelleklenmiş bakiyedir — tek doğru kaynak yevmiye
/// kayıtlarıdır; bakiye yalnızca <c>LedgerService</c> üzerinden, kayıtla birlikte güncellenir.
/// </summary>
public sealed class LedgerAccount : BaseAuditableSoftDeleteEntity, ICompanyScoped, IVersioned
{
    /// <summary>
    /// İyimser kilit sürümü. Kaydetme sırasında interceptor artırır; iki eşzamanlı
    /// güncellemeden ikincisi <c>DbUpdateConcurrencyException</c> alır ve sessizce
    /// üzerine yazamaz.
    /// </summary>
    public int Version { get; set; }

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Tekdüzen Hesap Planı kodu (ör. <c>120</c>, <c>600</c>). Şirket içinde tekil.</summary>
    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }
    public AccountType Type { get; private set; }

    /// <summary>Önbelleklenmiş bakiye (kuruş). İşaret normal bakiye yönüne göredir.</summary>
    public long Balance { get; private set; }

    public string Currency { get; private set; } = "TRY";

    /// <summary>Sistem hesabı — silinemez, otomatik kayıtların hedefidir.</summary>
    public bool IsSystemAccount { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>Üst hesap — hesap planı ağacı (ör. 120 altında 120.01 müşteri detayı).</summary>
    public Guid? ParentId { get; private set; }

    public string? Meta { get; private set; }

    private LedgerAccount() { }

    public static LedgerAccount Create(
        string code, string name, AccountType type, string? description = null,
        bool isSystemAccount = false, string currency = "TRY", Guid? parentId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new LedgerAccount
        {
            PublicId = PublicIdGenerator.New("account"),
            Code = code.Trim(),
            Name = name.Trim(),
            Type = type,
            Description = description?.Trim(),
            IsSystemAccount = isSystemAccount,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            ParentId = parentId,
        };
    }

    public void Update(string name, string? description, bool isActive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Description = description?.Trim();
        IsActive = isActive;
    }

    /// <summary>
    /// Bakiyeyi bir kayıt tutarı kadar hareket ettirir. <paramref name="debit"/> true ise hesap
    /// borçlandırılır. Borç bakiyeli hesapta borç artırır, alacak bakiyeli hesapta azaltır — normal
    /// bakiye kuralı burada tek yerde uygulanır.
    /// </summary>
    public void ApplyEntry(long amount, bool debit)
    {
        var increasesOnDebit = IsDebitNormal(Type);
        Balance += (debit == increasesOnDebit) ? amount : -amount;
    }

    /// <summary>Yeniden hesaplanan bakiyeyi yazar (mutabakat sonrası).</summary>
    public void SetBalance(long balance) => Balance = balance;

    /// <summary>Hesap borç bakiyeli mi (aktif/gider) — değilse alacak bakiyelidir.</summary>
    public static bool IsDebitNormal(AccountType type) =>
        type is AccountType.Asset or AccountType.Expense;
}

/// <summary>
/// Türkiye Tekdüzen Hesap Planı'ndan Rota'nın kullandığı çekirdek hesaplar. Otomatik kayıtlar
/// (fatura, tahsilat, cüzdan, mağaza satışı) bu kodlara yazar; şirket açılışında seed edilir.
/// </summary>
public static class ChartOfAccounts
{
    public const string Cash = "100";              // Kasa
    public const string ChequesReceived = "101";   // Alınan çekler
    public const string ChequesIssued = "103";     // Verilen çekler ve ödeme emirleri
    public const string Bank = "102";              // Bankalar
    public const string AccountsReceivable = "120"; // Alıcılar
    public const string OtherReceivables = "136";  // Diğer çeşitli alacaklar
    public const string DeductibleVat = "191";     // İndirilecek KDV
    public const string CarriedForwardVat = "190"; // Devreden KDV
    public const string DoubtfulReceivables = "128";      // Şüpheli ticari alacaklar
    public const string DoubtfulProvision = "129";        // Şüpheli ticari alacaklar karşılığı (-)
    public const string EmployeeAdvances = "196";  // Personel avansları (yol avansı)
    public const string Merchandise = "153";       // Ticari mallar ve malzeme stoğu
    public const string Buildings = "252";         // Binalar
    public const string PlantAndMachinery = "253"; // Tesis, makine ve cihazlar
    public const string Vehicles = "254";          // Taşıtlar
    public const string Fixtures = "255";          // Demirbaşlar
    public const string AccumulatedDepreciation = "257"; // Birikmiş amortismanlar
    public const string IntangibleRights = "260";  // Haklar
    public const string LeaseholdImprovements = "264"; // Özel maliyetler
    public const string AccumulatedAmortisation = "268"; // Birikmiş amortismanlar (maddi olmayan)
    public const string AccountsPayable = "320";   // Satıcılar
    public const string EmployeePayables = "335";  // Personele borçlar (masraf iadesi)
    public const string OtherPayables = "336";     // Diğer çeşitli borçlar (cüzdan bakiyeleri)
    public const string TaxesPayable = "360";      // Ödenecek vergi ve fonlar
    public const string SocialSecurityPayable = "361"; // Ödenecek sosyal güvenlik kesintileri
    public const string CalculatedVat = "391";     // Hesaplanan KDV
    public const string TaxProvisionPayable = "370"; // Dönem kârı vergi ve diğer yasal yükümlülük karşılıkları
    public const string Capital = "500";           // Sermaye
    public const string RetainedEarnings = "570";  // Geçmiş yıllar kârları
    public const string AccumulatedLosses = "580"; // Geçmiş yıllar zararları (-)
    public const string NetProfitForPeriod = "590";  // Dönem net kârı
    public const string NetLossForPeriod = "591";    // Dönem net zararı (-)
    public const string ProfitAndLoss = "690";       // Dönem kârı veya zararı
    public const string TaxProvision = "691";        // Dönem kârı vergi ve yasal yükümlülük karşılıkları (-)
    public const string NetProfitOrLoss = "692";     // Dönem net kârı veya zararı
    public const string DomesticSales = "600";     // Yurt içi satışlar
    public const string SalesDiscounts = "611";    // Satış iskontoları
    public const string ForeignExchangeGains = "646";  // Kambiyo kârları
    public const string ForeignExchangeLosses = "656"; // Kambiyo zararları
    public const string ServiceCost = "740";       // Hizmet üretim maliyeti
    public const string MarketingExpenses = "760"; // Pazarlama, satış ve dağıtım giderleri
    public const string AdminExpenses = "770";     // Genel yönetim giderleri
    public const string FinancingExpenses = "780"; // Finansman giderleri
    public const string ReversedProvisions = "644"; // Konusu kalmayan karşılıklar
    public const string ProvisionExpenses = "654";  // Karşılık giderleri
    public const string ExtraordinaryIncome = "679"; // Diğer olağandışı gelir ve kârlar
    public const string ExtraordinaryExpense = "689"; // Diğer olağandışı gider ve zararlar

    /// <summary>Şirket açılışında oluşturulan varsayılan hesaplar.</summary>
    public static IReadOnlyList<(string Code, string Name, AccountType Type)> Defaults { get; } =
    [
        (Cash, "Kasa", AccountType.Asset),
        (ChequesReceived, "Alınan Çekler", AccountType.Asset),
        (ChequesIssued, "Verilen Çekler ve Ödeme Emirleri", AccountType.Liability),
        (Bank, "Bankalar", AccountType.Asset),
        (AccountsReceivable, "Alıcılar", AccountType.Asset),
        (OtherReceivables, "Diğer Çeşitli Alacaklar", AccountType.Asset),
        (DeductibleVat, "İndirilecek KDV", AccountType.Asset),
        (CarriedForwardVat, "Devreden KDV", AccountType.Asset),
        (DoubtfulReceivables, "Şüpheli Ticari Alacaklar", AccountType.Asset),
        // 129 aktifi düzenleyici (-) hesaptır; alacak bakiyeli çalışır.
        (DoubtfulProvision, "Şüpheli Ticari Alacaklar Karşılığı (-)", AccountType.Liability),
        (Merchandise, "Ticari Mallar ve Malzeme", AccountType.Asset),
        (EmployeeAdvances, "Personel Avansları", AccountType.Asset),
        (Buildings, "Binalar", AccountType.Asset),
        (PlantAndMachinery, "Tesis, Makine ve Cihazlar", AccountType.Asset),
        (Vehicles, "Taşıtlar", AccountType.Asset),
        (Fixtures, "Demirbaşlar", AccountType.Asset),
        // Birikmiş amortisman aktifi düzenleyici (-) hesaptır; alacak bakiyeli çalışır.
        (AccumulatedDepreciation, "Birikmiş Amortismanlar", AccountType.Liability),
        (IntangibleRights, "Haklar", AccountType.Asset),
        (LeaseholdImprovements, "Özel Maliyetler", AccountType.Asset),
        (AccumulatedAmortisation, "Birikmiş Amortismanlar (Maddi Olmayan)", AccountType.Liability),
        (AccountsPayable, "Satıcılar", AccountType.Liability),
        (EmployeePayables, "Personele Borçlar", AccountType.Liability),
        (OtherPayables, "Diğer Çeşitli Borçlar", AccountType.Liability),
        (TaxesPayable, "Ödenecek Vergi ve Fonlar", AccountType.Liability),
        (SocialSecurityPayable, "Ödenecek Sosyal Güvenlik Kesintileri", AccountType.Liability),
        (CalculatedVat, "Hesaplanan KDV", AccountType.Liability),
        (TaxProvisionPayable, "Dönem Kârı Vergi ve Diğer Yasal Yükümlülük Karşılıkları", AccountType.Liability),
        (Capital, "Sermaye", AccountType.Equity),
        (RetainedEarnings, "Geçmiş Yıllar Kârları", AccountType.Equity),
        // 580 ve 591 Tekdüzen'de (-) hesaptır: borçlandırılır, özkaynağı azaltır. Equity
        // alacak bakiyeli olduğu için borç kaydı bakiyeyi eksiye taşır — bilançoda tam da
        // olması gereken sunum bu.
        (AccumulatedLosses, "Geçmiş Yıllar Zararları (-)", AccountType.Equity),
        (NetProfitForPeriod, "Dönem Net Kârı", AccountType.Equity),
        (NetLossForPeriod, "Dönem Net Zararı (-)", AccountType.Equity),
        // 690/691/692 yıl sonunda açılıp kapanan geçici sonuç hesaplarıdır; kapanış
        // bitince bakiyeleri sıfırdır, bu yüzden bilanço bölümlerinde görünmezler.
        (ProfitAndLoss, "Dönem Kârı veya Zararı", AccountType.Equity),
        (TaxProvision, "Dönem Kârı Vergi ve Yasal Yükümlülük Karşılıkları (-)", AccountType.Equity),
        (NetProfitOrLoss, "Dönem Net Kârı veya Zararı", AccountType.Equity),
        (DomesticSales, "Yurt İçi Satışlar", AccountType.Revenue),
        (SalesDiscounts, "Satış İskontoları", AccountType.Revenue),
        (ForeignExchangeGains, "Kambiyo Kârları", AccountType.Revenue),
        (ForeignExchangeLosses, "Kambiyo Zararları", AccountType.Expense),
        (ServiceCost, "Hizmet Üretim Maliyeti", AccountType.Expense),
        (MarketingExpenses, "Pazarlama, Satış ve Dağıtım Giderleri", AccountType.Expense),
        (AdminExpenses, "Genel Yönetim Giderleri", AccountType.Expense),
        (FinancingExpenses, "Finansman Giderleri", AccountType.Expense),
        (ReversedProvisions, "Konusu Kalmayan Karşılıklar", AccountType.Revenue),
        (ProvisionExpenses, "Karşılık Giderleri", AccountType.Expense),
        (ExtraordinaryIncome, "Diğer Olağandışı Gelir ve Kârlar", AccountType.Revenue),
        (ExtraordinaryExpense, "Diğer Olağandışı Gider ve Zararlar", AccountType.Expense),
    ];
}

/// <summary>
/// Yevmiye kaydı — çift taraflı muhasebenin atomik birimi. Her kayıt <b>bir</b> hesabı borçlandırır,
/// <b>bir</b> hesabı alacaklandırır; tutar aynıdır, dolayısıyla borç ve alacak toplamları her zaman
/// eşittir (mizanın dengede olmasının nedeni). Kayıtlar değiştirilmez; düzeltme ters kayıtla yapılır.
/// </summary>
public sealed class LedgerJournal : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Şirket içinde artan yevmiye numarası (<c>YEV-00001</c>).</summary>
    public string Number { get; private set; } = null!;

    public Guid DebitAccountId { get; private set; }
    public Guid CreditAccountId { get; private set; }

    /// <summary>Tutar (kuruş) — hem borç hem alacak tarafına aynı yazılır.</summary>
    public long Amount { get; private set; }

    /// <summary>
    /// Tutarın yerel para karşılığı (kuruş). <b>Hesap bakiyeleri bu tutardan yürür:</b>
    /// 1.000 USD ile 1.000 TL aynı hesapta toplanırsa mizan anlamını yitirir.
    /// Yerel para kayıtlarında <see cref="Amount"/> ile aynıdır.
    /// </summary>
    public long BaseAmount { get; private set; }

    /// <summary>Çevrimde kullanılan kur; yerel parada 1.</summary>
    public decimal ExchangeRate { get; private set; } = 1m;

    public string Currency { get; private set; } = "TRY";
    public string? Description { get; private set; }
    public DateOnly EntryDate { get; private set; }
    public JournalEntryType Type { get; private set; }

    /// <summary>Kaynak belge referansı (fatura no, sipariş public id, geçit işlem no).</summary>
    public string? Reference { get; private set; }

    /// <summary>Kaydı üreten kaynağın kimliği — tekilleştirme ve ters kayıt eşleştirmesi için.</summary>
    public Guid? SourceId { get; private set; }

    /// <summary>Kaynak türü: <c>invoice</c>, <c>order</c>, <c>wallet</c>, <c>checkout</c>.</summary>
    public string? SourceType { get; private set; }

    public Guid? TransactionId { get; private set; }
    public bool IsSystemEntry { get; private set; }
    public string? Meta { get; private set; }

    private LedgerJournal() { }

    public static LedgerJournal Create(
        string number, Guid debitAccountId, Guid creditAccountId, long amount, DateOnly entryDate,
        JournalEntryType type = JournalEntryType.General, string? description = null,
        string currency = "TRY", string? reference = null, Guid? sourceId = null,
        string? sourceType = null, Guid? transactionId = null, bool isSystemEntry = false,
        decimal exchangeRate = 1m)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exchangeRate);

        if (debitAccountId == creditAccountId)
            throw new ArgumentException("Borç ve alacak hesabı aynı olamaz.", nameof(creditAccountId));

        return new LedgerJournal
        {
            PublicId = PublicIdGenerator.New("journal"),
            Number = number,
            DebitAccountId = debitAccountId,
            CreditAccountId = creditAccountId,
            Amount = amount,
            ExchangeRate = exchangeRate,
            BaseAmount = (long)Math.Round(amount * exchangeRate, MidpointRounding.AwayFromZero),
            EntryDate = entryDate,
            Type = type,
            Description = description?.Trim(),
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            Reference = reference?.Trim(),
            SourceId = sourceId,
            SourceType = sourceType?.Trim().ToLowerInvariant(),
            TransactionId = transactionId,
            IsSystemEntry = isSystemEntry,
        };
    }
}
