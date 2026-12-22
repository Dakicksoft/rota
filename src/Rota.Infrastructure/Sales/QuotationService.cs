using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Sales;

/// <summary>
/// Kurumsal fiyat teklifi.
///
/// <para>Durum makinesi ve revizyon zinciri burada tanımlı: pazarlıkta üzerine yazmak
/// yerine yeni sürüm çıkarılıyor, eski sürüm <c>Superseded</c> olarak kalıyor. Hangi
/// fiyattan başlanıp nereye inildiği ancak böyle okunur.</para>
/// </summary>
public sealed class QuotationService(
    IApplicationDbContext db,
    INumberSequenceService numbers,
    ICurrentUserAccessor currentUser,
    IDateTime dateTime) : IQuotationService
{
    /// <summary>Geçerlilik süresi verilmezse varsayılan; süresiz teklif verilmez.</summary>
    private const int DefaultValidityDays = 30;

    public async Task<Quotation> CreateAsync(
        Guid customerId, string title, IReadOnlyList<QuotationLineInput> lines,
        DateOnly? validUntil = null, Guid? freightTariffId = null,
        string? terms = null, string? notes = null, CancellationToken ct = default)
    {
        var customerName = await db.Contacts.AsNoTracking()
            .Where(c => c.Id == customerId)
            .Select(c => c.Name)
            .FirstOrDefaultAsync(ct) ?? throw new InvalidOperationException("Müşteri bulunamadı.");

        var today = DateOnly.FromDateTime(dateTime.Now);

        var quotation = Quotation.Create(
            await NextNumberAsync(today.Year, ct), customerId, customerName, title,
            today, validUntil ?? today.AddDays(DefaultValidityDays),
            freightTariffId: freightTariffId, terms: terms, notes: notes);

        quotation.CompanyId = currentUser.CompanyId ?? Guid.Empty;

        db.Quotations.Add(quotation);
        AddLines(quotation, lines);

        await db.SaveChangesAsync(ct);
        return quotation;
    }

    public async Task<QuotationResult> SendAsync(Guid quotationId, CancellationToken ct = default)
    {
        var quotation = await FindAsync(quotationId, ct);
        if (quotation is null) return QuotationResult.Fail("Teklif bulunamadı.");

        if (!quotation.Send(dateTime.Now))
            return QuotationResult.Fail(quotation.Total <= 0
                ? "Tutarsız teklif gönderilemez."
                : $"'{Quotation.Label(quotation.Status)}' durumundaki teklif gönderilemez.");

        await db.SaveChangesAsync(ct);
        return QuotationResult.Ok(quotation.Id);
    }

    public async Task<QuotationResult> AcceptAsync(Guid quotationId, CancellationToken ct = default)
    {
        var quotation = await FindAsync(quotationId, ct);
        if (quotation is null) return QuotationResult.Fail("Teklif bulunamadı.");

        var today = DateOnly.FromDateTime(dateTime.Now);

        if (!quotation.Accept(dateTime.Now, today))
            return QuotationResult.Fail(quotation.ValidUntil < today
                ? $"Teklifin geçerliliği {quotation.ValidUntil:dd.MM.yyyy} tarihinde doldu; "
                  + "revize edip yeniden gönderin."
                : $"'{Quotation.Label(quotation.Status)}' durumundaki teklif kabul edilemez.");

        await db.SaveChangesAsync(ct);
        return QuotationResult.Ok(quotation.Id);
    }

    public async Task<QuotationResult> RejectAsync(
        Guid quotationId, QuotationLossReason reason, string? note = null,
        CancellationToken ct = default)
    {
        var quotation = await FindAsync(quotationId, ct);
        if (quotation is null) return QuotationResult.Fail("Teklif bulunamadı.");

        if (reason == QuotationLossReason.None)
            return QuotationResult.Fail(
                "Kayıp nedeni zorunlu; nedensiz ret kazanma oranı analizini anlamsız kılar.");

        if (!quotation.Reject(reason, note, dateTime.Now))
            return QuotationResult.Fail(
                $"'{Quotation.Label(quotation.Status)}' durumundaki teklif reddedilemez.");

        await db.SaveChangesAsync(ct);
        return QuotationResult.Ok(quotation.Id);
    }

    public async Task<QuotationResult> WithdrawAsync(
        Guid quotationId, string? reason = null, CancellationToken ct = default)
    {
        var quotation = await FindAsync(quotationId, ct);
        if (quotation is null) return QuotationResult.Fail("Teklif bulunamadı.");

        if (!quotation.Withdraw(reason, dateTime.Now))
            return QuotationResult.Fail(
                $"'{Quotation.Label(quotation.Status)}' durumundaki teklif geri çekilemez.");

        await db.SaveChangesAsync(ct);
        return QuotationResult.Ok(quotation.Id);
    }

    public async Task<QuotationResult> ReviseAsync(
        Guid quotationId, IReadOnlyList<QuotationLineInput> lines,
        DateOnly? validUntil = null, CancellationToken ct = default)
    {
        var previous = await FindAsync(quotationId, ct);
        if (previous is null) return QuotationResult.Fail("Teklif bulunamadı.");

        if (!previous.MarkSuperseded())
            return QuotationResult.Fail(
                $"'{Quotation.Label(previous.Status)}' durumundaki teklif revize edilemez.");

        var today = DateOnly.FromDateTime(dateTime.Now);

        var revision = previous.CreateRevision(
            today, validUntil ?? today.AddDays(DefaultValidityDays));

        db.Quotations.Add(revision);
        AddLines(revision, lines);

        await db.SaveChangesAsync(ct);
        return QuotationResult.Ok(revision.Id);
    }

    public async Task<int> ExpireOverdueAsync(CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(dateTime.Now);

        var due = await db.Quotations
            .Where(q => q.Status == QuotationStatus.Sent && q.ValidUntil < today)
            .ToListAsync(ct);

        var expired = due.Count(q => q.ExpireIfDue(today));

        if (expired > 0) await db.SaveChangesAsync(ct);
        return expired;
    }

    public async Task<(Quotation? Quotation, IReadOnlyList<QuotationLine> Lines)> GetAsync(
        Guid quotationId, CancellationToken ct = default)
    {
        var quotation = await db.Quotations.AsNoTracking()
            .FirstOrDefaultAsync(q => q.Id == quotationId, ct);

        if (quotation is null) return (null, []);

        var lines = await db.QuotationLines.AsNoTracking()
            .Where(l => l.QuotationId == quotationId)
            .OrderBy(l => l.Sequence)
            .ToListAsync(ct);

        return (quotation, lines);
    }

    public async Task<IReadOnlyList<Quotation>> ListAsync(
        QuotationStatus? status = null, Guid? customerId = null, CancellationToken ct = default)
    {
        var query = db.Quotations.AsNoTracking();

        if (status is { } value) query = query.Where(q => q.Status == value);
        if (customerId is { } id) query = query.Where(q => q.CustomerId == id);

        return await query
            .OrderByDescending(q => q.IssueDate).ThenByDescending(q => q.Revision)
            .ToListAsync(ct);
    }

    public async Task<QuotationStats> StatsAsync(
        DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default)
    {
        var query = db.Quotations.AsNoTracking();

        if (from is { } start) query = query.Where(q => q.IssueDate >= start);
        if (to is { } end) query = query.Where(q => q.IssueDate <= end);

        var rows = await query
            .Select(q => new { q.Status, q.Total, q.LossReason })
            .ToListAsync(ct);

        var accepted = rows.Count(r => r.Status == QuotationStatus.Accepted);
        var rejected = rows.Count(r => r.Status == QuotationStatus.Rejected);
        var expired = rows.Count(r => r.Status == QuotationStatus.Expired);
        var open = rows.Count(r => r.Status == QuotationStatus.Sent);

        // Kazanma oranı cevaplanan teklifler üzerinden: taslak ve revize edilenler paydada
        // yer alırsa oran hep düşük çıkar ve satış performansı yanlış okunur.
        var answered = accepted + rejected + expired;

        var lossReasons = rows
            .Where(r => r.LossReason != QuotationLossReason.None)
            .GroupBy(r => r.LossReason)
            .Select(g => new QuotationLossTally(Quotation.Label(g.Key), g.Count()))
            .OrderByDescending(x => x.Count)
            .ToList();

        return new QuotationStats(
            rows.Count, open, accepted, rejected, expired,
            rows.Where(r => r.Status == QuotationStatus.Accepted).Sum(r => r.Total),
            rows.Where(r => r.Status == QuotationStatus.Sent).Sum(r => r.Total),
            answered == 0 ? 0m : Math.Round((decimal)accepted / answered, 4),
            lossReasons);
    }

    private void AddLines(Quotation quotation, IReadOnlyList<QuotationLineInput> inputs)
    {
        var lines = inputs.Select((input, index) => QuotationLine.Create(
            quotation.Id, input.Description, input.Quantity, input.UnitPrice,
            input.TaxRate, input.OriginCity, input.DestinationCity, input.Unit, index)).ToList();

        foreach (var line in lines) line.CompanyId = quotation.CompanyId;

        db.QuotationLines.AddRange(lines);
        quotation.Recalculate(lines);
    }

    private Task<Quotation?> FindAsync(Guid id, CancellationToken ct) =>
        db.Quotations.FirstOrDefaultAsync(q => q.Id == id, ct);

    private async Task<string> NextNumberAsync(int year, CancellationToken ct) =>
        DocumentNumbers.Quotation(
            year, await numbers.NextAsync(NumberSequenceKinds.Quotation, year, ct));
}
