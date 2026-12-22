using System.Security.Cryptography;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Mutabakatın konusu.</summary>
public enum ReconciliationKind
{
    /// <summary>Cari hesap mutabakatı — borç/alacak bakiyesi.</summary>
    CurrentAccount = 0,

    /// <summary>Ba/Bs mutabakatı — dönem içi alım/satım toplamı.</summary>
    BaBs = 1,
}

/// <summary>Mutabakatın durumu.</summary>
public enum ReconciliationStatus
{
    /// <summary>Hazırlandı, henüz gönderilmedi.</summary>
    Draft = 0,

    /// <summary>Karşı tarafa gönderildi, yanıt bekleniyor.</summary>
    Sent = 1,

    /// <summary>Karşı taraf tutarları doğruladı.</summary>
    Agreed = 2,

    /// <summary>Karşı taraf itiraz etti; kendi tutarını bildirdi.</summary>
    Disputed = 3,

    /// <summary>Süresi doldu, yanıt gelmedi.</summary>
    Expired = 4,
}

/// <summary>
/// Cari ve Ba/Bs mutabakat talebi.
///
/// <para><b>Neden kayıt tutuluyor:</b> mutabakat e-postayla gidip Excel'de takip edilirse
/// kimin onayladığı, kimin itiraz ettiği ve hangi tutarı bildirdiği kaybolur. Dönem
/// kapanışında "bu cari mutabık mıydı" sorusunun cevabı olmaz.</para>
///
/// <para>Karşı taraf jetonla yanıtlar: sisteme kullanıcı açmadan onaylayabilmeli, ama
/// bağlantıyı bilen herkes başkasının bakiyesini görememeli. Jeton kriptografik olarak
/// üretilir ve tek bir talebe bağlıdır.</para>
/// </summary>
public sealed class ReconciliationRequest : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Talep numarası (<c>MTB-2026-0001</c>).</summary>
    public string Number { get; private set; } = null!;

    public ReconciliationKind Kind { get; private set; }

    /// <summary>Karşı taraf — <see cref="Contact"/> ya da <see cref="Vendor"/>.</summary>
    public Guid PartyId { get; private set; }

    /// <summary><c>contact</c> | <c>vendor</c>.</summary>
    public string PartyType { get; private set; } = null!;

    public string PartyName { get; private set; } = null!;
    public string? PartyTaxNumber { get; private set; }
    public string? PartyEmail { get; private set; }

    public int Year { get; private set; }
    public int Month { get; private set; }

    /// <summary>
    /// Bizim kayıtlarımızdaki tutar (kuruş). Cari mutabakatta bakiye, Ba/Bs
    /// mutabakatında dönem toplamıdır.
    /// </summary>
    public long OurAmount { get; private set; }

    /// <summary>Karşı tarafın bildirdiği tutar (kuruş) — yanıt gelene kadar null.</summary>
    public long? TheirAmount { get; private set; }

    /// <summary>İki tutar arasındaki fark (kuruş); yanıt yoksa null.</summary>
    public long? Difference => TheirAmount is { } theirs ? OurAmount - theirs : null;

    public ReconciliationStatus Status { get; private set; } = ReconciliationStatus.Draft;

    /// <summary>Karşı tarafın yanıt bağlantısında kullandığı jeton.</summary>
    public string Token { get; private set; } = null!;

    public DateTime? SentAt { get; private set; }
    public DateTime? RespondedAt { get; private set; }

    /// <summary>Jetonun geçerlilik sonu — süresi dolmuş bağlantı yanıt kabul etmez.</summary>
    public DateTime ExpiresAt { get; private set; }

    public string? ResponseNote { get; private set; }
    public string? Notes { get; private set; }

    private ReconciliationRequest() { }

    public static ReconciliationRequest Create(
        string number, ReconciliationKind kind, Guid partyId, string partyType,
        string partyName, int year, int month, long ourAmount, DateTime now,
        string? partyTaxNumber = null, string? partyEmail = null, int validDays = 30,
        string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(partyName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(validDays);

        if (month is < 1 or > 12)
            throw new ArgumentOutOfRangeException(nameof(month), "Ay 1–12 aralığında olmalı.");

        return new ReconciliationRequest
        {
            PublicId = PublicIdGenerator.New("recon"),
            Number = number.Trim(),
            Kind = kind,
            PartyId = partyId,
            PartyType = partyType.Trim().ToLowerInvariant(),
            PartyName = partyName.Trim(),
            PartyTaxNumber = partyTaxNumber?.Trim(),
            PartyEmail = partyEmail?.Trim(),
            Year = year,
            Month = month,
            OurAmount = ourAmount,
            Token = NewToken(),
            ExpiresAt = now.AddDays(validDays),
            Notes = notes?.Trim(),
        };
    }

    public bool Send(DateTime at)
    {
        if (Status is not (ReconciliationStatus.Draft or ReconciliationStatus.Expired)) return false;

        Status = ReconciliationStatus.Sent;
        SentAt = at;
        return true;
    }

    /// <summary>
    /// Karşı tarafın yanıtı. Bildirilen tutar bizimkiyle aynıysa mutabık, farklıysa
    /// ihtilaflı sayılır — "onayladım ama tutarım farklı" diye bir durum yoktur.
    /// </summary>
    public bool Respond(long theirAmount, DateTime at, string? note = null)
    {
        if (Status != ReconciliationStatus.Sent) return false;
        if (at > ExpiresAt) return false;

        TheirAmount = theirAmount;
        RespondedAt = at;
        ResponseNote = note?.Trim();
        Status = theirAmount == OurAmount ? ReconciliationStatus.Agreed : ReconciliationStatus.Disputed;
        return true;
    }

    /// <summary>Süresi dolmuş talebi işaretler; yeniden gönderilebilir.</summary>
    public bool Expire(DateTime now)
    {
        if (Status != ReconciliationStatus.Sent || now <= ExpiresAt) return false;

        Status = ReconciliationStatus.Expired;
        return true;
    }

    /// <summary>Yeni jetonla süreyi uzatır — eski bağlantı geçersiz olur.</summary>
    public void Renew(DateTime now, int validDays = 30)
    {
        Token = NewToken();
        ExpiresAt = now.AddDays(validDays);
    }

    public bool IsOpen => Status is ReconciliationStatus.Draft or ReconciliationStatus.Sent;

    /// <summary>
    /// 32 baytlık rastgele jeton, URL'ye güvenli biçimde kodlanır. Tahmin edilebilir bir
    /// jeton başkasının cari bakiyesini açığa çıkarırdı.
    /// </summary>
    private static string NewToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    public static string Label(ReconciliationStatus status) => status switch
    {
        ReconciliationStatus.Draft => "Taslak",
        ReconciliationStatus.Sent => "Yanıt bekleniyor",
        ReconciliationStatus.Agreed => "Mutabık",
        ReconciliationStatus.Disputed => "İhtilaflı",
        ReconciliationStatus.Expired => "Süresi doldu",
        _ => status.ToString(),
    };

    public static string Label(ReconciliationKind kind) => kind switch
    {
        ReconciliationKind.CurrentAccount => "Cari hesap",
        ReconciliationKind.BaBs => "Malım&Hizmet Alım/Satış",
        _ => kind.ToString(),
    };
}
