using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Application.Features.Ledger.Reconciliation;

public sealed record ReconciliationDto(
    Guid Id, string Number, string Kind, string KindLabel, Guid PartyId, string PartyType,
    string PartyName, string? PartyTaxNumber, string? PartyEmail, int Year, int Month,
    long OurAmount, long? TheirAmount, long? Difference, string Status, string StatusLabel,
    DateTime? SentAt, DateTime? RespondedAt, DateTime ExpiresAt, string? ResponseNote, string Token);

public sealed record BaBsLineDto(string TaxNumber, string PartyName, int DocumentCount, long TotalAmount);

public sealed record BaBsSectionDto(
    string Kind, string KindLabel, int Year, int Month, long Threshold,
    List<BaBsLineDto> Lines, long Total, int DocumentCount,
    int BelowThreshold, int Excluded, List<string> MissingTaxNumber);

public sealed record BaBsReportDto(BaBsSectionDto Purchases, BaBsSectionDto Sales, DateOnly DueDate);

// ── Mutabakat ────────────────────────────────────────────────────────────────
public sealed record GetReconciliationsQuery(
    ReconciliationStatus? Status = null, int? Year = null, int? Month = null)
    : IRequest<IReadOnlyList<ReconciliationDto>>;

internal sealed class GetReconciliationsHandler(IApplicationDbContext db)
    : IRequestHandler<GetReconciliationsQuery, IReadOnlyList<ReconciliationDto>>
{
    public async ValueTask<IReadOnlyList<ReconciliationDto>> Handle(
        GetReconciliationsQuery request, CancellationToken cancellationToken)
    {
        var query = db.ReconciliationRequests.AsNoTracking();

        if (request.Status is { } status) query = query.Where(r => r.Status == status);
        if (request.Year is { } year) query = query.Where(r => r.Year == year);
        if (request.Month is { } month) query = query.Where(r => r.Month == month);

        var requests = await query
            .OrderByDescending(r => r.Year).ThenByDescending(r => r.Month).ThenBy(r => r.PartyName)
            .ToListAsync(cancellationToken);

        return requests.Select(Map).ToList();
    }

    internal static ReconciliationDto Map(ReconciliationRequest r) => new(
        r.Id, r.Number, r.Kind.ToString(), ReconciliationRequest.Label(r.Kind),
        r.PartyId, r.PartyType, r.PartyName, r.PartyTaxNumber, r.PartyEmail,
        r.Year, r.Month, r.OurAmount, r.TheirAmount, r.Difference,
        r.Status.ToString(), ReconciliationRequest.Label(r.Status),
        r.SentAt, r.RespondedAt, r.ExpiresAt, r.ResponseNote, r.Token);
}

public sealed record GenerateReconciliationsCommand(ReconciliationKind Kind, int Year, int Month)
    : IRequest<IReadOnlyList<ReconciliationDto>>;

internal sealed class GenerateReconciliationsHandler(IReconciliationService reconciliation)
    : IRequestHandler<GenerateReconciliationsCommand, IReadOnlyList<ReconciliationDto>>
{
    public async ValueTask<IReadOnlyList<ReconciliationDto>> Handle(
        GenerateReconciliationsCommand request, CancellationToken cancellationToken)
    {
        var created = await reconciliation.GenerateAsync(
            request.Kind, request.Year, request.Month, cancellationToken);

        return created.Select(GetReconciliationsHandler.Map).ToList();
    }
}

public sealed record SendReconciliationCommand(Guid RequestId) : IRequest<ReconciliationResult>;

internal sealed class SendReconciliationHandler(IReconciliationService reconciliation)
    : IRequestHandler<SendReconciliationCommand, ReconciliationResult>
{
    public async ValueTask<ReconciliationResult> Handle(
        SendReconciliationCommand request, CancellationToken cancellationToken) =>
        await reconciliation.SendAsync(request.RequestId, cancellationToken);
}

public sealed record ViewReconciliationQuery(string Token) : IRequest<ReconciliationView?>;

internal sealed class ViewReconciliationHandler(IReconciliationService reconciliation)
    : IRequestHandler<ViewReconciliationQuery, ReconciliationView?>
{
    public async ValueTask<ReconciliationView?> Handle(
        ViewReconciliationQuery request, CancellationToken cancellationToken) =>
        await reconciliation.ViewByTokenAsync(request.Token, cancellationToken);
}

public sealed record RespondReconciliationCommand(string Token, long TheirAmount, string? Note = null)
    : IRequest<ReconciliationResult>;

internal sealed class RespondReconciliationHandler(IReconciliationService reconciliation)
    : IRequestHandler<RespondReconciliationCommand, ReconciliationResult>
{
    public async ValueTask<ReconciliationResult> Handle(
        RespondReconciliationCommand request, CancellationToken cancellationToken) =>
        await reconciliation.RespondAsync(
            request.Token, request.TheirAmount, request.Note, cancellationToken);
}

// ── Ba/Bs ────────────────────────────────────────────────────────────────────
public sealed record GetBaBsReportQuery(
    int? Year = null, int? Month = null, long? Threshold = null, bool ExcludeElectronic = true)
    : IRequest<BaBsReportDto>;

internal sealed class GetBaBsReportHandler(IBaBsService baBs, IDateTime dateTime)
    : IRequestHandler<GetBaBsReportQuery, BaBsReportDto>
{
    public async ValueTask<BaBsReportDto> Handle(
        GetBaBsReportQuery request, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(dateTime.Now);

        // Varsayılan olarak geçen ay: cari ay henüz kapanmadığı için bildirimi anlamsızdır.
        var previous = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);

        var report = await baBs.BuildAsync(
            request.Year ?? previous.Year, request.Month ?? previous.Month,
            request.Threshold, request.ExcludeElectronic, cancellationToken);

        return new BaBsReportDto(Map(report.Purchases), Map(report.Sales), report.DueDate);
    }

    private static BaBsSectionDto Map(BaBsSection section) => new(
        section.Kind.ToString(), BaBsForm.Label(section.Kind), section.Year, section.Month,
        section.Threshold,
        section.Lines.Select(l => new BaBsLineDto(
            l.TaxNumber, l.PartyName, l.DocumentCount, l.TotalAmount)).ToList(),
        section.Total, section.DocumentCount, section.BelowThreshold, section.Excluded,
        section.MissingTaxNumber.ToList());
}
