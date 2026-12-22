using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Mutabakat talebi üretimi, gönderimi ve jetonla yanıt alınması.
/// </summary>
public sealed class ReconciliationService(
    IApplicationDbContext db,
    IBaBsService baBs,
    IEmailService email,
    IDateTime dateTime,
    ILogger<ReconciliationService> logger) : IReconciliationService
{
    public async Task<IReadOnlyList<ReconciliationRequest>> GenerateAsync(
        ReconciliationKind kind, int year, int month, CancellationToken ct = default)
    {
        var now = dateTime.Now;

        // Aynı dönem ve cari için açık talep varsa yenisi açılmaz; karşı tarafa iki
        // farklı bağlantı gitmesi mutabakatı çözmek yerine karıştırır.
        var existing = await db.ReconciliationRequests
            .Where(r => r.Kind == kind && r.Year == year && r.Month == month)
            .Select(r => r.PartyId)
            .ToListAsync(ct);

        var taken = existing.ToHashSet();

        var candidates = kind == ReconciliationKind.BaBs
            ? await BaBsCandidatesAsync(year, month, ct)
            : await BalanceCandidatesAsync(year, month, ct);

        var created = new List<ReconciliationRequest>();
        var sequence = await db.ReconciliationRequests.CountAsync(
            r => r.Year == year, ct);

        foreach (var candidate in candidates)
        {
            if (!taken.Add(candidate.PartyId)) continue;

            created.Add(ReconciliationRequest.Create(
                $"MTB-{year}-{++sequence:D4}", kind, candidate.PartyId, candidate.PartyType,
                candidate.Name, year, month, candidate.Amount, now,
                candidate.TaxNumber, candidate.Email));
        }

        if (created.Count > 0)
        {
            db.ReconciliationRequests.AddRange(created);
            await db.SaveChangesAsync(ct);
        }

        return created;
    }

    public async Task<ReconciliationResult> SendAsync(Guid requestId, CancellationToken ct = default)
    {
        var request = await db.ReconciliationRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request is null) return ReconciliationResult.Fail("Mutabakat talebi bulunamadı.");

        if (!request.Send(dateTime.Now))
            return ReconciliationResult.Fail(
                $"'{ReconciliationRequest.Label(request.Status)}' durumundaki talep gönderilemez.");

        await db.SaveChangesAsync(ct);

        // E-posta gönderimi mutabakatın kaydını etkilemez: adres yoksa ya da SMTP
        // düşerse talep yine "gönderildi"dir ve bağlantı elle iletilebilir.
        if (!string.IsNullOrWhiteSpace(request.PartyEmail))
        {
            try
            {
                await email.SendAsync(request.PartyEmail,
                    $"Mutabakat talebi — {request.Year}/{request.Month:00}",
                    BuildBody(request), ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Mutabakat e-postası gönderilemedi: {Number}", request.Number);
            }
        }

        return ReconciliationResult.Ok;
    }

    public async Task<ReconciliationView?> ViewByTokenAsync(
        string token, CancellationToken ct = default)
    {
        var request = await FindByTokenAsync(token, ct);
        if (request is null) return null;

        var company = await db.Companies.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == request.CompanyId, ct);

        return new ReconciliationView(
            request.Number, company?.Name ?? "", request.PartyName,
            ReconciliationRequest.Label(request.Kind), request.Year, request.Month,
            request.OurAmount, ReconciliationRequest.Label(request.Status),
            request.Status == ReconciliationStatus.Sent && dateTime.Now <= request.ExpiresAt,
            request.TheirAmount, request.ResponseNote);
    }

    public async Task<ReconciliationResult> RespondAsync(
        string token, long theirAmount, string? note = null, CancellationToken ct = default)
    {
        var request = await FindByTokenAsync(token, ct);
        if (request is null) return ReconciliationResult.Fail("Bağlantı geçersiz.");

        if (!request.Respond(theirAmount, dateTime.Now, note))
            return ReconciliationResult.Fail(request.Status == ReconciliationStatus.Sent
                ? "Bağlantının süresi dolmuş."
                : "Bu talep yanıtlanmış ya da henüz gönderilmemiş.");

        await db.SaveChangesAsync(ct);
        return ReconciliationResult.Ok;
    }

    public async Task<int> ExpireOverdueAsync(CancellationToken ct = default)
    {
        var now = dateTime.Now;

        var overdue = await db.ReconciliationRequests
            .Where(r => r.Status == ReconciliationStatus.Sent && r.ExpiresAt < now)
            .ToListAsync(ct);

        foreach (var request in overdue) request.Expire(now);

        if (overdue.Count > 0) await db.SaveChangesAsync(ct);
        return overdue.Count;
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    private sealed record Candidate(
        Guid PartyId, string PartyType, string Name, string? TaxNumber, string? Email, long Amount);

    /// <summary>
    /// Cari mutabakat: dönem sonundaki açık bakiye. Müşteride alacağımız, tedarikçide
    /// borcumuz esas alınır; ikisi de pozitif tutarla bildirilir.
    /// </summary>
    private async Task<IReadOnlyList<Candidate>> BalanceCandidatesAsync(
        int year, int month, CancellationToken ct)
    {
        var periodEnd = new DateOnly(year, month, 1).AddMonths(1).AddDays(-1);

        var receivables = await db.LedgerInvoices.AsNoTracking()
            .Where(i => i.Balance > 0 && i.IssueDate <= periodEnd
                        && i.Status != InvoiceStatus.Draft
                        && i.Status != InvoiceStatus.Canceled)
            .GroupBy(i => i.CustomerId)
            .Select(g => new { CustomerId = g.Key, Balance = g.Sum(i => i.Balance) })
            .ToListAsync(ct);

        var customerIds = receivables.Where(r => r.CustomerId is not null)
            .Select(r => r.CustomerId!.Value).ToList();

        var customers = await db.Contacts.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        var candidates = receivables
            .Where(r => r.CustomerId is not null && customers.ContainsKey(r.CustomerId!.Value))
            .Select(r =>
            {
                var customer = customers[r.CustomerId!.Value];
                return new Candidate(customer.Id, "contact", customer.Name,
                    customer.TaxNumber, customer.Email, r.Balance);
            })
            .ToList();

        var payables = await db.CarrierSettlements.AsNoTracking()
            .Where(s => s.Status == SettlementStatus.Approved && s.IssueDate <= periodEnd)
            .GroupBy(s => s.VendorId)
            .Select(g => new { VendorId = g.Key, Open = g.Sum(s => s.Total - s.AmountPaid) })
            .ToListAsync(ct);

        var vendorIds = payables.Where(p => p.Open > 0).Select(p => p.VendorId).ToList();

        var vendors = await db.Vendors.AsNoTracking()
            .Where(v => vendorIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, ct);

        candidates.AddRange(payables
            .Where(p => p.Open > 0 && vendors.ContainsKey(p.VendorId))
            .Select(p =>
            {
                var vendor = vendors[p.VendorId];
                return new Candidate(vendor.Id, "vendor", vendor.Name,
                    vendor.TaxNumber, vendor.Email, p.Open);
            }));

        return candidates;
    }

    /// <summary>
    /// Ba/Bs mutabakatı: bildirime giren tutarlar üzerinden. Karşı tarafla bildirim
    /// öncesi tutar tutturmak, sonradan düzeltme beyanı vermekten ucuzdur.
    /// </summary>
    private async Task<IReadOnlyList<Candidate>> BaBsCandidatesAsync(
        int year, int month, CancellationToken ct)
    {
        var report = await baBs.BuildAsync(year, month, ct: ct);
        var candidates = new List<Candidate>();

        var taxNumbers = report.Sales.Lines.Select(l => l.TaxNumber)
            .Concat(report.Purchases.Lines.Select(l => l.TaxNumber))
            .Distinct()
            .ToList();

        var contacts = await db.Contacts.AsNoTracking()
            .Where(c => c.TaxNumber != null && taxNumbers.Contains(c.TaxNumber))
            .ToListAsync(ct);

        var vendors = await db.Vendors.AsNoTracking()
            .Where(v => v.TaxNumber != null && taxNumbers.Contains(v.TaxNumber))
            .ToListAsync(ct);

        foreach (var line in report.Sales.Lines)
        {
            var contact = contacts.FirstOrDefault(c => c.TaxNumber == line.TaxNumber);
            if (contact is null) continue;

            candidates.Add(new Candidate(contact.Id, "contact", contact.Name,
                contact.TaxNumber, contact.Email, line.TotalAmount));
        }

        foreach (var line in report.Purchases.Lines)
        {
            var vendor = vendors.FirstOrDefault(v => v.TaxNumber == line.TaxNumber);
            if (vendor is null) continue;

            candidates.Add(new Candidate(vendor.Id, "vendor", vendor.Name,
                vendor.TaxNumber, vendor.Email, line.TotalAmount));
        }

        return candidates;
    }

    private Task<ReconciliationRequest?> FindByTokenAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token)) return Task.FromResult<ReconciliationRequest?>(null);

        var normalized = token.Trim().ToLowerInvariant();

        // Jeton kiracıdan bağımsız aranır: karşı taraf oturum açmadan gelir, hangi
        // şirkete ait olduğunu jetonun kendisi belirler.
        return db.ReconciliationRequests.IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.Token == normalized, ct);
    }

    private static string BuildBody(ReconciliationRequest request) =>
        $"""
         <p>Sayın {request.PartyName},</p>
         <p>{request.Year}/{request.Month:00} dönemi için
         {ReconciliationRequest.Label(request.Kind).ToLowerInvariant()} mutabakatı talebimizdir.</p>
         <p>Kayıtlarımızda görünen tutar: <b>{request.OurAmount / 100m:N2} ₺</b></p>
         <p>Tutarı onaylamak ya da kendi kaydınızı bildirmek için mutabakat bağlantısını
         kullanabilirsiniz. Talep numarası: {request.Number}</p>
         """;
}
