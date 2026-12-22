using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Credit;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Application.Features.Credit;

/// <summary>
/// Riske giren tek fatura — "bu tutar nereden geliyor" sorusunun cevabı.
///
/// <para>Yabancı para faturasında ekranda yalnızca çevrilmiş tutar görünseydi operatör
/// 421.437,50 TL'lik satırın 12.500 dolarlık bir fatura olduğunu anlayamaz, rakamı da
/// doğrulayamazdı.</para>
/// </summary>
/// <param name="BaseAmount">Yerel para karşılığı; limitle karşılaştırılan tutar budur.</param>
public sealed record CreditInvoiceDto(
    Guid Id, string Number, DateOnly? DueDate, int OverdueDays,
    long Balance, string Currency, decimal Rate, long BaseAmount)
{
    public bool IsForeignCurrency =>
        !string.IsNullOrWhiteSpace(Currency)
        && !Currency.Equals("TRY", StringComparison.OrdinalIgnoreCase);

    public bool IsOverdue => OverdueDays > 0;
}

public sealed record CustomerCreditDto(
    Guid CustomerId, string Name, long? CreditLimit, int? PaymentTermDays,
    BillingStatus BillingStatus, string? CreditHoldReason, DateTime? CreditReviewedAt,
    CreditDecision Decision, string Reason, long Exposure, long? Available,
    double UtilizationPercent, long OpenBalance, long OverdueBalance,
    int OverdueInvoiceCount, int OldestOverdueDays);

// ── Risk tablosu ─────────────────────────────────────────────────────────────
public sealed record GetCustomerCreditQuery(Guid CustomerId, long NewOrderAmount = 0)
    : IRequest<CustomerCreditDto?>;

internal sealed class GetCustomerCreditHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetCustomerCreditQuery, CustomerCreditDto?>
{
    public async ValueTask<CustomerCreditDto?> Handle(
        GetCustomerCreditQuery request, CancellationToken cancellationToken)
    {
        var contact = await db.Contacts.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken);

        if (contact is null) return null;

        var exposure = await CreditExposureCalculator.ForCustomerAsync(
            db, request.CustomerId, dateTime.Now, cancellationToken);

        var result = CreditPolicy.Evaluate(
            contact.CreditLimit, contact.BillingStatus, exposure, request.NewOrderAmount);

        return new CustomerCreditDto(
            contact.Id, contact.Name, contact.CreditLimit, contact.PaymentTermDays,
            contact.BillingStatus, contact.CreditHoldReason, contact.CreditReviewedAt,
            result.Decision, result.Reason, result.Exposure, result.Available,
            result.UtilizationPercent, exposure.OpenBalance, exposure.OverdueBalance,
            exposure.OverdueInvoiceCount, exposure.OldestOverdueDays);
    }
}

/// <summary>Riskli müşteriler — tahsilat masasının çalışma listesi.</summary>
public sealed record GetCreditWatchlistQuery(int Limit = 50) : IRequest<IReadOnlyList<CustomerCreditDto>>;

internal sealed class GetCreditWatchlistHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetCreditWatchlistQuery, IReadOnlyList<CustomerCreditDto>>
{
    public async ValueTask<IReadOnlyList<CustomerCreditDto>> Handle(
        GetCreditWatchlistQuery request, CancellationToken cancellationToken)
    {
        var now = dateTime.Now;

        // Yalnızca limiti tanımlı ya da durumu temiz olmayan cariler taranır; peşin
        // çalışan müşteriyi listeye koymanın anlamı yok.
        var contacts = await db.Contacts.AsNoTracking()
            .Where(c => c.CreditLimit != null || c.BillingStatus != BillingStatus.Current)
            .ToListAsync(cancellationToken);

        if (contacts.Count == 0) return [];

        var ids = contacts.Select(c => c.Id).ToList();
        var exposures = await CreditExposureCalculator.ForCustomersAsync(db, ids, now, cancellationToken);

        return contacts
            .Select(c =>
            {
                var exposure = exposures.GetValueOrDefault(c.Id, CreditExposure.None);
                var result = CreditPolicy.Evaluate(c.CreditLimit, c.BillingStatus, exposure);

                return new CustomerCreditDto(
                    c.Id, c.Name, c.CreditLimit, c.PaymentTermDays, c.BillingStatus,
                    c.CreditHoldReason, c.CreditReviewedAt, result.Decision, result.Reason,
                    result.Exposure, result.Available, result.UtilizationPercent,
                    exposure.OpenBalance, exposure.OverdueBalance,
                    exposure.OverdueInvoiceCount, exposure.OldestOverdueDays);
            })
            // En ağır karar üstte: tahsilat masası listeyi yukarıdan aşağı çalışır.
            .OrderByDescending(d => d.Decision)
            .ThenByDescending(d => d.OverdueBalance)
            .Take(Math.Clamp(request.Limit, 1, 500))
            .ToList();
    }
}

// ── Ayarlar ──────────────────────────────────────────────────────────────────
public sealed record SetCustomerCreditTermsCommand(
    Guid CustomerId, long? CreditLimit, int? PaymentTermDays,
    BillingStatus BillingStatus, string? HoldReason) : IRequest<bool>;

internal sealed class SetCustomerCreditTermsHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<SetCustomerCreditTermsCommand, bool>
{
    public async ValueTask<bool> Handle(
        SetCustomerCreditTermsCommand request, CancellationToken cancellationToken)
    {
        var contact = await db.Contacts.FirstOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (contact is null) return false;

        contact.SetCreditTerms(
            request.CreditLimit, request.PaymentTermDays, request.BillingStatus,
            request.HoldReason, dateTime.Now);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Fatura kırılımı ──────────────────────────────────────────────────────────
public sealed record GetCreditInvoicesQuery(Guid CustomerId)
    : IRequest<IReadOnlyList<CreditInvoiceDto>>;

internal sealed class GetCreditInvoicesHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetCreditInvoicesQuery, IReadOnlyList<CreditInvoiceDto>>
{
    public async ValueTask<IReadOnlyList<CreditInvoiceDto>> Handle(
        GetCreditInvoicesQuery request, CancellationToken cancellationToken)
    {
        // Süzgeç CreditExposureCalculator ile birebir aynı olmalı: kırılımın toplamı
        // ekranda yazan riski vermezse operatör hangisine güveneceğini bilemez.
        var rows = await db.LedgerInvoices.AsNoTracking()
            .Where(i => i.CustomerId == request.CustomerId
                        && i.Balance > 0
                        && i.Status != InvoiceStatus.Draft
                        && i.Status != InvoiceStatus.Canceled
                        && i.Status != InvoiceStatus.Refunded)
            .Select(i => new
            {
                i.Id, i.Number, i.DueDate, i.Balance, i.Currency,
                Rate = i.RevaluedRate ?? i.ExchangeRate,
            })
            .ToListAsync(cancellationToken);

        var today = DateOnly.FromDateTime(dateTime.Now);

        return rows
            .Select(r => new CreditInvoiceDto(
                r.Id, r.Number, r.DueDate,
                r.DueDate is { } due && due < today ? today.DayNumber - due.DayNumber : 0,
                r.Balance, r.Currency, r.Rate,
                CurrencyConversion.ToBase(r.Balance, r.Rate)))
            .OrderByDescending(i => i.BaseAmount)
            .ToList();
    }
}

/// <summary>
/// Açık ve vadesi geçmiş bakiyeyi fatura kayıtlarından hesaplar. Sipariş oluşturma ve
/// panel aynı rakamı görsün diye tek yerde toplandı.
/// </summary>
public static class CreditExposureCalculator
{
    public static async Task<CreditExposure> ForCustomerAsync(
        IApplicationDbContext db, Guid customerId, DateTime now, CancellationToken ct)
    {
        var map = await ForCustomersAsync(db, [customerId], now, ct);
        return map.GetValueOrDefault(customerId, CreditExposure.None);
    }

    public static async Task<IReadOnlyDictionary<Guid, CreditExposure>> ForCustomersAsync(
        IApplicationDbContext db, IReadOnlyList<Guid> customerIds, DateTime now, CancellationToken ct)
    {
        if (customerIds.Count == 0) return new Dictionary<Guid, CreditExposure>();

        // Taslak fatura henüz borç değildir; iptal ve iade edilen de sayılmaz.
        var rows = await db.LedgerInvoices.AsNoTracking()
            .Where(i => i.CustomerId != null && customerIds.Contains(i.CustomerId.Value)
                        && i.Balance > 0
                        && i.Status != InvoiceStatus.Draft
                        && i.Status != InvoiceStatus.Canceled
                        && i.Status != InvoiceStatus.Refunded)
            .Select(i => new
            {
                CustomerId = i.CustomerId!.Value, i.Balance, i.DueDate, i.Currency,
                Rate = i.RevaluedRate ?? i.ExchangeRate,
            })
            .ToListAsync(ct);

        var today = DateOnly.FromDateTime(now);

        return rows
            // Risk yerel parada toplanıyor. Çevrilmeden toplandığında 12.500 dolarlık
            // fatura 12.500 lira sayılıyor, limitini kat kat aşmış müşteri "sınırlar
            // içinde" görünüyordu — ve aynı hesap sipariş kontrolünü de besliyor.
            .Select(r => new
            {
                r.CustomerId, r.DueDate,
                Base = CurrencyConversion.ToBase(r.Balance, r.Rate),
            })
            .GroupBy(r => r.CustomerId)
            .ToDictionary(g => g.Key, g =>
            {
                var overdue = g.Where(r => r.DueDate != null && r.DueDate < today).ToList();

                return new CreditExposure(
                    OpenBalance: g.Sum(r => r.Base),
                    OverdueBalance: overdue.Sum(r => r.Base),
                    OverdueInvoiceCount: overdue.Count,
                    OldestOverdueDays: overdue.Count == 0
                        ? 0
                        : overdue.Max(r => today.DayNumber - r.DueDate!.Value.DayNumber));
            });
    }
}
