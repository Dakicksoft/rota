using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Compliance;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Compliance;

public sealed record ComplianceDocumentDto(
    Guid Id, string PublicId, string HolderType, Guid HolderId, string HolderName,
    string Type, string TypeLabel, bool IsBlocking, string? DocumentNumber,
    string? IssuingAuthority, DateOnly IssuedOn, DateOnly? ExpiresOn, int? DaysToExpiry,
    string State, string StateLabel, Guid? FileId, string? Notes);

public sealed record DocumentStatusDto(
    string Type, string TypeLabel, string State, string StateLabel, bool IsBlocking,
    bool Blocks, DateOnly? ExpiresOn, int? DaysToExpiry, string? DocumentNumber);

public sealed record ReadinessDto(
    string HolderType, Guid HolderId, string HolderName, bool IsReady,
    string? Reason, List<DocumentStatusDto> Documents);

public sealed record DispatchCheckDto(
    bool IsReady, ReadinessDto? Vehicle, ReadinessDto? Driver, List<string> Reasons);

public sealed record ExpiringDocumentDto(
    Guid DocumentId, string HolderType, Guid HolderId, string HolderName,
    string Type, string TypeLabel, DateOnly? ExpiresOn, int? DaysToExpiry,
    bool IsBlocking, bool IsExpired);

public sealed record FleetComplianceDto(
    int ReadyVehicles, int BlockedVehicles, int ReadyDrivers, int BlockedDrivers,
    int ExpiredCount, int ExpiringCount, List<ExpiringDocumentDto> Expiring);

// ── Belgeler ─────────────────────────────────────────────────────────────────
public sealed record GetDocumentsQuery(DocumentHolderType HolderType, Guid HolderId,
    bool IncludeArchived = false) : IRequest<IReadOnlyList<ComplianceDocumentDto>>;

internal sealed class GetDocumentsHandler(
    IApplicationDbContext db, IComplianceService compliance, IDateTime dateTime)
    : IRequestHandler<GetDocumentsQuery, IReadOnlyList<ComplianceDocumentDto>>
{
    public async ValueTask<IReadOnlyList<ComplianceDocumentDto>> Handle(
        GetDocumentsQuery request, CancellationToken cancellationToken)
    {
        var documents = await compliance.ListAsync(
            request.HolderType, request.HolderId, request.IncludeArchived, cancellationToken);

        if (documents.Count == 0) return [];

        var name = request.HolderType == DocumentHolderType.Vehicle
            ? await db.Vehicles.AsNoTracking().Where(v => v.Id == request.HolderId)
                .Select(v => v.PlateNumber ?? v.Name).FirstOrDefaultAsync(cancellationToken)
            : await db.Drivers.AsNoTracking().Where(d => d.Id == request.HolderId)
                .Select(d => d.Name).FirstOrDefaultAsync(cancellationToken);

        var today = DateOnly.FromDateTime(dateTime.Now);

        return documents.Select(d =>
        {
            var days = d.DaysToExpiry(today);

            var state = !d.IsValidOn(today)
                ? DocumentState.Expired
                : days is { } remaining && remaining <= DispatchReadiness.DefaultWarningDays
                    ? DocumentState.ExpiringSoon
                    : DocumentState.Valid;

            return new ComplianceDocumentDto(
                d.Id, d.PublicId, d.HolderType.ToString(), d.HolderId, name ?? "—",
                d.Type.ToString(), ComplianceDocument.Label(d.Type),
                ComplianceDocument.IsBlocking(d.Type), d.DocumentNumber, d.IssuingAuthority,
                d.IssuedOn, d.ExpiresOn, days, state.ToString(), DispatchReadiness.Label(state),
                d.FileId, d.Notes);
        }).ToList();
    }
}

public sealed record UpsertDocumentCommand(
    DocumentHolderType HolderType, Guid HolderId, ComplianceDocumentType Type,
    DateOnly IssuedOn, DateOnly? ExpiresOn = null, string? DocumentNumber = null,
    string? IssuingAuthority = null, Guid? FileId = null, string? Notes = null)
    : IRequest<Guid>;

internal sealed class UpsertDocumentHandler(IComplianceService compliance)
    : IRequestHandler<UpsertDocumentCommand, Guid>
{
    public async ValueTask<Guid> Handle(
        UpsertDocumentCommand request, CancellationToken cancellationToken)
    {
        var document = await compliance.UpsertAsync(
            request.HolderType, request.HolderId, request.Type, request.IssuedOn,
            request.ExpiresOn, request.DocumentNumber, request.IssuingAuthority,
            request.FileId, request.Notes, cancellationToken);

        return document.Id;
    }
}

public sealed record ArchiveDocumentCommand(Guid DocumentId) : IRequest<bool>;

internal sealed class ArchiveDocumentHandler(IComplianceService compliance)
    : IRequestHandler<ArchiveDocumentCommand, bool>
{
    public async ValueTask<bool> Handle(
        ArchiveDocumentCommand request, CancellationToken cancellationToken) =>
        await compliance.ArchiveAsync(request.DocumentId, cancellationToken);
}

// ── Yola çıkabilirlik ────────────────────────────────────────────────────────
public sealed record CheckDispatchQuery(Guid? VehicleId, Guid? DriverId, DateOnly? OnDate = null)
    : IRequest<DispatchCheckDto>;

internal sealed class CheckDispatchHandler(IComplianceService compliance)
    : IRequestHandler<CheckDispatchQuery, DispatchCheckDto>
{
    public async ValueTask<DispatchCheckDto> Handle(
        CheckDispatchQuery request, CancellationToken cancellationToken)
    {
        var check = await compliance.CheckDispatchAsync(
            request.VehicleId, request.DriverId, request.OnDate, cancellationToken);

        return new DispatchCheckDto(
            check.IsReady, Map(check.Vehicle), Map(check.Driver), check.Reasons.ToList());
    }

    internal static ReadinessDto? Map(ReadinessCheck? check) => check is null ? null : new(
        check.HolderType.ToString(), check.HolderId, check.HolderName, check.IsReady,
        check.Reason,
        check.Documents.Select(d => new DocumentStatusDto(
            d.Type.ToString(), d.Label, d.State.ToString(), DispatchReadiness.Label(d.State),
            d.IsBlocking, d.Blocks, d.ExpiresOn, d.DaysToExpiry, d.DocumentNumber)).ToList());
}

// ── Filo panosu ──────────────────────────────────────────────────────────────
public sealed record GetFleetComplianceQuery(int WithinDays = DispatchReadiness.DefaultWarningDays)
    : IRequest<FleetComplianceDto>;

internal sealed class GetFleetComplianceHandler(
    IApplicationDbContext db, IComplianceService compliance)
    : IRequestHandler<GetFleetComplianceQuery, FleetComplianceDto>
{
    public async ValueTask<FleetComplianceDto> Handle(
        GetFleetComplianceQuery request, CancellationToken cancellationToken)
    {
        var expiring = await compliance.ExpiringAsync(request.WithinDays, cancellationToken);

        var vehicleIds = await db.Vehicles.AsNoTracking()
            .Select(v => v.Id).ToListAsync(cancellationToken);

        var driverIds = await db.Drivers.AsNoTracking()
            .Select(d => d.Id).ToListAsync(cancellationToken);

        var readyVehicles = 0;
        var readyDrivers = 0;

        foreach (var id in vehicleIds)
            if (await compliance.EvaluateAsync(DocumentHolderType.Vehicle, id, ct: cancellationToken)
                is { IsReady: true }) readyVehicles++;

        foreach (var id in driverIds)
            if (await compliance.EvaluateAsync(DocumentHolderType.Driver, id, ct: cancellationToken)
                is { IsReady: true }) readyDrivers++;

        return new FleetComplianceDto(
            readyVehicles, vehicleIds.Count - readyVehicles,
            readyDrivers, driverIds.Count - readyDrivers,
            expiring.Count(e => e.IsExpired), expiring.Count(e => !e.IsExpired),
            expiring.Select(e => new ExpiringDocumentDto(
                e.DocumentId, e.HolderType.ToString(), e.HolderId, e.HolderName,
                e.Type.ToString(), e.TypeLabel, e.ExpiresOn, e.DaysToExpiry,
                e.IsBlocking, e.IsExpired)).ToList());
    }
}
