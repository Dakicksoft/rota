using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Ai;

/// <summary>Yetenek çıktılarının ortak JSON ayarları — model okunabilir, kompakt çıktı ister.</summary>
internal static class CapabilityJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
}

/// <summary>Sipariş durum dağılımı ve toplam sayılar — "kaç sipariş var" sorularının temeli.</summary>
public sealed class OrderCountCapability(IApplicationDbContext db) : IAiCapability
{
    public string Name => "order.count";
    public AiCapabilityKind Kind => AiCapabilityKind.Context;
    public string Description =>
        "Siparişlerin duruma göre dağılımını ve toplam sayısını döndürür (created, dispatched, started, completed, canceled).";
    public string RequiredPermission => Permissions.FleetOpsListOrder;
    public string? ArgumentsSchema => null;

    public async Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var byStatus = await db.Orders.AsNoTracking()
            .GroupBy(o => o.Status)
            .Select(g => new { status = g.Key, count = g.Count() })
            .ToListAsync(cancellationToken);

        var total = byStatus.Sum(x => x.count);
        var active = byStatus.Where(x => x.status != "completed" && x.status != "canceled").Sum(x => x.count);

        return AiCapabilityResult.Ok(
            CapabilityJson.Serialize(new { total, active, byStatus }),
            $"{total} sipariş ({active} aktif)");
    }
}

/// <summary>Son siparişlerden küçük bir örnek — modelin somut kayıtlara atıf yapabilmesi için.</summary>
public sealed class OrderSamplesCapability(IApplicationDbContext db) : IAiCapability
{
    public string Name => "order.samples";
    public AiCapabilityKind Kind => AiCapabilityKind.Context;
    public string Description =>
        "Son siparişlerden örnekler döndürür (public id, durum, tip, sürücü atanmış mı, oluşturulma zamanı). " +
        "Opsiyonel argüman: {\"status\":\"created\",\"limit\":10}.";
    public string RequiredPermission => Permissions.FleetOpsListOrder;
    public string? ArgumentsSchema =>
        """{"type":"object","properties":{"status":{"type":"string"},"limit":{"type":"integer"}}}""";

    public async Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var args = CapabilityArguments.Parse(argumentsJson);
        var status = args.GetString("status");
        var limit = Math.Clamp(args.GetInt("limit") ?? 10, 1, 25);

        var query = db.Orders.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status))
        {
            var s = status.Trim().ToLower();
            query = query.Where(o => o.Status == s);
        }

        var orders = await query
            .OrderByDescending(o => o.Created)
            .Take(limit)
            .Select(o => new
            {
                id = o.Id,
                publicId = o.PublicId,
                status = o.Status,
                type = o.Type,
                hasDriver = o.DriverAssignedId != null,
                scheduledAt = o.ScheduledAt,
                created = o.Created,
            })
            .ToListAsync(cancellationToken);

        return AiCapabilityResult.Ok(
            CapabilityJson.Serialize(new { count = orders.Count, orders }),
            $"{orders.Count} sipariş örneği");
    }
}

/// <summary>Sürücü uygunluğu — atama önerileri için gerekli temel bilgi.</summary>
public sealed class DriverAvailabilityCapability(IApplicationDbContext db, IDateTime dateTime) : IAiCapability
{
    public string Name => "driver.availability";
    public AiCapabilityKind Kind => AiCapabilityKind.Context;
    public string Description =>
        "Sürücülerin uygunluk durumunu döndürür: toplam, çevrimiçi ve müsait sürücüler ile konumu bilinenlerin listesi.";
    public string RequiredPermission => Permissions.FleetOpsListDriver;
    public string? ArgumentsSchema => null;

    public async Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        // Saklanan Online bayrağı yalnızca seed tarafından yazılıyordu; buradan cevap veren
        // asistan, gerçek sürücüleri hiç çevrimiçi görmüyordu.
        var onlineSince = dateTime.Now - Rota.Domain.Entities.Driver.OnlineWindow;

        var drivers = await db.Drivers.AsNoTracking()
            .Select(d => new
            {
                id = d.Id,
                name = d.Name,
                status = d.Status,
                online = d.LastSeenAt != null && d.LastSeenAt >= onlineSince,
                hasLocation = d.Location != null,
                currentJobId = d.CurrentJobId,
            })
            .ToListAsync(cancellationToken);

        var available = drivers.Where(d => d.online && d.status == "available" && d.currentJobId == null).ToList();

        return AiCapabilityResult.Ok(
            CapabilityJson.Serialize(new
            {
                total = drivers.Count,
                online = drivers.Count(d => d.online),
                availableCount = available.Count,
                available,
            }),
            $"{available.Count}/{drivers.Count} sürücü müsait");
    }
}

/// <summary>Araç durumu — filo kapasitesi soruları için.</summary>
public sealed class VehicleStatusCapability(IApplicationDbContext db) : IAiCapability
{
    public string Name => "vehicle.status";
    public AiCapabilityKind Kind => AiCapabilityKind.Context;
    public string Description => "Araçların durum dağılımını ve çevrimiçi sayısını döndürür.";
    public string RequiredPermission => Permissions.FleetOpsListVehicle;
    public string? ArgumentsSchema => null;

    public async Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var vehicles = await db.Vehicles.AsNoTracking()
            .Select(v => new { v.Id, v.Name, v.PlateNumber, v.Status, v.Online })
            .ToListAsync(cancellationToken);

        return AiCapabilityResult.Ok(
            CapabilityJson.Serialize(new
            {
                total = vehicles.Count,
                online = vehicles.Count(v => v.Online),
                byStatus = vehicles.GroupBy(v => v.Status).Select(g => new { status = g.Key.ToString(), count = g.Count() }),
                vehicles = vehicles.Take(20),
            }),
            $"{vehicles.Count} araç");
    }
}

/// <summary>Operasyon özeti — tek çağrıda genel durum.</summary>
public sealed class OperationsOverviewCapability(IApplicationDbContext db, IDateTime dateTime) : IAiCapability
{
    public string Name => "operations.overview";
    public AiCapabilityKind Kind => AiCapabilityKind.Context;
    public string Description =>
        "Operasyonun genel özeti: aktif sipariş, müsait sürücü, araç, filo ve açık arıza sayıları.";
    public string RequiredPermission => Permissions.FleetOpsViewAnalytics;
    public string? ArgumentsSchema => null;

    public async Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var activeOrders = await db.Orders.AsNoTracking()
            .CountAsync(o => o.Status != "completed" && o.Status != "canceled", cancellationToken);
        var unassigned = await db.Orders.AsNoTracking()
            .CountAsync(o => o.Status == "created" && o.DriverAssignedId == null, cancellationToken);
        var onlineSince = dateTime.Now - Rota.Domain.Entities.Driver.OnlineWindow;
        var availableDrivers = await db.Drivers.AsNoTracking()
            .CountAsync(
                d => d.Status == "available" && d.LastSeenAt != null && d.LastSeenAt >= onlineSince,
                cancellationToken);
        var vehicles = await db.Vehicles.AsNoTracking().CountAsync(cancellationToken);
        var openIssues = await db.Issues.AsNoTracking()
            .CountAsync(i => i.Status != "resolved", cancellationToken);

        return AiCapabilityResult.Ok(
            CapabilityJson.Serialize(new { activeOrders, unassignedOrders = unassigned, availableDrivers, vehicles, openIssues }),
            $"{activeOrders} aktif sipariş, {availableDrivers} müsait sürücü");
    }
}

/// <summary>Mali özet — gelir, tahsil edilecek alacak ve fatura durumu.</summary>
public sealed class FinanceSummaryCapability(IApplicationDbContext db) : IAiCapability
{
    public string Name => "finance.summary";
    public AiCapabilityKind Kind => AiCapabilityKind.Context;
    public string Description =>
        "Mali özet: toplam gelir, tahsil edilmemiş alacak, vadesi geçen fatura sayısı ve fatura durum dağılımı. Tutarlar kuruş.";
    public string RequiredPermission => Permissions.LedgerViewReport;
    public string? ArgumentsSchema => null;

    public async Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var invoices = await db.LedgerInvoices.AsNoTracking()
            .Select(i => new { i.Status, i.Total, i.Balance })
            .ToListAsync(cancellationToken);

        // Gelir hesabının (600) bakiyesi tahakkuk etmiş satış gelirini verir.
        var revenue = await db.LedgerAccounts.AsNoTracking()
            .Where(a => a.Code == ChartOfAccounts.DomesticSales)
            .Select(a => (long?)a.Balance)
            .FirstOrDefaultAsync(cancellationToken) ?? 0;

        var outstanding = invoices
            .Where(i => i.Status != InvoiceStatus.Draft && i.Status != InvoiceStatus.Canceled)
            .Sum(i => i.Balance);

        return AiCapabilityResult.Ok(
            CapabilityJson.Serialize(new
            {
                revenueKurus = revenue,
                outstandingKurus = outstanding,
                overdueCount = invoices.Count(i => i.Status == InvoiceStatus.Overdue),
                invoiceCount = invoices.Count,
                byStatus = invoices.GroupBy(i => i.Status).Select(g => new { status = g.Key.ToString(), count = g.Count() }),
            }),
            $"Gelir {revenue / 100m:N2} ₺, alacak {outstanding / 100m:N2} ₺");
    }
}

/// <summary>Yetenek argümanlarını güvenle okumak için küçük yardımcı.</summary>
internal sealed class CapabilityArguments
{
    private readonly JsonElement? _root;

    private CapabilityArguments(JsonElement? root) => _root = root;

    public static CapabilityArguments Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new CapabilityArguments(null);

        try
        {
            // Belge yaşam süresini uzatmak için klonlanır; JsonDocument dispose sonrası erişilemez.
            using var doc = JsonDocument.Parse(json);
            return new CapabilityArguments(doc.RootElement.Clone());
        }
        catch (JsonException)
        {
            return new CapabilityArguments(null);
        }
    }

    public string? GetString(string name) =>
        _root is { } root && root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public int? GetInt(string name)
    {
        if (_root is not { } root || root.ValueKind != JsonValueKind.Object) return null;
        if (!root.TryGetProperty(name, out var value)) return null;

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null,
        };
    }

    public Guid? GetGuid(string name) =>
        Guid.TryParse(GetString(name), out var id) ? id : null;

    public IReadOnlyList<Guid> GetGuidArray(string name)
    {
        if (_root is not { } root || root.ValueKind != JsonValueKind.Object) return [];
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array) return [];

        return value.EnumerateArray()
            .Select(e => Guid.TryParse(e.GetString(), out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .ToList();
    }
}
