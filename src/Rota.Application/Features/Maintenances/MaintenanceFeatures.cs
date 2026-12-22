using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Maintenances;

public sealed record MaintenanceDto(
    Guid Id, string PublicId, Guid? VehicleId, string Title, string? Type, string Status,
    long? LaborCost, long? PartsCost, long? TotalCost, string Currency,
    DateTime? ScheduledAt, DateTime? CompletedAt, DateTime? Created,
    string? Description = null, double? Odometer = null);

// ── Oluştur ──────────────────────────────────────────────────────────────────
public sealed record CreateMaintenanceCommand(
    Guid? VehicleId, string Title, string? Type, string? Description, long? LaborCost, long? PartsCost,
    string? Currency, DateTime? ScheduledAt, double? Odometer) : IRequest<Guid>;

internal sealed class CreateMaintenanceHandler(IApplicationDbContext db) : IRequestHandler<CreateMaintenanceCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateMaintenanceCommand request, CancellationToken cancellationToken)
    {
        var maintenance = Maintenance.Create(
            request.VehicleId, request.Title, request.Type, request.Description,
            request.LaborCost, request.PartsCost, request.Currency ?? "TRY", request.ScheduledAt, request.Odometer);
        db.Maintenances.Add(maintenance);
        await db.SaveChangesAsync(cancellationToken);
        return maintenance.Id;
    }
}

// ── Listele ──────────────────────────────────────────────────────────────────
public sealed record GetMaintenancesQuery(int Page = 1, int PageSize = 20, string? Status = null, Guid? VehicleId = null)
    : IRequest<PaginatedResult<MaintenanceDto>>;

internal sealed class GetMaintenancesHandler(IApplicationDbContext db) : IRequestHandler<GetMaintenancesQuery, PaginatedResult<MaintenanceDto>>
{
    public async ValueTask<PaginatedResult<MaintenanceDto>> Handle(GetMaintenancesQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Maintenances.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var status = request.Status.Trim().ToLower();
            query = query.Where(m => m.Status == status);
        }
        if (request.VehicleId is { } vehicleId)
            query = query.Where(m => m.VehicleId == vehicleId);

        var ordered = query.OrderByDescending(m => m.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(m => new MaintenanceDto(
                m.Id, m.PublicId, m.VehicleId, m.Title, m.Type, m.Status,
                m.LaborCost, m.PartsCost, m.TotalCost, m.Currency, m.ScheduledAt, m.CompletedAt, m.Created,
                m.Description, m.Odometer))
            .ToListAsync(cancellationToken);

        return new PaginatedResult<MaintenanceDto>(items, total, page, size);
    }
}

// ── Durum güncelle / tamamla ─────────────────────────────────────────────────
public sealed record UpdateMaintenanceStatusCommand(Guid Id, string Status) : IRequest<bool>;

internal sealed class UpdateMaintenanceStatusHandler(IApplicationDbContext db, IDateTime dateTime) : IRequestHandler<UpdateMaintenanceStatusCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateMaintenanceStatusCommand request, CancellationToken cancellationToken)
    {
        var maintenance = await db.Maintenances.FirstOrDefaultAsync(m => m.Id == request.Id, cancellationToken);
        if (maintenance is null) return false;

        if (string.Equals(request.Status, "completed", StringComparison.OrdinalIgnoreCase))
            maintenance.Complete(dateTime.Now);
        else
            maintenance.SetStatus(request.Status);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Düzenle ──────────────────────────────────────────────────────────────────

/// <summary>
/// Bakım kaydını düzeltir.
///
/// <para>Durum ve tamamlanma zamanı burada yok — onları <c>UpdateMaintenanceStatusCommand</c>
/// yürütüyor. Toplam maliyet varlık içinde yeniden hesaplanıyor: işçilik ve parça
/// düzeltilip toplam eski değerde kalsaydı filo gideri raporu sessizce yanlış olurdu.</para>
/// </summary>
public sealed record UpdateMaintenanceCommand(
    Guid Id, Guid? VehicleId, string Title, string? Type, string? Description,
    long? LaborCost, long? PartsCost, DateTime? ScheduledAt, double? Odometer) : IRequest<bool>;

internal sealed class UpdateMaintenanceHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateMaintenanceCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateMaintenanceCommand request, CancellationToken cancellationToken)
    {
        var maintenance = await db.Maintenances.FirstOrDefaultAsync(m => m.Id == request.Id, cancellationToken);
        if (maintenance is null) return false;

        maintenance.Update(
            request.VehicleId, request.Title, request.Type, request.Description,
            request.LaborCost, request.PartsCost, request.ScheduledAt, request.Odometer);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Sil ──────────────────────────────────────────────────────────────────────

/// <summary>
/// Bakım kaydını siler (soft-delete). Bakıma hiçbir kayıt referans vermiyor, dolayısıyla
/// arızada olduğu gibi geçmiş koruması gerekmiyor.
/// </summary>
public sealed record DeleteMaintenanceCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteMaintenanceHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteMaintenanceCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteMaintenanceCommand request, CancellationToken cancellationToken)
    {
        var maintenance = await db.Maintenances.FirstOrDefaultAsync(m => m.Id == request.Id, cancellationToken);
        if (maintenance is null) return false;

        db.Maintenances.Remove(maintenance);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
