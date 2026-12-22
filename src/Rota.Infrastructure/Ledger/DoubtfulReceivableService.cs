using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Şüpheli alacak (VUK 323).
///
/// <para>Dört geçişin her biri kendi yevmiye desenini doğurur; sıra yanlış olursa
/// karşılık ya iki kez giderleşir ya da hiç çözülmez. Bu yüzden akış ekranda değil
/// burada tanımlı.</para>
/// </summary>
public sealed class DoubtfulReceivableService(
    IApplicationDbContext db, ILedgerService ledger, IDateTime dateTime)
    : IDoubtfulReceivableService
{
    private const string SourceType = "doubtful-receivable";

    public async Task<IReadOnlyList<LedgerInvoice>> ListAsync(CancellationToken ct = default) =>
        await db.LedgerInvoices.AsNoTracking()
            .Where(i => i.DoubtfulAt != null)
            .OrderByDescending(i => i.DoubtfulAt)
            .ToListAsync(ct);

    public async Task<DoubtfulResult> MarkAsync(
        Guid invoiceId, string reason, long? provisionAmount = null, CancellationToken ct = default)
    {
        var invoice = await db.LedgerInvoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
        if (invoice is null) return DoubtfulResult.Fail("Fatura bulunamadı.");

        if (!invoice.RevenueRecognized)
            return DoubtfulResult.Fail(
                "Gelir tahakkuku yapılmamış fatura şüpheli alacağa taşınamaz; "
                + "120'de duran bir alacak yok.");

        var balance = invoice.Balance;

        if (!invoice.MarkDoubtful(reason, provisionAmount ?? balance, dateTime.Now))
            return DoubtfulResult.Fail(
                "Fatura şüpheli alacağa taşınamaz: bakiyesi yok, iptal edilmiş ya da zaten şüpheli.");

        var date = DateOnly.FromDateTime(dateTime.Now);

        // 1) Alacak 120'den 128'e taşınır — bilançoda normal alacaklarla karışmasın.
        await PostAsync(ChartOfAccounts.DoubtfulReceivables, ChartOfAccounts.AccountsReceivable,
            balance, $"Fatura {invoice.Number} şüpheli alacağa alındı", date, invoice, ct);

        // 2) Karşılık gider yazılır. Karşılık ayrılmazsa dönem kârı, tahsil edilmeyeceği
        //    bilinen bir alacakla şişik kalır.
        if (invoice.ProvisionAmount > 0)
            await PostAsync(ChartOfAccounts.ProvisionExpenses, ChartOfAccounts.DoubtfulProvision,
                invoice.ProvisionAmount, $"Fatura {invoice.Number} şüpheli alacak karşılığı",
                date, invoice, ct);

        await db.SaveChangesAsync(ct);
        return DoubtfulResult.Ok;
    }

    public async Task<DoubtfulResult> RecoverAsync(
        Guid invoiceId, long amount, string cashAccountCode = ChartOfAccounts.Bank,
        CancellationToken ct = default)
    {
        var invoice = await db.LedgerInvoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
        if (invoice is null) return DoubtfulResult.Fail("Fatura bulunamadı.");

        if (!invoice.IsDoubtful) return DoubtfulResult.Fail("Fatura şüpheli alacak değil.");

        var provisionBefore = invoice.ProvisionAmount;

        if (!invoice.RecoverDoubtful(amount, dateTime.Now))
            return DoubtfulResult.Fail("Tahsilat tutarı geçersiz ya da bakiyeyi aşıyor.");

        var date = DateOnly.FromDateTime(dateTime.Now);
        var released = provisionBefore - invoice.ProvisionAmount;

        // 1) Tahsilat: kasa/banka borç, şüpheli alacak alacak.
        await PostAsync(cashAccountCode, ChartOfAccounts.DoubtfulReceivables,
            amount, $"Fatura {invoice.Number} şüpheli alacak tahsilatı", date, invoice, ct);

        // 2) Karşılık çözülür: gider iptali değil, gelir olarak yazılır (644). Gideri
        //    geriye dönük silmek geçmiş dönemin kârını değiştirirdi.
        if (released > 0)
            await PostAsync(ChartOfAccounts.DoubtfulProvision, ChartOfAccounts.ReversedProvisions,
                released, $"Fatura {invoice.Number} karşılığının konusu kalmadı", date, invoice, ct);

        await db.SaveChangesAsync(ct);
        return DoubtfulResult.Ok;
    }

    public async Task<DoubtfulResult> WriteOffAsync(Guid invoiceId, CancellationToken ct = default)
    {
        var invoice = await db.LedgerInvoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
        if (invoice is null) return DoubtfulResult.Fail("Fatura bulunamadı.");

        if (!invoice.IsDoubtful) return DoubtfulResult.Fail("Fatura şüpheli alacak değil.");

        var balance = invoice.Balance;
        var provision = invoice.ProvisionAmount;

        if (provision < balance)
            return DoubtfulResult.Fail(
                "Karşılık alacağın tamamını kapatmıyor; kayıttan düşmeden önce karşılığı "
                + "tamamlayın, aksi hâlde kapatılmamış fark 128'de asılı kalır.");

        if (!invoice.WriteOff(dateTime.Now)) return DoubtfulResult.Fail("Kayıttan düşülemedi.");

        // Karşılık zaten gider yazılmıştı; kayıttan düşme yeni gider doğurmaz.
        await PostAsync(ChartOfAccounts.DoubtfulProvision, ChartOfAccounts.DoubtfulReceivables,
            balance, $"Fatura {invoice.Number} kayıttan düşüldü",
            DateOnly.FromDateTime(dateTime.Now), invoice, ct);

        await db.SaveChangesAsync(ct);
        return DoubtfulResult.Ok;
    }

    private Task PostAsync(
        string debit, string credit, long amount, string description,
        DateOnly date, LedgerInvoice invoice, CancellationToken ct) =>
        ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            debit, credit, amount, description, JournalEntryType.DoubtfulReceivable,
            date, "TRY", invoice.Number, invoice.Id, SourceType), ct);
}
