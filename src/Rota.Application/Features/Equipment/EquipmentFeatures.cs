using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;

namespace Rota.Application.Features.Equipment;

/// <summary>Bir yük gereksinimine uyan araç ve uyumsuzluk sebepleri.</summary>
public sealed record EquipmentMatch(
    Guid VehicleId, string? PlateNumber, string? Name,
    EquipmentType? Equipment, decimal? MinTemperatureC, decimal? MaxTemperatureC,
    bool IsCompatible, IReadOnlyList<string> Issues);

// ── Aracın ekipmanını belirle ────────────────────────────────────────────────
public sealed record SetVehicleEquipmentCommand(
    Guid VehicleId, EquipmentType? Equipment,
    decimal? MinTemperatureC = null, decimal? MaxTemperatureC = null,
    bool HasMultiTemperature = false) : IRequest<bool>;

internal sealed class SetVehicleEquipmentHandler(IApplicationDbContext db)
    : IRequestHandler<SetVehicleEquipmentCommand, bool>
{
    public async ValueTask<bool> Handle(SetVehicleEquipmentCommand request, CancellationToken cancellationToken)
    {
        var vehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.Id == request.VehicleId, cancellationToken);
        if (vehicle is null) return false;

        vehicle.SetEquipment(
            request.Equipment, request.MinTemperatureC, request.MaxTemperatureC, request.HasMultiTemperature);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Yükün gereksinimini belirle ──────────────────────────────────────────────
public sealed record SetPayloadRequirementsCommand(
    Guid OrderId, EquipmentType? RequiredEquipment,
    TemperatureRegime Regime = TemperatureRegime.Ambient,
    decimal? MinTemperatureC = null, decimal? MaxTemperatureC = null) : IRequest<bool>;

internal sealed class SetPayloadRequirementsHandler(IApplicationDbContext db)
    : IRequestHandler<SetPayloadRequirementsCommand, bool>
{
    public async ValueTask<bool> Handle(
        SetPayloadRequirementsCommand request, CancellationToken cancellationToken)
    {
        // Gereksinim siparişin yüküne yazılır; istemci sipariş kimliğiyle çağırır.
        var payloadId = await db.Orders.AsNoTracking()
            .Where(o => o.Id == request.OrderId)
            .Select(o => (Guid?)o.PayloadId)
            .FirstOrDefaultAsync(cancellationToken);

        if (payloadId is not { } id) return false;

        var payload = await db.Payloads.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (payload is null) return false;

        payload.SetRequirements(
            request.RequiredEquipment, request.Regime, request.MinTemperatureC, request.MaxTemperatureC);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Uygun araçları bul ───────────────────────────────────────────────────────
public sealed record FindSuitableVehiclesQuery(Guid OrderId, bool CompatibleOnly = false)
    : IRequest<IReadOnlyList<EquipmentMatch>>;

internal sealed class FindSuitableVehiclesHandler(IApplicationDbContext db)
    : IRequestHandler<FindSuitableVehiclesQuery, IReadOnlyList<EquipmentMatch>>
{
    public async ValueTask<IReadOnlyList<EquipmentMatch>> Handle(
        FindSuitableVehiclesQuery request, CancellationToken cancellationToken)
    {
        var payload = await db.Orders.AsNoTracking()
            .Where(o => o.Id == request.OrderId)
            .Join(db.Payloads.AsNoTracking(), o => o.PayloadId, p => p.Id, (o, p) => new
            {
                p.RequiredEquipment, p.TemperatureRegime, p.MinTemperatureC, p.MaxTemperatureC,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (payload is null) return [];

        var (defaultMin, defaultMax) = EquipmentCompatibility.RangeFor(payload.TemperatureRegime);
        var requiredMin = payload.MinTemperatureC ?? defaultMin;
        var requiredMax = payload.MaxTemperatureC ?? defaultMax;
        var needsCooling = payload.TemperatureRegime != TemperatureRegime.Ambient;

        var vehicles = await db.Vehicles.AsNoTracking()
            .Select(v => new
            {
                v.Id, v.PlateNumber, v.Name, v.Equipment, v.MinTemperatureC, v.MaxTemperatureC,
            })
            .ToListAsync(cancellationToken);

        var matches = vehicles.Select(v =>
        {
            var issues = new List<string>();

            if (payload.RequiredEquipment is { } required)
            {
                if (v.Equipment is not { } available)
                    issues.Add("Ekipman tanımlı değil.");
                else if (!EquipmentCompatibility.CanSubstitute(required, available))
                    issues.Add($"{EquipmentCompatibility.LabelFor(available)} — "
                               + $"{EquipmentCompatibility.LabelFor(required)} gerekiyor.");
            }

            if (needsCooling)
            {
                if (v.Equipment is not EquipmentType.Reefer)
                    issues.Add("Frigorifik değil.");
                else if (!EquipmentCompatibility.CoversTemperature(
                             v.MinTemperatureC, v.MaxTemperatureC, requiredMin, requiredMax))
                    issues.Add($"Soğutma aralığı yetersiz ({requiredMin:0.#}/{requiredMax:0.#} °C gerekiyor).");
            }

            return new EquipmentMatch(
                v.Id, v.PlateNumber, v.Name, v.Equipment, v.MinTemperatureC, v.MaxTemperatureC,
                issues.Count == 0, issues);
        });

        // Uyumlular önce; aralarında plakaya göre sıralı.
        return matches
            .Where(m => !request.CompatibleOnly || m.IsCompatible)
            .OrderByDescending(m => m.IsCompatible)
            .ThenBy(m => m.PlateNumber)
            .ToList();
    }
}
