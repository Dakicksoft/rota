using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Application.Common.Security;
using Rota.Application.Features.LoadPlans;
using Rota.Domain.Entities;
using Rota.Domain.Packing;
using Rota.Infrastructure.EInvoice;

namespace Rota.Api.Endpoints;

/// <summary>
/// Yükleme planının PDF çıktısı.
///
/// <para><b>Görseller neden istemciden geliyor:</b> yerleşim üç boyutlu ve tarayıcıda
/// WebGL ile çiziliyor. Aynı sahneyi sunucuda yeniden üretmek ikinci bir render motoru
/// (ve sunucuda GPU) demek olurdu; kullanıcının ekranda gördüğü görüntünün kâğıda
/// birebir gitmesi de bu yolla garanti oluyor.</para>
///
/// <para>Plan verisi ise <b>istemciden alınmıyor</b>, kayıttan okunuyor: doluluk, aks
/// yükü ve kalem listesi belgenin taşıdığı iddialardır ve tarayıcıdan gelen bir sayıya
/// güvenilemez.</para>
/// </summary>
public sealed class LoadPlanPdfEndpointRegistrar : IEndpointRegistrar
{
    /// <summary>Tek görüntü için üst sınır. Beş açı × 3 MB, istek gövdesi için fazlasıyla yeterli.</summary>
    private const int MaxImageBytes = 3 * 1024 * 1024;

    /// <summary>Adım görüntüsü üst sınırı; fazlası görüntüsüz (yalnız tarifle) basılır.</summary>
    private const int MaxStepImages = 60;

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/load-plans").WithTags("load-plans").RequireAuthorization();

        group.MapPost("/{id:guid}/pdf", async (
                Guid id, LoadPlanPdfBody body, IApplicationDbContext db,
                IDocumentPdfService pdf, IOptions<EInvoiceSettings> company,
                CancellationToken ct) =>
            {
                var plan = await db.LoadPlans.AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == id, ct);

                if (plan is null) return Results.NotFound();

                var items = await db.LoadPlanItems.AsNoTracking()
                    .Where(i => i.LoadPlanId == id && !i.IsOnRamp)
                    .OrderBy(i => i.PackingSequence)
                    .ToListAsync(ct);

                var vehicle = await db.Vehicles.AsNoTracking()
                    .Where(v => v.Id == plan.VehicleId)
                    .Select(v => new { v.PlateNumber, v.Make, v.Model })
                    .FirstOrDefaultAsync(ct);

                // Kalemin hangi siparişe ait olduğu yükleyicinin en çok sorduğu şey.
                var orderIds = items.Where(i => i.OrderId != null)
                    .Select(i => i.OrderId!.Value).Distinct().ToList();

                var orders = await db.Orders.AsNoTracking()
                    .Where(o => orderIds.Contains(o.Id))
                    .ToDictionaryAsync(o => o.Id, o => o.PublicId, ct);

                var views = Decode(body.Views);
                if (views is null)
                    return Results.BadRequest(new { error = "Görüntü çözülemedi ya da boyutu aşıyor." });

                // Gövdede iş emri yoksa planla saklanan alanlar basılır.
                var workOrder = (body.WorkOrder ?? plan.WorkOrder ?? new LoadPlanWorkOrder()).Normalized();
                if (!workOrder.FitsLimits())
                    return Results.BadRequest(new { error = "İş emri alanlarından biri çok uzun." });

                var placed = items.Select(LoadPlanMapper.ToPlaced).ToList();

                // Adımlar kayıttan hesaplanır; istemciden yalnız adım görüntüleri gelir.
                List<LoadPlanStepPage>? stepPages = null;
                if (body.IncludeSteps)
                {
                    var images = new Dictionary<int, byte[]>();
                    foreach (var shot in (body.StepImages ?? []).Take(MaxStepImages))
                    {
                        if (DecodeImage(shot.DataUrl) is not { } bytes)
                            return Results.BadRequest(new { error = "Adım görüntüsü çözülemedi ya da boyutu aşıyor." });
                        images[shot.Number] = bytes;
                    }

                    stepPages = LoadingSteps.Build(plan.Bay, placed)
                        .Select(s => new LoadPlanStepPage(s, images.GetValueOrDefault(s.Number)))
                        .ToList();
                }

                var document = new LoadPlanDocument(
                    Issuer(company.Value),
                    plan.Name, plan.PublicId,
                    vehicle is null ? "—" : $"{vehicle.PlateNumber} · {vehicle.Make} {vehicle.Model}".Trim(),
                    SourceLabel(plan), plan.Created,
                    plan.BayLengthMm, plan.BayWidthMm, plan.BayHeightMm, plan.MaxPayloadKg,
                    plan.VolumeUtilizationPercent, plan.WeightUtilizationPercent, plan.TotalWeightKg,
                    plan.IsAxleBalanceValid, plan.FrontAxleLoadKg, plan.RearAxleLoadKg,
                    plan.LateralOffsetPercent, plan.LongitudinalPositionPercent,
                    plan.UnplacedCount, plan.UnplacedItems,
                    views, BuildRows(items, orders, plan.UnplacedItems),
                    PlacementRules.ComputeFloorMetrics(plan.Bay, placed, plan.DeckHeightMm),
                    workOrder.IsEmpty ? null : workOrder,
                    stepPages,
                    LoadPlanMapper.AxlesOf(plan, placed),
                    body.IncludePallets ? PalletSheets(plan, items, orders) : null);

                return Results.File(
                    pdf.RenderLoadPlan(document), "application/pdf",
                    $"yukleme-plani-{plan.PublicId}.pdf");
            })
            .RequireAuthorization(Permissions.FleetOpsListLoadPlan)
            .WithSummary("Yükleme planı çıktısı (PDF)")
            .WithDescription(
                "Gövde, 3B görüntüleyiciden alınmış açı görüntülerini taşır (PNG, base64 veri "
                + "adresi). Plan verisi kayıttan okunur.");
    }

    /// <summary>
    /// Yükleme listesi: önce yerleştirilen kalemler paketleme sırasıyla, sonra kasaya
    /// sığmayanlar.
    ///
    /// <para><b>Sığmayanlar neden listede:</b> yalnız yerleştirilen kalemler
    /// <c>LoadPlanItem</c> olarak kaydediliyor; sığmayanlar planın JSON alanında duruyor.
    /// Yalnız tabloyu yazsaydık kâğıtta hiç görünmezlerdi ve depo, gönderilmesi gereken
    /// bir kalemi eksik bırakırdı. Sığmayanın ölçüsü saklanmadığı için satırda yalnız adı
    /// ve nedeni yer alır.</para>
    /// </summary>
    private static List<LoadPlanRow> BuildRows(
        List<LoadPlanItem> items, Dictionary<Guid, string> orders, string? unplacedJson)
    {
        var rows = items.Select(i => new LoadPlanRow(
            i.PackingSequence + 1, i.Label, i.Sku,
            i.OrderId is { } orderId ? orders.GetValueOrDefault(orderId) : null,
            i.LengthMm, i.WidthMm, i.HeightMm, i.WeightKg, Placed: true)).ToList();

        if (string.IsNullOrWhiteSpace(unplacedJson)) return rows;

        try
        {
            var unplaced = System.Text.Json.JsonSerializer.Deserialize<List<UnplacedRow>>(
                unplacedJson,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            rows.AddRange((unplaced ?? []).Select((u, index) => new LoadPlanRow(
                rows.Count + index + 1, u.Label, null, u.Reason, 0, 0, 0, 0, Placed: false)));
        }
        catch (System.Text.Json.JsonException)
        {
            // Bozuk JSON belgeyi düşürmemeli: yerleşen kalemlerin listesi yine de değerli.
        }

        return rows;
    }

    /// <summary>Paletler kayıttan gelir; araca girmeyenler de basılır ki depoda kalan belli olsun.</summary>
    private static List<LoadPlanPalletSheet>? PalletSheets(
        LoadPlan plan, List<LoadPlanItem> items, Dictionary<Guid, string> orders)
    {
        var sequences = items.Where(i => i.PalletNumber is not null)
            .ToDictionary(i => i.PalletNumber!.Value, i => i.PackingSequence + 1);

        return plan.Pallets?.Select(p => new LoadPlanPalletSheet(
            p, sequences.TryGetValue(p.Number, out var sequence) ? sequence : null,
            p.OrderId is { } order ? orders.GetValueOrDefault(order) : null)).ToList();
    }

    private sealed record UnplacedRow(string Label, string Reason);

    /// <summary>
    /// Veri adreslerini çözer. Bozuk ya da aşırı büyük tek bir görüntüde tamamı reddedilir:
    /// yarısı eksik bir yükleme talimatı, hiç olmayandan tehlikelidir.
    /// </summary>
    private static List<LoadPlanView>? Decode(List<ViewBody>? views)
    {
        if (views is null || views.Count == 0) return [];

        var decoded = new List<LoadPlanView>(views.Count);

        foreach (var view in views)
        {
            if (DecodeImage(view.DataUrl) is not { } bytes) return null;
            decoded.Add(new LoadPlanView(view.Label, bytes));
        }

        return decoded;
    }

    private static byte[]? DecodeImage(string? dataUrl)
    {
        if (string.IsNullOrWhiteSpace(dataUrl)) return null;

        var payload = dataUrl;
        var comma = payload.IndexOf(',');
        if (comma >= 0) payload = payload[(comma + 1)..];

        byte[] bytes;
        try { bytes = Convert.FromBase64String(payload); }
        catch (FormatException) { return null; }

        return bytes.Length == 0 || bytes.Length > MaxImageBytes ? null : bytes;
    }

    private static string? SourceLabel(LoadPlan plan) => plan.Source switch
    {
        LoadPlanSource.Order => "Sipariş",
        LoadPlanSource.Manifest => "Sefer planı",
        LoadPlanSource.Manual => "Serbest planlama",
        _ => null,
    };

    private static DocumentIssuer Issuer(EInvoiceSettings settings) => new(
        string.IsNullOrWhiteSpace(settings.Title) ? "—" : settings.Title,
        settings.Vkn, settings.TaxOffice,
        string.Join(" ", new[] { settings.Street, settings.District, settings.City }
            .Where(part => !string.IsNullOrWhiteSpace(part))));

    public sealed record ViewBody(string Label, string DataUrl);

    public sealed record StepImageBody(int Number, string DataUrl);

    /// <summary>Yükleme planı PDF isteğinin gövdesi.</summary>
    /// <param name="IncludeSteps">Adım sayfaları basılsın mı; görüntüler <paramref name="StepImages"/>'tan.</param>
    public sealed record LoadPlanPdfBody(
        List<ViewBody>? Views, LoadPlanWorkOrder? WorkOrder = null,
        bool IncludeSteps = false, List<StepImageBody>? StepImages = null, bool IncludePallets = false);
}
