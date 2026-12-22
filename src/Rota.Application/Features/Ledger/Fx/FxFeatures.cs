using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Ledger.Fx;

public sealed record ExchangeRateDto(
    Guid Id, string Currency, DateOnly RateDate, int Unit,
    decimal? ForexBuying, decimal? ForexSelling, decimal? BanknoteBuying, decimal? BanknoteSelling,
    string Source, string? BulletinNo);

public sealed record RevaluationLineDto(
    Guid DocumentId, string DocumentType, string DocumentNo, string PartyName,
    string Currency, long OpenAmount, decimal BookedRate, decimal ValuationRate,
    long DifferenceBase, bool IsGain);

public sealed record RevaluationDto(
    DateOnly AsOf, List<RevaluationLineDto> Lines, long TotalGain, long TotalLoss,
    long Net, int Posted, List<string> Skipped);

// ── Kur tablosu ──────────────────────────────────────────────────────────────
public sealed record GetExchangeRatesQuery(DateOnly? From = null, DateOnly? To = null, string? Currency = null)
    : IRequest<IReadOnlyList<ExchangeRateDto>>;

internal sealed class GetExchangeRatesHandler(IExchangeRateService rates, IDateTime clock)
    : IRequestHandler<GetExchangeRatesQuery, IReadOnlyList<ExchangeRateDto>>
{
    public async ValueTask<IReadOnlyList<ExchangeRateDto>> Handle(
        GetExchangeRatesQuery request, CancellationToken cancellationToken)
    {
        var to = request.To ?? DateOnly.FromDateTime(clock.Now);
        var from = request.From ?? to.AddDays(-30);

        var records = await rates.ListAsync(from, to, request.Currency, cancellationToken);
        return records.Select(Map).ToList();
    }

    internal static ExchangeRateDto Map(ExchangeRate r) => new(
        r.Id, r.Currency, r.RateDate, r.Unit, r.ForexBuying, r.ForexSelling,
        r.BanknoteBuying, r.BanknoteSelling, r.Source, r.BulletinNo);
}

public sealed record SyncExchangeRatesCommand(DateOnly? Date = null) : IRequest<RateSyncResult>;

internal sealed class SyncExchangeRatesHandler(IExchangeRateService rates)
    : IRequestHandler<SyncExchangeRatesCommand, RateSyncResult>
{
    public async ValueTask<RateSyncResult> Handle(
        SyncExchangeRatesCommand request, CancellationToken cancellationToken) =>
        await rates.SyncFromTcmbAsync(request.Date, cancellationToken);
}

public sealed record UpsertExchangeRateCommand(
    string Currency, DateOnly Date, decimal ForexBuying, decimal? ForexSelling = null,
    decimal? BanknoteBuying = null, decimal? BanknoteSelling = null, int Unit = 1)
    : IRequest<ExchangeRateDto>;

internal sealed class UpsertExchangeRateHandler(IExchangeRateService rates)
    : IRequestHandler<UpsertExchangeRateCommand, ExchangeRateDto>
{
    public async ValueTask<ExchangeRateDto> Handle(
        UpsertExchangeRateCommand request, CancellationToken cancellationToken)
    {
        var record = await rates.UpsertAsync(
            request.Currency, request.Date, request.ForexBuying, request.ForexSelling,
            request.BanknoteBuying, request.BanknoteSelling, request.Unit, cancellationToken);

        return GetExchangeRatesHandler.Map(record);
    }
}

// ── Dönem sonu değerleme ─────────────────────────────────────────────────────
public sealed record RevalueCommand(DateOnly? AsOf = null, bool Post = false) : IRequest<RevaluationDto>;

internal sealed class RevalueHandler(IExchangeDifferenceService differences, IDateTime clock)
    : IRequestHandler<RevalueCommand, RevaluationDto>
{
    public async ValueTask<RevaluationDto> Handle(
        RevalueCommand request, CancellationToken cancellationToken)
    {
        var result = await differences.RevalueAsync(
            request.AsOf ?? DateOnly.FromDateTime(clock.Now), request.Post, cancellationToken);

        return new RevaluationDto(
            result.AsOf,
            result.Lines.Select(l => new RevaluationLineDto(
                l.DocumentId, l.DocumentType, l.DocumentNo, l.PartyName, l.Currency,
                l.OpenAmount, l.BookedRate, l.ValuationRate, l.DifferenceBase, l.IsGain)).ToList(),
            result.TotalGain, result.TotalLoss, result.Net, result.Posted,
            result.Skipped.ToList());
    }
}
