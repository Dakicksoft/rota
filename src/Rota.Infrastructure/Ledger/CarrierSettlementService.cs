using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Taşıyıcı hakedişi. Dönemdeki seferleri ve taşıyıcıya ait ücret kalemlerini toplar,
/// onaylandığında gideri tahakkuk ettirir, ödeme işler.
///
/// <para><b>Mükerrer hakediş koruması:</b> bir sefer ya da ücret kalemi yalnızca bir kez
/// hakedişe girer — taslak üretilirken daha önce herhangi bir açık hakedişte kullanılmış
/// kaynaklar süzülür. Aksi hâlde ay sonu iki kez taslak üretilirse taşerona iki kez ödeme
/// tahakkuk ederdi.</para>
/// </summary>
public sealed class CarrierSettlementService(
    IApplicationDbContext db,
    ILedgerService ledger,
    INumberSequenceService numbers,
    IDateTime dateTime,
    ILogger<CarrierSettlementService> logger) : ICarrierSettlementService
{
    public async Task<SettlementResult> BuildDraftAsync(
        Guid vendorId, DateOnly periodStart, DateOnly periodEnd, CancellationToken ct = default)
    {
        if (periodEnd < periodStart)
            return SettlementResult.Fail("Dönem bitişi başlangıçtan önce olamaz.");

        var vendor = await db.Vendors.AsNoTracking()
            .Where(v => v.Id == vendorId)
            .Select(v => new { v.Id, v.CompanyId, v.Name })
            .FirstOrDefaultAsync(ct);

        if (vendor is null) return SettlementResult.Fail("Taşıyıcı bulunamadı.");

        // Aynı dönem için açık taslak varsa onu döndür — ay sonu iki kez tıklanırsa
        // ikinci bir belge üretmesin.
        var existing = await db.CarrierSettlements
            .Where(s => s.VendorId == vendorId && s.Status == SettlementStatus.Draft
                        && s.PeriodStart == periodStart && s.PeriodEnd == periodEnd)
            .Select(s => new { s.Id, s.Total })
            .FirstOrDefaultAsync(ct);

        if (existing is not null)
            return new SettlementResult(true, null, existing.Id, existing.Total);

        var settlement = CarrierSettlement.Create(
            await NextNumberAsync(periodEnd.Year, ct), vendorId, periodStart, periodEnd,
            DateOnly.FromDateTime(dateTime.Now),
            dueDate: periodEnd.AddDays(30),
            notes: $"{vendor.Name} — {periodStart:dd.MM.yyyy}–{periodEnd:dd.MM.yyyy} dönemi");

        settlement.CompanyId = vendor.CompanyId;
        db.CarrierSettlements.Add(settlement);

        var sequence = 0;
        long subtotal = 0;

        foreach (var line in await BuildLinehaulLinesAsync(settlement.Id, vendorId, periodStart, periodEnd, ct))
        {
            line.CompanyId = vendor.CompanyId;
            db.CarrierSettlementLines.Add(line);
            subtotal += line.Amount;
            sequence = line.Sequence;
        }

        foreach (var line in await BuildAccessorialLinesAsync(
                     settlement.Id, vendorId, periodStart, periodEnd, sequence, ct))
        {
            line.CompanyId = vendor.CompanyId;
            db.CarrierSettlementLines.Add(line);
            subtotal += line.Amount;
        }

        settlement.Recalculate(subtotal, 0);
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Hakediş taslağı üretildi {Number} — {Vendor}, {Total} kuruş",
            settlement.Number, vendor.Name, settlement.Total);

        return new SettlementResult(true, null, settlement.Id, settlement.Total);
    }

    public async Task<Guid?> AddLineAsync(
        Guid settlementId, SettlementLineType type, string description, long amount,
        decimal quantity = 1, string? notes = null, CancellationToken ct = default)
    {
        var settlement = await db.CarrierSettlements
            .FirstOrDefaultAsync(s => s.Id == settlementId, ct);

        if (settlement is null || !settlement.IsEditable) return null;

        var sequence = await db.CarrierSettlementLines
            .Where(l => l.SettlementId == settlementId)
            .Select(l => (int?)l.Sequence)
            .MaxAsync(ct) + 1 ?? 1;

        var line = CarrierSettlementLine.Create(
            settlementId, sequence, type, description, amount, quantity, notes: notes);

        line.CompanyId = settlement.CompanyId;
        db.CarrierSettlementLines.Add(line);

        await RecalculateAsync(settlement, extra: line, removed: null, ct);
        await db.SaveChangesAsync(ct);

        return line.Id;
    }

    public async Task<bool> RemoveLineAsync(Guid lineId, CancellationToken ct = default)
    {
        var line = await db.CarrierSettlementLines.FirstOrDefaultAsync(l => l.Id == lineId, ct);
        if (line is null) return false;

        var settlement = await db.CarrierSettlements
            .FirstOrDefaultAsync(s => s.Id == line.SettlementId, ct);

        if (settlement is null || !settlement.IsEditable) return false;

        db.CarrierSettlementLines.Remove(line);
        await RecalculateAsync(settlement, extra: null, removed: line, ct);
        await db.SaveChangesAsync(ct);

        return true;
    }

    public async Task<SettlementResult> ApproveAsync(Guid settlementId, CancellationToken ct = default)
    {
        var settlement = await db.CarrierSettlements.FirstOrDefaultAsync(s => s.Id == settlementId, ct);
        if (settlement is null) return SettlementResult.Fail("Hakediş bulunamadı.");

        try
        {
            settlement.Approve(dateTime.Now);
        }
        catch (InvalidOperationException ex)
        {
            return SettlementResult.Fail(ex.Message);
        }

        // Gider tahakkuku: hizmet maliyeti borçlanır, taşıyıcıya borç doğar.
        var journal = await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.ServiceCost, ChartOfAccounts.AccountsPayable, settlement.Total,
            $"Hakediş {settlement.Number} — taşıma gideri",
            JournalEntryType.CarrierSettlement, settlement.IssueDate, settlement.Currency,
            settlement.Number, settlement.Id, "carrier_settlement"), ct);

        settlement.AttachExpenseJournal(journal.Id);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Hakediş onaylandı {Number}, gider tahakkuk etti", settlement.Number);

        return new SettlementResult(true, null, settlement.Id, settlement.Total);
    }

    public async Task<SettlementResult> RecordPaymentAsync(
        Guid settlementId, long amount, bool fromBank = true, string? reference = null,
        CancellationToken ct = default)
    {
        var settlement = await db.CarrierSettlements.FirstOrDefaultAsync(s => s.Id == settlementId, ct);
        if (settlement is null) return SettlementResult.Fail("Hakediş bulunamadı.");

        try
        {
            settlement.RecordPayment(amount, dateTime.Now, reference);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return SettlementResult.Fail(ex.Message);
        }

        // Borç kapanır, kasa/banka azalır.
        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.AccountsPayable,
            fromBank ? ChartOfAccounts.Bank : ChartOfAccounts.Cash,
            amount,
            $"Hakediş {settlement.Number} — ödeme",
            JournalEntryType.CarrierSettlement, DateOnly.FromDateTime(dateTime.Now),
            settlement.Currency, settlement.Number, settlement.Id, "carrier_settlement"), ct);

        await db.SaveChangesAsync(ct);

        return new SettlementResult(true, null, settlement.Id, settlement.OutstandingAmount);
    }

    public async Task<SettlementResult> CancelAsync(Guid settlementId, CancellationToken ct = default)
    {
        var settlement = await db.CarrierSettlements.FirstOrDefaultAsync(s => s.Id == settlementId, ct);
        if (settlement is null) return SettlementResult.Fail("Hakediş bulunamadı.");

        var wasApproved = settlement.Status != SettlementStatus.Draft;

        try
        {
            settlement.Cancel();
        }
        catch (InvalidOperationException ex)
        {
            return SettlementResult.Fail(ex.Message);
        }

        // Tahakkuk etmiş gider ters kayıtla nötrlenir — kaydı silmek denetim izini bozar.
        if (wasApproved && settlement.ExpenseJournalId is not null && settlement.Total > 0)
            await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
                ChartOfAccounts.AccountsPayable, ChartOfAccounts.ServiceCost, settlement.Total,
                $"Hakediş {settlement.Number} — iptal (ters kayıt)",
                JournalEntryType.Reversal, DateOnly.FromDateTime(dateTime.Now),
                settlement.Currency, settlement.Number, settlement.Id, "carrier_settlement"), ct);

        await db.SaveChangesAsync(ct);
        return new SettlementResult(true, null, settlement.Id, 0);
    }

    // ── Taslak satırları ────────────────────────────────────────────────────────

    /// <summary>
    /// Dönemdeki seferlerin navlunu. Sefer, sürücüsü bu taşıyıcıya bağlıysa taşıyıcıya aittir.
    /// Daha önce hakedişe girmiş seferler atlanır.
    /// </summary>
    private async Task<List<CarrierSettlementLine>> BuildLinehaulLinesAsync(
        Guid settlementId, Guid vendorId, DateOnly periodStart, DateOnly periodEnd, CancellationToken ct)
    {
        var from = periodStart.ToDateTime(TimeOnly.MinValue);
        var to = periodEnd.ToDateTime(TimeOnly.MaxValue);

        var driverIds = await db.Drivers.AsNoTracking()
            .Where(d => d.VendorId == vendorId)
            .Select(d => d.Id)
            .ToListAsync(ct);

        if (driverIds.Count == 0) return [];

        // İptal edilmemiş hakedişlerde kullanılmış seferler bir daha girmez.
        var usedManifestIds = await db.CarrierSettlementLines.AsNoTracking()
            .Where(l => l.ManifestId != null)
            .Join(db.CarrierSettlements.Where(s => s.Status != SettlementStatus.Cancelled),
                l => l.SettlementId, s => s.Id, (l, s) => l.ManifestId!.Value)
            .ToListAsync(ct);

        var manifests = await db.Manifests.AsNoTracking()
            .Where(m => m.DriverId != null && driverIds.Contains(m.DriverId.Value)
                        && m.Status == "completed"
                        && m.CompletedAt != null && m.CompletedAt >= from && m.CompletedAt <= to
                        && m.LinehaulCost > 0
                        && !usedManifestIds.Contains(m.Id))
            .Select(m => new { m.Id, m.PublicId, m.LinehaulCost, m.CompletedAt, m.OrderCount })
            .ToListAsync(ct);

        return manifests.Select((m, i) => CarrierSettlementLine.Create(
            settlementId, i + 1, SettlementLineType.Linehaul,
            $"Sefer {m.PublicId} ({m.CompletedAt:dd.MM.yyyy}, {m.OrderCount} sipariş)",
            m.LinehaulCost, manifestId: m.Id)).ToList();
    }

    /// <summary>Taşıyıcıya ödenecek ek hizmet kalemleri (bekleme, ekstra durak…).</summary>
    private async Task<List<CarrierSettlementLine>> BuildAccessorialLinesAsync(
        Guid settlementId, Guid vendorId, DateOnly periodStart, DateOnly periodEnd,
        int startSequence, CancellationToken ct)
    {
        var from = periodStart.ToDateTime(TimeOnly.MinValue);
        var to = periodEnd.ToDateTime(TimeOnly.MaxValue);

        var driverIds = await db.Drivers.AsNoTracking()
            .Where(d => d.VendorId == vendorId)
            .Select(d => d.Id)
            .ToListAsync(ct);

        if (driverIds.Count == 0) return [];

        var orderIds = await db.Orders.AsNoTracking()
            .Where(o => o.DriverAssignedId != null && driverIds.Contains(o.DriverAssignedId.Value))
            .Select(o => o.Id)
            .ToListAsync(ct);

        if (orderIds.Count == 0) return [];

        var usedChargeIds = await db.CarrierSettlementLines.AsNoTracking()
            .Where(l => l.OrderChargeId != null)
            .Join(db.CarrierSettlements.Where(s => s.Status != SettlementStatus.Cancelled),
                l => l.SettlementId, s => s.Id, (l, s) => l.OrderChargeId!.Value)
            .ToListAsync(ct);

        var charges = await db.OrderCharges.AsNoTracking()
            .Where(c => orderIds.Contains(c.OrderId)
                        && c.Party == ChargeParty.Carrier
                        && c.Amount > 0
                        && c.Created >= from && c.Created <= to
                        && !usedChargeIds.Contains(c.Id))
            .Select(c => new { c.Id, c.OrderId, c.Description, c.Amount, c.Quantity })
            .ToListAsync(ct);

        return charges.Select((c, i) => CarrierSettlementLine.Create(
            settlementId, startSequence + i + 1, SettlementLineType.Accessorial,
            c.Description, c.Amount, c.Quantity, orderId: c.OrderId, orderChargeId: c.Id)).ToList();
    }

    /// <summary>
    /// Toplamları satırlardan yeniden hesaplar. Henüz kaydedilmemiş satır
    /// (<paramref name="extra"/>) ve silinmek üzere işaretlenen satır
    /// (<paramref name="removed"/>) sorguya yansımadığı için elle düzeltilir.
    /// </summary>
    private async Task RecalculateAsync(
        CarrierSettlement settlement, CarrierSettlementLine? extra, CarrierSettlementLine? removed,
        CancellationToken ct)
    {
        var lines = await db.CarrierSettlementLines.AsNoTracking()
            .Where(l => l.SettlementId == settlement.Id)
            .Select(l => new { l.Id, l.Type, l.Amount })
            .ToListAsync(ct);

        long subtotal = 0, deductions = 0;

        foreach (var line in lines)
        {
            if (removed is not null && line.Id == removed.Id) continue;

            if (line.Type is SettlementLineType.Deduction or SettlementLineType.AdvanceOffset)
                deductions += line.Amount;
            else
                subtotal += line.Amount;
        }

        if (extra is not null)
        {
            if (extra.IsDeduction) deductions += extra.Amount;
            else subtotal += extra.Amount;
        }

        settlement.Recalculate(subtotal, deductions);
    }

    private async Task<string> NextNumberAsync(int year, CancellationToken ct) =>
        CarrierSettlement.BuildNumber(year,
            (int)await numbers.NextAsync(NumberSequenceKinds.CarrierSettlement, year, ct));
}
