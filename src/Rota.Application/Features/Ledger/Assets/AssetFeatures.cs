using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Application.Features.Ledger.Assets;

public sealed record FixedAssetDto(
    Guid Id, string PublicId, string Number, string Name, string Class, string ClassLabel,
    DateOnly AcquiredOn, long Cost, long SalvageValue, int UsefulLifeYears,
    string Method, string MethodLabel, long AccumulatedDepreciation, long BookValue,
    string Status, string StatusLabel, Guid? VehicleId, string? VehiclePlate,
    string AssetAccountCode, string ExpenseAccountCode,
    int? LastDepreciatedYear, int? LastDepreciatedMonth,
    DateOnly? DisposedOn, long? DisposalProceeds);

public sealed record DepreciationYearDto(
    int Year, long Amount, long Accumulated, long BookValue, int Months);

public sealed record AssetRegisterDto(
    long TotalCost, long TotalAccumulated, long TotalBookValue, int ActiveCount,
    int FullyDepreciatedCount, long MonthlyDepreciation, List<FixedAssetDto> Assets);

// ── Kıymet listesi ───────────────────────────────────────────────────────────
public sealed record GetFixedAssetsQuery(FixedAssetStatus? Status = null)
    : IRequest<AssetRegisterDto>;

internal sealed class GetFixedAssetsHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetFixedAssetsQuery, AssetRegisterDto>
{
    public async ValueTask<AssetRegisterDto> Handle(
        GetFixedAssetsQuery request, CancellationToken cancellationToken)
    {
        var query = db.FixedAssets.AsNoTracking();
        if (request.Status is { } status) query = query.Where(a => a.Status == status);

        var assets = await query.OrderBy(a => a.Number).ToListAsync(cancellationToken);

        var vehicleIds = assets.Where(a => a.VehicleId is not null)
            .Select(a => a.VehicleId!.Value).ToList();

        var plates = await db.Vehicles.AsNoTracking()
            .Where(v => vehicleIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.PlateNumber ?? v.Name, cancellationToken);

        var today = DateOnly.FromDateTime(dateTime.Now);

        // Bu ayın amortisman yükü: bütçe ve nakit planlaması için tek bakışta gerekir.
        var monthly = assets
            .Where(a => a.Status == FixedAssetStatus.Active)
            .Sum(a => a.Schedule().FirstOrDefault(r => r.Year == today.Year) is { } row
                ? DepreciationSchedule.MonthlyAmount(row, today.Month)
                : 0);

        return new AssetRegisterDto(
            assets.Sum(a => a.Cost),
            assets.Sum(a => a.AccumulatedDepreciation),
            assets.Where(a => a.Status != FixedAssetStatus.Disposed).Sum(a => a.BookValue),
            assets.Count(a => a.Status == FixedAssetStatus.Active),
            assets.Count(a => a.Status == FixedAssetStatus.FullyDepreciated),
            monthly,
            assets.Select(a => new FixedAssetDto(
                a.Id, a.PublicId, a.Number, a.Name, a.Class.ToString(), FixedAsset.Label(a.Class),
                a.AcquiredOn, a.Cost, a.SalvageValue, a.UsefulLifeYears,
                a.Method.ToString(), DepreciationSchedule.Label(a.Method),
                a.AccumulatedDepreciation, a.BookValue,
                a.Status.ToString(), FixedAsset.Label(a.Status),
                a.VehicleId, a.VehicleId is { } id ? plates.GetValueOrDefault(id) : null,
                a.AssetAccountCode, a.ExpenseAccountCode,
                a.LastDepreciatedYear, a.LastDepreciatedMonth,
                a.DisposedOn, a.DisposalProceeds)).ToList());
    }
}

public sealed record GetDepreciationScheduleQuery(Guid AssetId)
    : IRequest<IReadOnlyList<DepreciationYearDto>>;

internal sealed class GetDepreciationScheduleHandler(IFixedAssetService assets)
    : IRequestHandler<GetDepreciationScheduleQuery, IReadOnlyList<DepreciationYearDto>>
{
    public async ValueTask<IReadOnlyList<DepreciationYearDto>> Handle(
        GetDepreciationScheduleQuery request, CancellationToken cancellationToken)
    {
        var schedule = await assets.ScheduleAsync(request.AssetId, cancellationToken);

        return schedule
            .Select(r => new DepreciationYearDto(r.Year, r.Amount, r.Accumulated, r.BookValue, r.Months))
            .ToList();
    }
}

public sealed record CreateFixedAssetCommand(
    string Name, AssetClass Class, DateOnly AcquiredOn, long Cost, int UsefulLifeYears,
    DepreciationMethod Method = DepreciationMethod.StraightLine, long SalvageValue = 0,
    Guid? VehicleId = null, string? SerialNumber = null, string? Location = null,
    string? Notes = null, bool PostAcquisition = true) : IRequest<Guid>;

internal sealed class CreateFixedAssetHandler(IFixedAssetService assets)
    : IRequestHandler<CreateFixedAssetCommand, Guid>
{
    public async ValueTask<Guid> Handle(
        CreateFixedAssetCommand request, CancellationToken cancellationToken)
    {
        var asset = await assets.CreateAsync(
            request.Name, request.Class, request.AcquiredOn, request.Cost,
            request.UsefulLifeYears, request.Method, request.SalvageValue, request.VehicleId,
            request.SerialNumber, request.Location, request.Notes, request.PostAcquisition,
            cancellationToken);

        return asset.Id;
    }
}

public sealed record RunDepreciationCommand(int? Year = null, int? Month = null, bool Post = false)
    : IRequest<DepreciationRunResult>;

internal sealed class RunDepreciationHandler(IFixedAssetService assets, IDateTime dateTime)
    : IRequestHandler<RunDepreciationCommand, DepreciationRunResult>
{
    public async ValueTask<DepreciationRunResult> Handle(
        RunDepreciationCommand request, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(dateTime.Now);

        return await assets.RunDepreciationAsync(
            request.Year ?? today.Year, request.Month ?? today.Month, request.Post,
            cancellationToken);
    }
}

public sealed record DisposeAssetCommand(
    Guid AssetId, DateOnly DisposedOn, long Proceeds, string? CashAccountCode = null)
    : IRequest<AssetResult>;

internal sealed class DisposeAssetHandler(IFixedAssetService assets)
    : IRequestHandler<DisposeAssetCommand, AssetResult>
{
    public async ValueTask<AssetResult> Handle(
        DisposeAssetCommand request, CancellationToken cancellationToken) =>
        await assets.DisposeAsync(
            request.AssetId, request.DisposedOn, request.Proceeds,
            string.IsNullOrWhiteSpace(request.CashAccountCode)
                ? ChartOfAccounts.Bank
                : request.CashAccountCode,
            cancellationToken);
}
