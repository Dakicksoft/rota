using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Compliance;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Compliance;

public sealed record ViolationDto(string Code, string Description, DateTime At);

public sealed record DrivingHoursDto(
    Guid DriverId, int ContinuousDrivingMinutes, int ShiftDrivingMinutes, int DailyLimitMinutes,
    int WeeklyDrivingMinutes, int FortnightDrivingMinutes, int ExtendedDaysThisWeek,
    int DutyWindowMinutes, int MinutesSinceWeeklyRest,
    bool BreakDue, bool DailyRestDue, bool CanDrive, DateTime? AvailableUntil,
    int MinutesUntilBreak, int MinutesUntilDailyLimit, int MinutesUntilWeeklyLimit,
    int MinutesUntilWeeklyRest, int MinutesRemaining,
    int RestingMinutes, int MinutesUntilBreakEnds,
    string? BlockReason, List<ViolationDto> Violations);

public sealed record DriverHoursDto(
    Guid DriverId, string DriverName, bool HasOpenRecord, bool OnDuty,
    string? CurrentActivity, string? CurrentActivityLabel, DrivingHoursDto Status);

public sealed record DutyRecordDto(
    Guid Id, Guid DriverId, string Activity, string ActivityLabel, DateTime StartedAt,
    DateTime? EndedAt, int Minutes, string Source, string SourceLabel, string? Notes);

// ── Durum ────────────────────────────────────────────────────────────────────
public sealed record GetDriverHoursQuery(Guid DriverId, DateTime? AsOf = null)
    : IRequest<DrivingHoursDto?>;

internal sealed class GetDriverHoursHandler(IDrivingHoursService hours)
    : IRequestHandler<GetDriverHoursQuery, DrivingHoursDto?>
{
    public async ValueTask<DrivingHoursDto?> Handle(
        GetDriverHoursQuery request, CancellationToken cancellationToken)
    {
        var status = await hours.EvaluateAsync(request.DriverId, request.AsOf, cancellationToken);
        return status is null ? null : Map(status);
    }

    internal static DrivingHoursDto Map(DrivingHoursStatus s) => new(
        s.DriverId, s.ContinuousDrivingMinutes, s.ShiftDrivingMinutes, s.DailyLimitMinutes,
        s.WeeklyDrivingMinutes, s.FortnightDrivingMinutes, s.ExtendedDaysThisWeek,
        s.DutyWindowMinutes, s.MinutesSinceWeeklyRest,
        s.BreakDue, s.DailyRestDue, s.CanDrive, s.AvailableUntil, s.MinutesUntilBreak,
        s.MinutesUntilDailyLimit, s.MinutesUntilWeeklyLimit, s.MinutesUntilWeeklyRest,
        s.MinutesRemaining, s.RestingMinutes, s.MinutesUntilBreakEnds, s.BlockReason,
        s.Violations.Select(v => new ViolationDto(v.Code, v.Description, v.At)).ToList());
}

public sealed record GetFleetHoursQuery(DateTime? AsOf = null) : IRequest<IReadOnlyList<DriverHoursDto>>;

internal sealed class GetFleetHoursHandler(IDrivingHoursService hours)
    : IRequestHandler<GetFleetHoursQuery, IReadOnlyList<DriverHoursDto>>
{
    public async ValueTask<IReadOnlyList<DriverHoursDto>> Handle(
        GetFleetHoursQuery request, CancellationToken cancellationToken)
    {
        var fleet = await hours.FleetAsync(request.AsOf, cancellationToken);

        return fleet.Select(s => new DriverHoursDto(
            s.DriverId, s.DriverName, s.HasOpenRecord, s.OnDuty,
            s.CurrentActivity?.ToString(),
            s.CurrentActivity is { } activity ? DrivingHours.Label(activity) : null,
            GetDriverHoursHandler.Map(s.Status))).ToList();
    }
}

// ── Kayıtlar ─────────────────────────────────────────────────────────────────
public sealed record GetDutyRecordsQuery(Guid DriverId, DateTime From, DateTime To)
    : IRequest<IReadOnlyList<DutyRecordDto>>;

internal sealed class GetDutyRecordsHandler(IDrivingHoursService hours)
    : IRequestHandler<GetDutyRecordsQuery, IReadOnlyList<DutyRecordDto>>
{
    public async ValueTask<IReadOnlyList<DutyRecordDto>> Handle(
        GetDutyRecordsQuery request, CancellationToken cancellationToken)
    {
        var records = await hours.ListAsync(
            request.DriverId, request.From, request.To, cancellationToken);

        return records.Select(r => new DutyRecordDto(
            r.Id, r.DriverId, r.Activity.ToString(), DrivingHours.Label(r.Activity),
            r.StartedAt, r.EndedAt,
            (int)((r.EndedAt ?? DateTime.UtcNow) - r.StartedAt).TotalMinutes,
            r.Source.ToString(), DutyRecord.Label(r.Source), r.Notes)).ToList();
    }
}

public sealed record StartActivityCommand(
    Guid DriverId, DutyActivity Activity, DateTime? At = null,
    Guid? VehicleId = null, Guid? ManifestId = null) : IRequest<Guid>;

internal sealed class StartActivityHandler(IDrivingHoursService hours)
    : IRequestHandler<StartActivityCommand, Guid>
{
    public async ValueTask<Guid> Handle(
        StartActivityCommand request, CancellationToken cancellationToken)
    {
        var record = await hours.StartActivityAsync(
            request.DriverId, request.Activity, request.At, DutySource.Driver,
            request.VehicleId, request.ManifestId, cancellationToken);

        return record.Id;
    }
}

public sealed record CloseActivityCommand(Guid DriverId, DateTime? At = null) : IRequest<bool>;

internal sealed class CloseActivityHandler(IDrivingHoursService hours)
    : IRequestHandler<CloseActivityCommand, bool>
{
    public async ValueTask<bool> Handle(
        CloseActivityCommand request, CancellationToken cancellationToken) =>
        await hours.CloseActivityAsync(request.DriverId, request.At, ct: cancellationToken);
}

public sealed record RecordDutyCommand(
    Guid DriverId, DutyActivity Activity, DateTime StartedAt, DateTime EndedAt,
    string? Notes = null) : IRequest<Guid>;

internal sealed class RecordDutyHandler(IDrivingHoursService hours)
    : IRequestHandler<RecordDutyCommand, Guid>
{
    public async ValueTask<Guid> Handle(RecordDutyCommand request, CancellationToken cancellationToken)
    {
        var record = await hours.RecordAsync(
            request.DriverId, request.Activity, request.StartedAt, request.EndedAt,
            DutySource.Manual, request.Notes, cancellationToken);

        return record.Id;
    }
}
