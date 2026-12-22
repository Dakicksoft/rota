using Rota.Domain.Common;
using Rota.Domain.Ledger;

namespace Rota.Domain.Entities;

/// <summary>
/// Cari hesap dekontu — faturaya ya da tahsilata bağlı olmayan düzeltme.
///
/// <para><b>Neden gerekli:</b> müşteri bakiyesini tahsilattan başka hiçbir şey
/// düşüremiyordu. İade, ıskonto, kur farkı düzeltmesi, şüpheli alacak silme, yuvarlama —
/// hepsi cari hesapta iz bırakması gereken ama belgesi fatura olmayan hareketler. Yolu
/// olmayınca operasyon bunları ya hiç işlemiyor ya da sahte fatura kesiyordu.</para>
///
/// <para><b>Neden muhasebeye de yazılıyor:</b> yalnızca cariye yazılan bir düzeltme
/// yardımcı defteri büyük defterden ayırırdı — mizanda 120 toplamı cari bakiyeler
/// toplamıyla tutmazdı. Bu yüzden dekont karşı hesabı zorunlu ve yevmiye üretiyor.</para>
///
/// <para><b>İşaret muhasebe kuralı:</b> pozitif tutar borç (taraf bize borçlanır),
/// negatif alacak (borcu azalır). İade tipik olarak negatiftir.</para>
/// </summary>
public sealed class CurrentAccountAdjustment : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid PartyId { get; private set; }
    public PartyKind Kind { get; private set; }

    /// <summary>Kuruş, yerel para. Pozitif borç, negatif alacak.</summary>
    public long Amount { get; private set; }

    public DateOnly EntryDate { get; private set; }

    /// <summary>Ekstrede görünecek açıklama — neden düzeltildiği burada yazılı olmalı.</summary>
    public string Description { get; private set; } = null!;

    /// <summary>Karşı hesap kodu; yevmiyenin diğer bacağı.</summary>
    public string CounterAccountCode { get; private set; } = null!;

    /// <summary>Üretilen yevmiye kaydı — dekont silinirse ters kayıt için gerekir.</summary>
    public Guid? JournalId { get; private set; }

    private CurrentAccountAdjustment() { }

    public static CurrentAccountAdjustment Create(
        Guid partyId, PartyKind kind, long amount, DateOnly entryDate,
        string description, string counterAccountCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentException.ThrowIfNullOrWhiteSpace(counterAccountCode);

        if (amount == 0)
            throw new ArgumentException("Sıfır tutarlı dekont olmaz.", nameof(amount));

        return new CurrentAccountAdjustment
        {
            PublicId = PublicIdGenerator.New("adj"),
            PartyId = partyId,
            Kind = kind,
            Amount = amount,
            EntryDate = entryDate,
            Description = description.Trim(),
            CounterAccountCode = counterAccountCode.Trim(),
        };
    }

    public void AttachJournal(Guid journalId) => JournalId = journalId;

    /// <summary>Ekstreye giren hareket karşılığı.</summary>
    public StatementMovement ToMovement() => new(
        EntryDate, StatementMovementKind.Adjustment, PublicId, Description,
        Debit: Amount > 0 ? Amount : 0,
        Credit: Amount < 0 ? -Amount : 0,
        Id, "adjustment");
}
