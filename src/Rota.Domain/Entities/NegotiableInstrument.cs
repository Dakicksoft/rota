using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Kıymetli evrakın türü.</summary>
public enum InstrumentKind
{
    /// <summary>Çek — banka, şube ve çek numarası taşır.</summary>
    Cheque = 0,

    /// <summary>Senet (bono) — bankaya bağlı değildir.</summary>
    PromissoryNote = 1,
}

/// <summary>Evrakın yönü — bizim varlığımız mı, borcumuz mu.</summary>
public enum InstrumentDirection
{
    /// <summary>Müşteriden alınan; 101 Alınan Çekler, varlıktır.</summary>
    Received = 0,

    /// <summary>Tedarikçiye verilen; 103 Verilen Çekler, borçtur.</summary>
    Issued = 1,
}

/// <summary>
/// Evrakın bulunduğu aşama. Alınan ve verilen evrak farklı yollardan ilerler; geçişler
/// <see cref="NegotiableInstrument.CanTransitionTo"/> ile denetlenir.
/// </summary>
public enum InstrumentStatus
{
    /// <summary>Portföyde — alındı, henüz bir işlem yapılmadı.</summary>
    InPortfolio = 0,

    /// <summary>Tahsile verildi — banka tahsil edecek.</summary>
    AtBankForCollection = 1,

    /// <summary>Tahsil edildi.</summary>
    Collected = 2,

    /// <summary>Ciro edildi — tedarikçiye devredildi.</summary>
    Endorsed = 3,

    /// <summary>Karşılıksız çıktı.</summary>
    Bounced = 4,

    /// <summary>Keşideciye iade edildi.</summary>
    ReturnedToDrawer = 5,

    /// <summary>Verildi — kendi çekimiz tedarikçide.</summary>
    Issued = 6,

    /// <summary>Ödendi — kendi çekimiz bankadan çıktı.</summary>
    Paid = 7,
}

/// <summary>
/// Çek ya da senet.
///
/// <para><b>Neden ayrı bir modül:</b> Türkiye'de nakliye ödemelerinin büyük kısmı çekle
/// döner. Fatura "ödendi" göründüğü hâlde elinizde vadesi üç ay sonra dolacak bir kâğıt
/// olabilir; çek portföyü tutulmadan tahsilatın gerçeği görünmez.</para>
///
/// <para>Vade alanı kritik: Türkiye'de ileri tarihli çek olağandır ve nakit akışı
/// projeksiyonu bu tarihlere dayanır.</para>
/// </summary>
public sealed class NegotiableInstrument : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public InstrumentKind Kind { get; private set; }
    public InstrumentDirection Direction { get; private set; }
    public InstrumentStatus Status { get; private set; }

    /// <summary>Çek/senet numarası — evrakın üzerindeki seri numarası.</summary>
    public string SerialNumber { get; private set; } = null!;

    public long Amount { get; private set; }
    public string Currency { get; private set; } = "TRY";

    /// <summary>Keşide tarihi — evrakın düzenlendiği gün.</summary>
    public DateOnly IssueDate { get; private set; }

    /// <summary>Vade — ödeneceği gün. Nakit akışı buna dayanır.</summary>
    public DateOnly DueDate { get; private set; }

    /// <summary>Keşideci (çeki yazan) — müşterinin kendisi olmayabilir, ciro edilmiş olabilir.</summary>
    public string DrawerName { get; private set; } = null!;

    public string? DrawerTaxNumber { get; private set; }

    /// <summary>Çekte banka ve şube; senette boş.</summary>
    public string? BankName { get; private set; }
    public string? BankBranch { get; private set; }

    /// <summary>Evrakı veren müşteri ya da evrakın verildiği tedarikçi.</summary>
    public Guid? PartyId { get; private set; }
    public string? PartyType { get; private set; }

    /// <summary>Ciro edildiyse hangi tedarikçiye.</summary>
    public Guid? EndorsedToVendorId { get; private set; }

    /// <summary>Tahsile verildiyse hangi bankaya.</summary>
    public string? CollectionBank { get; private set; }

    public DateTime? StatusChangedAt { get; private set; }
    public DateTime? CollectedAt { get; private set; }
    public DateTime? BouncedAt { get; private set; }
    public string? BounceReason { get; private set; }

    public string? Notes { get; private set; }

    private NegotiableInstrument() { }

    public static NegotiableInstrument Create(
        InstrumentKind kind, InstrumentDirection direction, string serialNumber, long amount,
        DateOnly issueDate, DateOnly dueDate, string drawerName,
        Guid? partyId = null, string? partyType = null,
        string? bankName = null, string? bankBranch = null, string? drawerTaxNumber = null,
        string? currency = null, string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serialNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(drawerName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);

        if (dueDate < issueDate)
            throw new ArgumentException("Vade keşide tarihinden önce olamaz.", nameof(dueDate));

        if (kind == InstrumentKind.Cheque && string.IsNullOrWhiteSpace(bankName))
            throw new ArgumentException("Çekte banka adı zorunludur.", nameof(bankName));

        return new NegotiableInstrument
        {
            PublicId = PublicIdGenerator.New(direction == InstrumentDirection.Received ? "chq" : "ochq"),
            Kind = kind,
            Direction = direction,
            // Alınan evrak portföye girer, verilen evrak doğrudan "verildi" olur.
            Status = direction == InstrumentDirection.Received
                ? InstrumentStatus.InPortfolio
                : InstrumentStatus.Issued,
            SerialNumber = serialNumber.Trim().ToUpperInvariant(),
            Amount = amount,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            IssueDate = issueDate,
            DueDate = dueDate,
            DrawerName = drawerName.Trim(),
            DrawerTaxNumber = drawerTaxNumber?.Trim(),
            BankName = bankName?.Trim(),
            BankBranch = bankBranch?.Trim(),
            PartyId = partyId,
            PartyType = partyType?.Trim().ToLowerInvariant(),
            Notes = notes?.Trim(),
        };
    }

    /// <summary>
    /// Bu geçişe izin veriliyor mu? Alınan ve verilen evrak farklı yollardan ilerler;
    /// yanlış geçiş muhasebe kaydını da bozar (ciro edilmiş çek ikinci kez tahsil edilemez).
    /// </summary>
    public bool CanTransitionTo(InstrumentStatus target) => Direction switch
    {
        InstrumentDirection.Received => (Status, target) switch
        {
            (InstrumentStatus.InPortfolio, InstrumentStatus.AtBankForCollection) => true,
            (InstrumentStatus.InPortfolio, InstrumentStatus.Endorsed) => true,
            (InstrumentStatus.InPortfolio, InstrumentStatus.ReturnedToDrawer) => true,
            (InstrumentStatus.InPortfolio, InstrumentStatus.Collected) => true,
            (InstrumentStatus.AtBankForCollection, InstrumentStatus.Collected) => true,
            (InstrumentStatus.AtBankForCollection, InstrumentStatus.Bounced) => true,
            // Karşılıksız çek sonradan tahsil edilebilir; takip bırakılmaz.
            (InstrumentStatus.Bounced, InstrumentStatus.Collected) => true,
            (InstrumentStatus.Bounced, InstrumentStatus.ReturnedToDrawer) => true,
            _ => false,
        },

        _ => (Status, target) switch
        {
            (InstrumentStatus.Issued, InstrumentStatus.Paid) => true,
            (InstrumentStatus.Issued, InstrumentStatus.Bounced) => true,
            (InstrumentStatus.Bounced, InstrumentStatus.Paid) => true,
            _ => false,
        },
    };

    /// <summary>Tahsile verir (yalnızca portföydeki alınan evrak).</summary>
    public bool SendToCollection(string bank, DateTime at)
    {
        if (!CanTransitionTo(InstrumentStatus.AtBankForCollection)) return false;

        CollectionBank = bank?.Trim();
        Apply(InstrumentStatus.AtBankForCollection, at);
        return true;
    }

    public bool MarkCollected(DateTime at)
    {
        if (!CanTransitionTo(InstrumentStatus.Collected)) return false;

        CollectedAt = at;
        // Tahsil edilen çekin karşılıksız geçmişi silinmez ama gerekçe artık geçersiz.
        BounceReason = null;
        Apply(InstrumentStatus.Collected, at);
        return true;
    }

    public bool MarkBounced(string reason, DateTime at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (!CanTransitionTo(InstrumentStatus.Bounced)) return false;

        BouncedAt = at;
        BounceReason = reason.Trim();
        Apply(InstrumentStatus.Bounced, at);
        return true;
    }

    /// <summary>Tedarikçiye ciro eder — çek elden çıkar, borcumuz kapanır.</summary>
    public bool Endorse(Guid vendorId, DateTime at)
    {
        if (!CanTransitionTo(InstrumentStatus.Endorsed)) return false;

        EndorsedToVendorId = vendorId;
        Apply(InstrumentStatus.Endorsed, at);
        return true;
    }

    public bool ReturnToDrawer(DateTime at)
    {
        if (!CanTransitionTo(InstrumentStatus.ReturnedToDrawer)) return false;

        Apply(InstrumentStatus.ReturnedToDrawer, at);
        return true;
    }

    /// <summary>Kendi çekimiz bankadan çıktı.</summary>
    public bool MarkPaid(DateTime at)
    {
        if (!CanTransitionTo(InstrumentStatus.Paid)) return false;

        Apply(InstrumentStatus.Paid, at);
        return true;
    }

    public void UpdateNotes(string? notes) => Notes = notes?.Trim();

    private void Apply(InstrumentStatus status, DateTime at)
    {
        Status = status;
        StatusChangedAt = at;
    }

    /// <summary>Portföyde duruyor mu — henüz sonuçlanmamış evrak.</summary>
    public bool IsOpen => Status is InstrumentStatus.InPortfolio
        or InstrumentStatus.AtBankForCollection or InstrumentStatus.Issued
        or InstrumentStatus.Bounced;

    /// <summary>Vadesi geçtiği hâlde sonuçlanmamış mı?</summary>
    public bool IsOverdue(DateOnly today) => IsOpen && DueDate < today;

    /// <summary>Vadeye kalan gün; geçmişse negatif.</summary>
    public int DaysToDue(DateOnly today) => DueDate.DayNumber - today.DayNumber;

    public static string Label(InstrumentStatus status) => status switch
    {
        InstrumentStatus.InPortfolio => "Portföyde",
        InstrumentStatus.AtBankForCollection => "Tahsilde",
        InstrumentStatus.Collected => "Tahsil edildi",
        InstrumentStatus.Endorsed => "Ciro edildi",
        InstrumentStatus.Bounced => "Karşılıksız",
        InstrumentStatus.ReturnedToDrawer => "İade edildi",
        InstrumentStatus.Issued => "Verildi",
        InstrumentStatus.Paid => "Ödendi",
        _ => status.ToString(),
    };

    public static string Label(InstrumentKind kind) =>
        kind == InstrumentKind.Cheque ? "Çek" : "Senet";

    public static string Label(InstrumentDirection direction) =>
        direction == InstrumentDirection.Received ? "Müşteri çeki" : "Kendi çekimiz";
}
