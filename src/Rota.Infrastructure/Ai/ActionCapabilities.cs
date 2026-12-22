using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;

namespace Rota.Infrastructure.Ai;

/// <summary>
/// Siparişe sürücü (ve varsa aracı) atar. <b>Model bunu kendi başına yürütemez</b> — önce
/// <see cref="PreviewAsync"/> ile ne olacağı kullanıcıya gösterilir, onay verilirse
/// <see cref="ApplyAsync"/> çalışır.
/// </summary>
public sealed class AssignOrderCapability(IApplicationDbContext db, IDateTime dateTime) : IAiActionCapability
{
    public string Name => "order.assign";
    public AiCapabilityKind Kind => AiCapabilityKind.Action;
    public string Description =>
        "Bir veya birden çok siparişe sürücü atar. Argümanlar: {\"orderIds\":[\"guid\"],\"driverId\":\"guid\"}.";
    public string RequiredPermission => Permissions.FleetOpsAssignOrder;
    public string? ArgumentsSchema =>
        """{"type":"object","required":["orderIds","driverId"],"properties":{"orderIds":{"type":"array","items":{"type":"string"}},"driverId":{"type":"string"}}}""";

    public async Task<AiActionPreview> PreviewAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var (orders, driver, error) = await ResolveAsync(argumentsJson, cancellationToken);
        if (error is not null) return new AiActionPreview(false, error, error);

        var names = string.Join(", ", orders!.Select(o => o.PublicId));

        // Telefonu kapalıysa onaylayan kişi bunu bilmeli: atama yapılır ama sürücü işi
        // uygulamayı açana kadar görmez.
        var offline = driver!.Online ? "" : " Uyarı: sürücünün uygulaması şu anda kapalı.";

        return new AiActionPreview(true,
            $"{orders.Count} sipariş ({names}) → sürücü {driver.Name} adlı kişiye atanacak.{offline}");
    }

    public async Task<AiCapabilityResult> ApplyAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var (orderRefs, driver, error) = await ResolveAsync(argumentsJson, cancellationToken);
        if (error is not null) return AiCapabilityResult.Failure(error);

        var ids = orderRefs!.Select(o => o.Id).ToList();
        var orders = await db.Orders.Where(o => ids.Contains(o.Id)).ToListAsync(cancellationToken);

        foreach (var order in orders)
        {
            order.Assign(driver!.Id, driver.VehicleId);
            if (order.Status == "created") order.Dispatch(dateTime.Now);
        }

        // Sürücünün mevcut işi ilk siparişe bağlanır — dispatch ekranıyla tutarlı kalsın diye.
        var tracked = await db.Drivers.FirstOrDefaultAsync(d => d.Id == driver!.Id, cancellationToken);
        tracked?.AssignToJob(orders.FirstOrDefault()?.Id);

        await db.SaveChangesAsync(cancellationToken);

        return AiCapabilityResult.Ok(
            CapabilityJson.Serialize(new
            {
                assigned = orders.Count,
                driver = driver!.Name,
                orders = orders.Select(o => new { o.PublicId, o.Status }),
            }),
            $"{orders.Count} sipariş {driver.Name} adlı sürücüye atandı.");
    }

    public Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default) =>
        ApplyAsync(argumentsJson, cancellationToken);

    private async Task<(List<OrderRef>? Orders, DriverRef? Driver, string? Error)> ResolveAsync(
        string? argumentsJson, CancellationToken cancellationToken)
    {
        var args = CapabilityArguments.Parse(argumentsJson);
        var orderIds = args.GetGuidArray("orderIds");
        var driverId = args.GetGuid("driverId");

        if (orderIds.Count == 0) return (null, null, "Atanacak sipariş belirtilmedi.");
        if (driverId is null) return (null, null, "Sürücü belirtilmedi.");

        // Çevrimiçilik LastSeenAt'ten türetiliyor; saklanan Online bayrağı yalnızca seed
        // tarafından yazılıyordu ve gerçek bir sürücü onu hiç geçemezdi.
        var onlineSince = dateTime.Now - Rota.Domain.Entities.Driver.OnlineWindow;

        var driver = await db.Drivers.AsNoTracking()
            .Where(d => d.Id == driverId)
            .Select(d => new DriverRef(
                d.Id, d.Name, d.VehicleId, d.Status,
                d.LastSeenAt != null && d.LastSeenAt >= onlineSince))
            .FirstOrDefaultAsync(cancellationToken);

        if (driver is null) return (null, null, "Sürücü bulunamadı.");

        // Ölçüt yalnızca müsaitlik — FindClosestDrivers ile aynı. Çevrimdışıyken de reddetseydi,
        // aynı sürücü Dispatch ekranından atanabilir ama asistandan atanamaz olurdu. Telefonun
        // kapalı olması önizlemede yazılıyor (bkz. PreviewAsync): eylem zaten insan onayından
        // geçiyor, kararı veren o.
        if (driver.Status != "available")
            return (null, null, $"{driver.Name} şu anda müsait değil ({driver.Status}).");

        var orders = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => new OrderRef(o.Id, o.PublicId, o.Status))
            .ToListAsync(cancellationToken);

        if (orders.Count == 0) return (null, null, "Sipariş bulunamadı.");

        // Tamamlanmış/iptal siparişe atama yapılamaz — model yanlış öneri getirirse burada durur.
        var closed = orders.Where(o => o.Status is "completed" or "canceled").ToList();
        if (closed.Count > 0)
            return (null, null, $"Kapanmış sipariş atanamaz: {string.Join(", ", closed.Select(o => o.PublicId))}.");

        return (orders, driver, null);
    }

    private sealed record OrderRef(Guid Id, string PublicId, string Status);
    private sealed record DriverRef(Guid Id, string Name, Guid? VehicleId, string Status, bool Online);
}

/// <summary>Siparişi iptal eder (onay gerektirir).</summary>
public sealed class CancelOrderCapability(IApplicationDbContext db) : IAiActionCapability
{
    public string Name => "order.cancel";
    public AiCapabilityKind Kind => AiCapabilityKind.Action;
    public string Description => "Bir siparişi iptal eder. Argümanlar: {\"orderId\":\"guid\",\"reason\":\"metin\"}.";
    public string RequiredPermission => Permissions.FleetOpsCancelOrder;
    public string? ArgumentsSchema =>
        """{"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"},"reason":{"type":"string"}}}""";

    public async Task<AiActionPreview> PreviewAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var args = CapabilityArguments.Parse(argumentsJson);
        if (args.GetGuid("orderId") is not { } orderId) return new AiActionPreview(false, "Sipariş belirtilmedi.", "Sipariş belirtilmedi.");

        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.PublicId, o.Status })
            .FirstOrDefaultAsync(cancellationToken);

        if (order is null) return new AiActionPreview(false, "Sipariş bulunamadı.", "Sipariş bulunamadı.");
        if (order.Status is "completed" or "canceled")
            return new AiActionPreview(false, $"{order.PublicId} zaten {order.Status} durumunda.",
                "Kapanmış sipariş iptal edilemez.");

        return new AiActionPreview(true, $"{order.PublicId} numaralı sipariş iptal edilecek.");
    }

    public async Task<AiCapabilityResult> ApplyAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var args = CapabilityArguments.Parse(argumentsJson);
        if (args.GetGuid("orderId") is not { } orderId) return AiCapabilityResult.Failure("Sipariş belirtilmedi.");

        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return AiCapabilityResult.Failure("Sipariş bulunamadı.");
        if (order.Status is "completed" or "canceled")
            return AiCapabilityResult.Failure("Kapanmış sipariş iptal edilemez.");

        order.Cancel();
        await db.SaveChangesAsync(cancellationToken);

        return AiCapabilityResult.Ok(
            CapabilityJson.Serialize(new { order.PublicId, status = order.Status }),
            $"{order.PublicId} iptal edildi.");
    }

    public Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default) =>
        ApplyAsync(argumentsJson, cancellationToken);
}

/// <summary>Siparişten taslak fatura üretir (onay gerektirir).</summary>
public sealed class CreateInvoiceFromOrderCapability(IApplicationDbContext db, IInvoiceService invoices) : IAiActionCapability
{
    public string Name => "invoice.create_from_order";
    public AiCapabilityKind Kind => AiCapabilityKind.Action;
    public string Description =>
        "Bir siparişten taslak fatura üretir. Argümanlar: {\"orderId\":\"guid\"}.";
    public string RequiredPermission => Permissions.LedgerCreateInvoice;
    public string? ArgumentsSchema =>
        """{"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}}}""";

    public async Task<AiActionPreview> PreviewAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var args = CapabilityArguments.Parse(argumentsJson);
        if (args.GetGuid("orderId") is not { } orderId) return new AiActionPreview(false, "Sipariş belirtilmedi.", "Sipariş belirtilmedi.");

        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.PublicId })
            .FirstOrDefaultAsync(cancellationToken);

        if (order is null) return new AiActionPreview(false, "Sipariş bulunamadı.", "Sipariş bulunamadı.");

        var existing = await db.LedgerInvoices.AsNoTracking()
            .AnyAsync(i => i.OrderId == orderId, cancellationToken);

        return new AiActionPreview(true, existing
            ? $"{order.PublicId} için zaten fatura var; mevcut taslak döndürülecek."
            : $"{order.PublicId} siparişinden taslak fatura oluşturulacak.");
    }

    public async Task<AiCapabilityResult> ApplyAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var args = CapabilityArguments.Parse(argumentsJson);
        if (args.GetGuid("orderId") is not { } orderId) return AiCapabilityResult.Failure("Sipariş belirtilmedi.");

        var invoice = await invoices.CreateFromOrderAsync(orderId, cancellationToken);
        if (invoice is null) return AiCapabilityResult.Failure("Siparişten faturalanacak kalem bulunamadı.");

        return AiCapabilityResult.Ok(
            CapabilityJson.Serialize(new { invoice.Number, invoice.Total, invoice.Status }),
            $"{invoice.Number} numaralı taslak fatura oluşturuldu.");
    }

    public Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default) =>
        ApplyAsync(argumentsJson, cancellationToken);
}

/// <summary>
/// Kayıtlı yetenekleri tutar ve izin kapsamına göre süzer. Süzme <b>kod tarafında</b> yapılır —
/// modelin görmediği yeteneği çağırması da, izinsiz verinin prompt'a sızması da mümkün değildir.
/// </summary>
public sealed class AiCapabilityRegistry(IEnumerable<IAiCapability> capabilities) : IAiCapabilityRegistry
{
    private readonly Dictionary<string, IAiCapability> _byName =
        capabilities.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<IAiCapability> All => _byName.Values.ToList();

    public IAiCapability? Find(string name) =>
        !string.IsNullOrWhiteSpace(name) && _byName.TryGetValue(name, out var capability) ? capability : null;

    public IReadOnlyList<IAiCapability> AvailableFor(IEnumerable<string> permissions, AiCapabilityKind? kind = null)
    {
        // Eşleştirici büyük/küçük harfe duyarsız bir küme bekler (joker desenler burada çözülür).
        var granted = permissions.ToHashSet(StringComparer.OrdinalIgnoreCase);

        return _byName.Values
            .Where(c => kind is null || c.Kind == kind)
            .Where(c => PermissionMatcher.IsGranted(granted, c.RequiredPermission))
            .OrderBy(c => c.Name)
            .ToList();
    }
}
