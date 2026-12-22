using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Contracts;

public sealed record ContractTermDto(string Type, string Label, long Value, bool IsMonetary);

public sealed record ContractDto(
    Guid Id, string PublicId, string Number, string Title, string Kind, string KindLabel,
    Guid PartyId, string PartyName, DateOnly StartsOn, DateOnly? EndsOn, int? DaysToExpiry,
    bool AutoRenews, int RenewalMonths, string Status, string StatusLabel, bool IsEffective,
    Guid? FreightTariffId, string? TariffName, string Currency, DateTime? SignedAt,
    string? TerminationReason, string? Notes, Guid? FileId, List<ContractTermDto> Terms);

public sealed record ContractAlertDto(
    Guid ContractId, string Number, string Title, string PartyName, string Kind,
    DateOnly? EndsOn, int? DaysToExpiry, bool AutoRenews, DateOnly? NoticeDeadline,
    bool NoticeDeadlinePassed);

public sealed record ContractOverviewDto(
    int ActiveCount, int ExpiringCount, int NoticeDuePastCount, int DraftCount,
    List<ContractAlertDto> Alerts);

// ── Listeleme ────────────────────────────────────────────────────────────────
public sealed record GetContractsQuery(ContractKind? Kind = null, ContractStatus? Status = null)
    : IRequest<IReadOnlyList<ContractDto>>;

internal sealed class GetContractsHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetContractsQuery, IReadOnlyList<ContractDto>>
{
    public async ValueTask<IReadOnlyList<ContractDto>> Handle(
        GetContractsQuery request, CancellationToken cancellationToken)
    {
        var query = db.Contracts.AsNoTracking();
        if (request.Kind is { } kind) query = query.Where(c => c.Kind == kind);
        if (request.Status is { } status) query = query.Where(c => c.Status == status);

        var contracts = await query
            .OrderByDescending(c => c.StartsOn).ThenBy(c => c.PartyName)
            .ToListAsync(cancellationToken);

        if (contracts.Count == 0) return [];

        var ids = contracts.Select(c => c.Id).ToList();

        var terms = await db.ContractTerms.AsNoTracking()
            .Where(t => ids.Contains(t.ContractId))
            .ToListAsync(cancellationToken);

        var tariffIds = contracts.Where(c => c.FreightTariffId is not null)
            .Select(c => c.FreightTariffId!.Value).Distinct().ToList();

        var tariffs = await db.FreightTariffs.AsNoTracking()
            .Where(t => tariffIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);

        var today = DateOnly.FromDateTime(dateTime.Now);

        return contracts.Select(c => new ContractDto(
            c.Id, c.PublicId, c.Number, c.Title, c.Kind.ToString(), Contract.Label(c.Kind),
            c.PartyId, c.PartyName, c.StartsOn, c.EndsOn, c.DaysToExpiry(today),
            c.AutoRenews, c.RenewalMonths, c.Status.ToString(), Contract.Label(c.Status),
            c.IsEffectiveOn(today), c.FreightTariffId,
            c.FreightTariffId is { } id ? tariffs.GetValueOrDefault(id) : null,
            c.Currency, c.SignedAt, c.TerminationReason, c.Notes, c.FileId,
            terms.Where(t => t.ContractId == c.Id)
                .Select(t => new ContractTermDto(
                    t.Type.ToString(), t.Label, t.Value, Contract.IsMonetary(t.Type)))
                .ToList())).ToList();
    }
}

public sealed record GetContractOverviewQuery(int WithinDays = 60) : IRequest<ContractOverviewDto>;

internal sealed class GetContractOverviewHandler(
    IApplicationDbContext db, IContractService contracts)
    : IRequestHandler<GetContractOverviewQuery, ContractOverviewDto>
{
    public async ValueTask<ContractOverviewDto> Handle(
        GetContractOverviewQuery request, CancellationToken cancellationToken)
    {
        var alerts = await contracts.ExpiringAsync(request.WithinDays, cancellationToken);

        var counts = await db.Contracts.AsNoTracking()
            .GroupBy(c => c.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);

        return new ContractOverviewDto(
            counts.GetValueOrDefault(ContractStatus.Active),
            alerts.Count,
            alerts.Count(a => a.NoticeDeadlinePassed),
            counts.GetValueOrDefault(ContractStatus.Draft),
            alerts.Select(a => new ContractAlertDto(
                a.ContractId, a.Number, a.Title, a.PartyName, Contract.Label(a.Kind),
                a.EndsOn, a.DaysToExpiry, a.AutoRenews, a.NoticeDeadline,
                a.NoticeDeadlinePassed)).ToList());
    }
}

// ── Komutlar ─────────────────────────────────────────────────────────────────
public sealed record CreateContractCommand(
    string Title, ContractKind Kind, Guid PartyId, DateOnly StartsOn, DateOnly? EndsOn = null,
    bool AutoRenews = false, int RenewalMonths = 12, Guid? FreightTariffId = null,
    Dictionary<ContractTermType, long>? Terms = null, string? Notes = null) : IRequest<Guid>;

internal sealed class CreateContractHandler(IContractService contracts)
    : IRequestHandler<CreateContractCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateContractCommand request, CancellationToken cancellationToken)
    {
        var contract = await contracts.CreateAsync(
            request.Title, request.Kind, request.PartyId, request.StartsOn, request.EndsOn,
            request.AutoRenews, request.RenewalMonths, request.FreightTariffId,
            request.Terms, request.Notes, cancellationToken);

        return contract.Id;
    }
}

public sealed record ContractActionCommand(Guid ContractId, string Action, string? Reason = null)
    : IRequest<ContractResult>;

internal sealed class ContractActionHandler(IContractService contracts)
    : IRequestHandler<ContractActionCommand, ContractResult>
{
    public async ValueTask<ContractResult> Handle(
        ContractActionCommand request, CancellationToken cancellationToken) =>
        request.Action.ToLowerInvariant() switch
        {
            "activate" => await contracts.ActivateAsync(request.ContractId, cancellationToken),
            "renew" => await contracts.RenewAsync(request.ContractId, cancellationToken),
            "terminate" => await contracts.TerminateAsync(
                request.ContractId, request.Reason ?? "", cancellationToken),
            _ => ContractResult.Fail($"Bilinmeyen işlem: {request.Action}"),
        };
}

public sealed record SetContractTermCommand(Guid ContractId, ContractTermType Type, long Value)
    : IRequest<ContractResult>;

internal sealed class SetContractTermHandler(IContractService contracts)
    : IRequestHandler<SetContractTermCommand, ContractResult>
{
    public async ValueTask<ContractResult> Handle(
        SetContractTermCommand request, CancellationToken cancellationToken) =>
        await contracts.SetTermAsync(
            request.ContractId, request.Type, request.Value, cancellationToken);
}
