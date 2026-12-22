using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Çek/senet portföyünün muhasebe tarafı. Her durum değişikliği tek bir yevmiye kaydı
/// doğurur; kayıt ile durum aynı işlemde kalıcılaşır.
/// </summary>
public sealed class InstrumentService(
    IApplicationDbContext db, ILedgerService ledger, IDateTime dateTime) : IInstrumentService
{
    private const string SourceType = "instrument";

    public async Task<InstrumentResult> ReceiveAsync(Guid instrumentId, CancellationToken ct = default)
    {
        var instrument = await FindAsync(instrumentId, ct);
        if (instrument is null) return InstrumentResult.Fail("Evrak bulunamadı.");

        if (instrument.Direction != InstrumentDirection.Received)
            return InstrumentResult.Fail("Bu işlem yalnızca alınan evrak için geçerli.");

        // Çeki almak müşterinin cari borcunu kapatır ama nakde dönmemiştir:
        // borç 120'den 101'e taşınır.
        await PostAsync(instrument, ChartOfAccounts.ChequesReceived, ChartOfAccounts.AccountsReceivable,
            $"{Describe(instrument)} alındı", ct);

        await db.SaveChangesAsync(ct);
        return InstrumentResult.Ok;
    }

    public async Task<InstrumentResult> IssueAsync(Guid instrumentId, CancellationToken ct = default)
    {
        var instrument = await FindAsync(instrumentId, ct);
        if (instrument is null) return InstrumentResult.Fail("Evrak bulunamadı.");

        if (instrument.Direction != InstrumentDirection.Issued)
            return InstrumentResult.Fail("Bu işlem yalnızca verilen evrak için geçerli.");

        await PostAsync(instrument, ChartOfAccounts.AccountsPayable, ChartOfAccounts.ChequesIssued,
            $"{Describe(instrument)} verildi", ct);

        await db.SaveChangesAsync(ct);
        return InstrumentResult.Ok;
    }

    public async Task<InstrumentResult> SendToCollectionAsync(
        Guid instrumentId, string bank, CancellationToken ct = default)
    {
        var instrument = await FindAsync(instrumentId, ct);
        if (instrument is null) return InstrumentResult.Fail("Evrak bulunamadı.");

        if (!instrument.SendToCollection(bank, dateTime.Now))
            return InstrumentResult.Fail($"'{NegotiableInstrument.Label(instrument.Status)}' durumundaki evrak tahsile verilemez.");

        // Tahsile vermek mülkiyeti değiştirmez; yevmiye kaydı doğmaz.
        await db.SaveChangesAsync(ct);
        return InstrumentResult.Ok;
    }

    public async Task<InstrumentResult> CollectAsync(
        Guid instrumentId, string cashAccountCode = ChartOfAccounts.Bank, CancellationToken ct = default)
    {
        var instrument = await FindAsync(instrumentId, ct);
        if (instrument is null) return InstrumentResult.Fail("Evrak bulunamadı.");

        if (instrument.Direction != InstrumentDirection.Received)
            return InstrumentResult.Fail("Verilen evrak tahsil edilmez, ödenir.");

        var wasBounced = instrument.Status == InstrumentStatus.Bounced;

        if (!instrument.MarkCollected(dateTime.Now))
            return InstrumentResult.Fail($"'{NegotiableInstrument.Label(instrument.Status)}' durumundaki evrak tahsil edilemez.");

        // Karşılıksız çek sonradan tahsil edilirse borç müşteriden alınır: karşılıksız
        // kaydı 101'i kapatıp 120'yi borçlandırmıştı, şimdi ters yönde kapanır.
        var creditAccount = wasBounced
            ? ChartOfAccounts.AccountsReceivable
            : ChartOfAccounts.ChequesReceived;

        await PostAsync(instrument, cashAccountCode, creditAccount,
            $"{Describe(instrument)} tahsil edildi", ct);

        await db.SaveChangesAsync(ct);
        return InstrumentResult.Ok;
    }

    public async Task<InstrumentResult> BounceAsync(
        Guid instrumentId, string reason, CancellationToken ct = default)
    {
        var instrument = await FindAsync(instrumentId, ct);
        if (instrument is null) return InstrumentResult.Fail("Evrak bulunamadı.");

        if (!instrument.MarkBounced(reason, dateTime.Now))
            return InstrumentResult.Fail($"'{NegotiableInstrument.Label(instrument.Status)}' durumundaki evrak karşılıksız işaretlenemez.");

        if (instrument.Direction == InstrumentDirection.Received)
            // Borç müşteriye geri yazılır; çek varlık olmaktan çıkar.
            await PostAsync(instrument, ChartOfAccounts.AccountsReceivable, ChartOfAccounts.ChequesReceived,
                $"{Describe(instrument)} karşılıksız", ct);
        else
            // Kendi çekimiz ödenmediyse borcumuz tedarikçiye geri döner.
            await PostAsync(instrument, ChartOfAccounts.ChequesIssued, ChartOfAccounts.AccountsPayable,
                $"{Describe(instrument)} karşılıksız", ct);

        await db.SaveChangesAsync(ct);
        return InstrumentResult.Ok;
    }

    public async Task<InstrumentResult> EndorseAsync(
        Guid instrumentId, Guid vendorId, CancellationToken ct = default)
    {
        var instrument = await FindAsync(instrumentId, ct);
        if (instrument is null) return InstrumentResult.Fail("Evrak bulunamadı.");

        if (!instrument.Endorse(vendorId, dateTime.Now))
            return InstrumentResult.Fail($"'{NegotiableInstrument.Label(instrument.Status)}' durumundaki evrak ciro edilemez.");

        // Ciro: çek elden çıkar, tedarikçiye olan borcumuz kapanır.
        await PostAsync(instrument, ChartOfAccounts.AccountsPayable, ChartOfAccounts.ChequesReceived,
            $"{Describe(instrument)} ciro edildi", ct);

        await db.SaveChangesAsync(ct);
        return InstrumentResult.Ok;
    }

    public async Task<InstrumentResult> ReturnToDrawerAsync(Guid instrumentId, CancellationToken ct = default)
    {
        var instrument = await FindAsync(instrumentId, ct);
        if (instrument is null) return InstrumentResult.Fail("Evrak bulunamadı.");

        var wasBounced = instrument.Status == InstrumentStatus.Bounced;

        if (!instrument.ReturnToDrawer(dateTime.Now))
            return InstrumentResult.Fail($"'{NegotiableInstrument.Label(instrument.Status)}' durumundaki evrak iade edilemez.");

        // Karşılıksız çek zaten 120'ye geri yazılmıştı; ikinci kez yazmak borcu iki katına
        // çıkarırdı.
        if (!wasBounced)
            await PostAsync(instrument, ChartOfAccounts.AccountsReceivable, ChartOfAccounts.ChequesReceived,
                $"{Describe(instrument)} iade edildi", ct);

        await db.SaveChangesAsync(ct);
        return InstrumentResult.Ok;
    }

    public async Task<InstrumentResult> PayAsync(
        Guid instrumentId, string cashAccountCode = ChartOfAccounts.Bank, CancellationToken ct = default)
    {
        var instrument = await FindAsync(instrumentId, ct);
        if (instrument is null) return InstrumentResult.Fail("Evrak bulunamadı.");

        if (instrument.Direction != InstrumentDirection.Issued)
            return InstrumentResult.Fail("Alınan evrak ödenmez, tahsil edilir.");

        if (!instrument.MarkPaid(dateTime.Now))
            return InstrumentResult.Fail($"'{NegotiableInstrument.Label(instrument.Status)}' durumundaki evrak ödenemez.");

        await PostAsync(instrument, ChartOfAccounts.ChequesIssued, cashAccountCode,
            $"{Describe(instrument)} ödendi", ct);

        await db.SaveChangesAsync(ct);
        return InstrumentResult.Ok;
    }

    private Task<NegotiableInstrument?> FindAsync(Guid id, CancellationToken ct) =>
        db.NegotiableInstruments.FirstOrDefaultAsync(i => i.Id == id, ct);

    private async Task PostAsync(
        NegotiableInstrument instrument, string debit, string credit, string description, CancellationToken ct) =>
        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            debit, credit, instrument.Amount, description, JournalEntryType.General,
            DateOnly.FromDateTime(dateTime.Now), instrument.Currency,
            instrument.SerialNumber, instrument.Id, SourceType), ct);

    private static string Describe(NegotiableInstrument instrument) =>
        $"{NegotiableInstrument.Label(instrument.Kind)} {instrument.SerialNumber}";
}
