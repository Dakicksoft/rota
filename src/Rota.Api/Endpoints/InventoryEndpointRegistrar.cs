using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Inventory;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Depo ve stok uçları. Hareketler muhasebe kaydı doğurduğu için yazma yetkisiyle
/// korunur.
/// </summary>
public sealed class InventoryEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/inventory").WithTags("inventory").RequireAuthorization();

        group.MapGet("/", async (ISender sender, Guid? warehouseId = null, bool reorderOnly = false) =>
                TypedResults.Ok(await sender.Send(new GetInventoryQuery(warehouseId, reorderOnly))))
            .RequireAuthorization(Permissions.InventoryListStock)
            .Produces<InventoryOverviewDto>()
            .WithSummary("Mevcut stok ve depo dağılımı");

        group.MapGet("/warehouses", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetWarehousesQuery())))
            .RequireAuthorization(Permissions.InventoryListStock)
            .Produces<IReadOnlyList<WarehouseDto>>()
            .WithSummary("Depolar");

        group.MapGet("/items/{id:guid}/movements", async (
                Guid id, ISender sender, DateOnly? from = null, DateOnly? to = null) =>
                TypedResults.Ok(await sender.Send(new GetStockMovementsQuery(id, from, to))))
            .RequireAuthorization(Permissions.InventoryListStock)
            .Produces<IReadOnlyList<StockMovementDto>>()
            .WithSummary("Bir kalemin hareket geçmişi");

        group.MapPost("/warehouses", async (WarehouseBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new CreateWarehouseCommand(
                    body.Code, body.Name, body.ParentId)) }))
            .RequireAuthorization(Permissions.InventoryManageCatalog)
            .WithSummary("Depo tanımla");

        group.MapPut("/warehouses/{id:guid}", async (Guid id, WarehouseUpdateBody body, ISender sender) =>
                await sender.Send(new UpdateWarehouseCommand(id, body.Name, body.PlaceId, body.Notes))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.InventoryManageCatalog)
            .WithSummary("Depoyu düzenle")
            .WithDescription("Kod değiştirilemez: hareket geçmişi ve etiketler ona göre okunuyor.");

        group.MapPost("/warehouses/{id:guid}/active", async (Guid id, ActiveBody body, ISender sender) =>
                await sender.Send(new SetWarehouseActiveCommand(id, body.Active))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.InventoryManageCatalog)
            .WithSummary("Depoyu pasife al / geri aç");

        group.MapDelete("/warehouses/{id:guid}", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new DeleteWarehouseCommand(id));
                if (!result.Found) return Results.NotFound();
                return result.Done ? Results.NoContent() : Results.Conflict(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.InventoryManageCatalog)
            .WithSummary("Depoyu sil")
            .WithDescription("İçinde mal ya da alt bölme varsa 409 döner.");

        group.MapPost("/items", async (ItemBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new CreateStockItemCommand(
                    body.Code, body.Name, body.Category, body.Unit, body.ReorderLevel,
                    body.PreferredVendorId, body.Barcode)) }))
            .RequireAuthorization(Permissions.InventoryManageCatalog)
            .WithSummary("Stok kartı aç");

        group.MapPut("/items/{id:guid}", async (Guid id, ItemUpdateBody body, ISender sender) =>
                await sender.Send(new UpdateStockItemCommand(
                        id, body.Name, body.Unit, body.ReorderLevel, body.PreferredVendorId))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.InventoryManageCatalog)
            .WithSummary("Stok kartını düzenle")
            .WithDescription("Kod ve kategori değiştirilemez: ikisi de muhasebe hesabını belirliyor.");

        group.MapPost("/items/{id:guid}/active", async (Guid id, ActiveBody body, ISender sender) =>
                await sender.Send(new SetStockItemActiveCommand(id, body.Active))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.InventoryManageCatalog)
            .WithSummary("Stok kartını pasife al / geri aç");

        group.MapDelete("/items/{id:guid}", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new DeleteStockItemCommand(id));
                if (!result.Found) return Results.NotFound();
                return result.Done ? Results.NoContent() : Results.Conflict(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.InventoryManageCatalog)
            .WithSummary("Stok kartını sil")
            .WithDescription("Bakiyesi sıfır değilse 409 döner.");

        foreach (var action in new[] { "receive", "issue", "transfer", "count" })
        {
            var name = action;

            group.MapPost($"/{name}", async (MoveBody body, ISender sender) =>
                {
                    var result = await sender.Send(new StockMoveCommand(
                        name, body.StockItemId, body.WarehouseId, body.Quantity,
                        body.UnitCost, body.ToWarehouseId, body.Date, body.Notes));

                    return result.Success
                        ? Results.NoContent()
                        : Results.BadRequest(new { error = result.Error });
                })
                .RequireAuthorization(Permissions.InventoryManageStock)
                .WithSummary(name switch
                {
                    "receive" => "Depoya giriş (miktar binde: 1000 = 1 birim)",
                    "issue" => "Depodan çıkış",
                    "transfer" => "Depolar arası transfer",
                    _ => "Sayım sonucunu işle",
                });
        }
    }

    public sealed record WarehouseBody(string Code, string Name, Guid? ParentId = null);

    /// <summary>Kimlik yoldan geliyor; kod düzenlenemediği için gövdede de yok.</summary>
    public sealed record WarehouseUpdateBody(string Name, Guid? PlaceId = null, string? Notes = null);

    public sealed record ItemUpdateBody(
        string Name, string Unit = "adet", long? ReorderLevel = null, Guid? PreferredVendorId = null);

    public sealed record ActiveBody(bool Active);

    public sealed record ItemBody(
        string Code, string Name, StockCategory Category, string Unit = "adet",
        long? ReorderLevel = null, Guid? PreferredVendorId = null, string? Barcode = null);

    public sealed record MoveBody(
        Guid StockItemId, Guid WarehouseId, long Quantity, long UnitCost = 0,
        Guid? ToWarehouseId = null, DateOnly? Date = null, string? Notes = null);
}
