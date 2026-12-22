using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Domain.Entities;

using Rota.Domain.Common;

namespace Rota.Application.Features.FuelReports;

public sealed record FuelReportDto(
    Guid Id, string PublicId, Guid? VehicleId, Guid? DriverId, Guid? OrderId,
    double? Odometer, double? Volume, string? VolumeUnit, long? Amount, string Currency, string Status, DateTime? Created,
    string? Notes = null)
{
    public string StatusLabel => StatusLabels.FuelReport(Status);
}

// ── Oluştur ──────────────────────────────────────────────────────────────────
public sealed record CreateFuelReportCommand(
    Guid? VehicleId, Guid? DriverId, double? Volume, string? VolumeUnit, long? Amount, string? Currency,
    double? Odometer, Guid? OrderId, double? Longitude, double? Latitude, string? Notes) : IRequest<Guid>;

internal sealed class CreateFuelReportHandler(IApplicationDbContext db) : IRequestHandler<CreateFuelReportCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateFuelReportCommand request, CancellationToken cancellationToken)
    {
        var report = FuelReport.Create(
            request.VehicleId, request.DriverId, request.Volume, request.VolumeUnit, request.Amount,
            request.Currency ?? "TRY", request.Odometer, request.OrderId, request.Longitude, request.Latitude, request.Notes);
        db.FuelReports.Add(report);
        await db.SaveChangesAsync(cancellationToken);
        return report.Id;
    }
}

// ── Listele ──────────────────────────────────────────────────────────────────
public sealed record GetFuelReportsQuery(int Page = 1, int PageSize = 20, Guid? VehicleId = null)
    : IRequest<PaginatedResult<FuelReportDto>>;

internal sealed class GetFuelReportsHandler(IApplicationDbContext db)
    : IRequestHandler<GetFuelReportsQuery, PaginatedResult<FuelReportDto>>
{
    public async ValueTask<PaginatedResult<FuelReportDto>> Handle(GetFuelReportsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.FuelReports.AsNoTracking();
        if (request.VehicleId is { } vehicleId)
            query = query.Where(f => f.VehicleId == vehicleId);

        var ordered = query.OrderByDescending(f => f.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(f => new FuelReportDto(
                f.Id, f.PublicId, f.VehicleId, f.DriverId, f.OrderId,
                f.Odometer, f.Volume, f.VolumeUnit, f.Amount, f.Currency, f.Status, f.Created, f.Notes))
            .ToListAsync(cancellationToken);

        return new PaginatedResult<FuelReportDto>(items, total, page, size);
    }
}

// ── Güncelle ─────────────────────────────────────────────────────────────────

/// <summary>
/// Fişten yanlış girilen bilgileri düzeltir.
///
/// <para>Konum ve sefer bağı dışarıda: konumu sürücü uygulaması pompada yazıyor, sefer
/// bağını kârlılık akışı kuruyor. Elle düzeltme fişteki rakamlar içindir.</para>
/// </summary>
public sealed record UpdateFuelReportCommand(
    Guid Id, Guid? VehicleId, Guid? DriverId, double? Volume, string? VolumeUnit,
    long? Amount, double? Odometer, string? Notes) : IRequest<bool>;

internal sealed class UpdateFuelReportHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateFuelReportCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateFuelReportCommand request, CancellationToken cancellationToken)
    {
        var report = await db.FuelReports.FirstOrDefaultAsync(f => f.Id == request.Id, cancellationToken);
        if (report is null) return false;

        report.Update(
            request.VehicleId, request.DriverId, request.Volume, request.VolumeUnit,
            request.Amount, request.Odometer, request.Notes);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Sil ──────────────────────────────────────────────────────────────────────
public sealed record DeleteFuelReportCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteFuelReportHandler(IApplicationDbContext db) : IRequestHandler<DeleteFuelReportCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFuelReportCommand request, CancellationToken cancellationToken)
    {
        var report = await db.FuelReports.FirstOrDefaultAsync(f => f.Id == request.Id, cancellationToken);
        if (report is null) return false;
        db.FuelReports.Remove(report);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
