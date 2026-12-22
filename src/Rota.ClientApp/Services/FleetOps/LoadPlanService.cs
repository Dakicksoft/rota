using System.Net;
using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

public sealed record LoadPlanDto(
    Guid Id, string PublicId, string Name, Guid VehicleId, string Source, Guid? SourceId,
    int BayLengthMm, int BayWidthMm, int BayHeightMm, int MaxPayloadKg,
    double VolumeUtilizationPercent, double WeightUtilizationPercent, double TotalWeightKg,
    bool IsAxleBalanceValid, double FrontAxleLoadKg, double RearAxleLoadKg,
    int UnplacedCount, string? UnplacedItems,
    double? CentreOfGravityXMm, double? CentreOfGravityYMm, double? CentreOfGravityZMm,
    double? LateralOffsetPercent, double? LongitudinalPositionPercent,
    DateTime? Created,
    int? MaxFrontAxleLoadKg = null, int? MaxRearAxleLoadKg = null, string? BodyType = null,
    PackingOptionsDto? Options = null, DateTime? LoadingCompletedAt = null,
    Guid? SplitGroupId = null, int? SplitIndex = null, int? SplitCount = null);

/// <summary>
/// Planlama seçenekleri. <c>Mode</c>: Route (durak sırası) | OrderBlocks (sipariş blokları) |
/// MaxFill (en yüksek doluluk). <c>RouteStrictness</c>: Strict | Soft.
/// <c>SearchDepth</c>: Fast | Balanced | Deep.
/// </summary>
public sealed record PackingOptionsDto(
    double MinSupportRatio = 0.9, int GapMm = 0, string Mode = "Route", string RouteStrictness = "Strict",
    string SearchDepth = "Balanced")
{
    public bool IsDefault => this == new PackingOptionsDto();

    /// <summary>Sipariş ve sefer uçları seçenekleri sorgu dizesinden alır.</summary>
    public string ToQuery() => System.FormattableString.Invariant(
        $"&minSupportRatio={MinSupportRatio}&gapMm={GapMm}&mode={Mode}&strictness={RouteStrictness}&depth={SearchDepth}");
}

public sealed record LoadPlanItemDto(
    Guid Id, Guid? ParcelId, Guid? OrderId, string Label, string? Sku,
    int X, int Y, int Z, int LengthMm, int WidthMm, int HeightMm,
    double WeightKg, int PackingSequence,
    string StackingRule = "Stackable", double? MaxStackWeightOnTopKg = null, int? DeliverySequence = null,
    string AllowedRotations = "RotateXY", DateTime? LoadedAt = null, string? LoadedByName = null,
    bool IsPinned = false, bool IsOnRamp = false, int? PalletNumber = null)
{
    public bool IsLoaded => LoadedAt is not null;

    /// <summary>Geri alma için bu kalemin tam yerleşim durumu.</summary>
    public ItemLayout ToLayout() =>
        new(Id, X, Y, Z, LengthMm, WidthMm, HeightMm, IsOnRamp, IsPinned, PackingSequence);
}

/// <summary>Bir kalemin yerleşim anlık görüntüsü (geri al).</summary>
public sealed record ItemLayout(
    Guid ItemId, int X, int Y, int Z, int LengthMm, int WidthMm, int HeightMm,
    bool IsOnRamp, bool IsPinned, int PackingSequence);

/// <summary>Elle düzenleme sonucu; başarısızsa plan değişmemiştir.</summary>
public sealed record LoadPlanEditResult(
    bool Success, List<string> Errors, List<string> Warnings, LoadPlanDetailDto? Plan);

/// <summary>Elle taşıma/döndürme isteği — konum ve (döndürmede değişen) yönlendirilmiş ölçüler, mm.</summary>
public sealed record PlacementUpdate(int X, int Y, int Z, int LengthMm, int WidthMm, int HeightMm);

/// <summary>
/// Elle taşıma yanıtı. Reddedildiğinde <see cref="Errors"/> nedenleri sayar; kabulde
/// <see cref="Plan"/> yeniden hesaplanmış istatistiklerle güncel plan detayını taşır.
/// </summary>
public sealed record PlacementUpdateResult(
    bool Success, List<string> Errors, List<string> Warnings, LoadPlanDetailDto? Plan);

public sealed record LoadPlanDetailDto(
    LoadPlanDto Plan, IReadOnlyList<LoadPlanItemDto> Items, FloorMetricsDto? Floor = null,
    int BlockedDeliveryCount = 0, int TipRiskCount = 0, List<LoadingStepDto>? Steps = null,
    AxleReportDto? Axles = null, AxleProfileDto? AxleProfile = null, List<PalletLoadDto>? Pallets = null);

/// <summary>Plana alınacak sefer siparişi ve bu plandaki teslim sırası.</summary>
public sealed record ManifestOrderChoice(Guid OrderId, int DeliverySequence);

/// <summary>Seferdeki bir siparişin yükü; <c>Included</c> yalnız ekranda tutulur.</summary>
public sealed record ManifestCargoOrderDto(
    Guid OrderId, string PublicId, string? CustomerName, string? PlaceName, int DeliverySequence,
    int ParcelCount, int MeasuredCount, double WeightKg,
    [property: System.Text.Json.Serialization.JsonIgnore] bool Included = true);

public sealed record PalletTypeDto(
    string Code, string Name, int LengthMm, int WidthMm, int HeightMm, double TareKg, int MaxLoadKg);

/// <summary>Palet üstündeki koli; konum palet yükünün dış köşesinden ve yerden (mm).</summary>
public sealed record PalletItemDto(
    string Label, string? Sku, Guid? OrderId, int? DeliverySequence,
    int X, int Y, int Z, int LengthMm, int WidthMm, int HeightMm, double WeightKg);

/// <summary>Dolu palet; araçtaki kutusu <c>LoadPlanItemDto.PalletNumber</c> ile bağlanır.</summary>
public sealed record PalletLoadDto(
    int Number, PalletTypeDto Type, int LengthMm, int WidthMm, int HeightMm,
    double LoadKg, double GrossKg, double FillPercent, bool CanCarryPallet,
    Guid? OrderId, int? DeliverySequence, List<PalletItemDto> Items);

/// <summary>
/// Paletleme seçenekleri. <c>TypeCode</c>: Auto | Custom | standart kodu. <c>Sharing</c>:
/// ByStop | ByOrder | Mixed.
/// </summary>
public sealed record PalletizingOptionsDto(
    string TypeCode, PalletTypeDto? CustomType, int MaxHeightMm, int? MaxLoadKg, int OverhangMm,
    string Sharing, int StackTiers);

/// <summary>Bir palet tipinin bu yük ve araçla sonucu (palet karşılaştırması).</summary>
public sealed record PalletFitDto(
    string Code, string Name, int LengthMm, int WidthMm,
    int PalletCount, double AverageFillPercent, int LooseCount, int LeftBehindCount,
    double LoadingMetres, double TotalWeightKg, bool IsEstimate, bool Recommended);

/// <summary>Bir yük noktası. <c>Key</c>: front | rear | tractorFront | tractorRear | total.</summary>
public sealed record AxlePointDto(
    string Key, double LoadKg, double GrossKg, int? MaxLoadKg, int? MaxGrossKg, bool IsOver = false);

/// <summary>Bir dingil bölgesine düşen yük.</summary>
public sealed record AxleZoneLoadDto(int FromMm, int ToMm, double LoadKg, int MaxLoadKg, bool IsOver = false);

/// <summary>Gerçek aks geometrisiyle yük dağılımı; kaydırma önerisi yalnız sınır aşılınca dolar.</summary>
public sealed record AxleReportDto(
    List<AxlePointDto> Points, List<AxleZoneLoadDto> Zones, bool IsValid, int? SuggestedShiftMm);

public sealed record AxleZoneDto(int LengthMm, int MaxLoadKg);

public sealed record TractorAxlesDto(
    int WheelbaseMm, int FifthWheelOffsetMm, int FrontTareKg, int RearTareKg, int MaxFrontGrossKg, int MaxRearGrossKg);

/// <summary>Aracın aks geometrisi; konumlar burun duvarından mm.</summary>
public sealed record AxleProfileDto(
    int FrontSupportMm, int RearSupportMm, int FrontTareKg, int RearTareKg,
    int? MaxFrontGrossKg, int? MaxRearGrossKg, int? MaxTotalGrossKg,
    TractorAxlesDto? Tractor, List<AxleZoneDto> Zones);

/// <summary>Aracın aks ayarları; <c>Preset</c> gövde tipinin tipik geometrisi.</summary>
public sealed record VehicleAxlesDto(
    Guid VehicleId, string? BodyType, int BayLengthMm,
    int? MaxFrontAxleLoadKg, int? MaxRearAxleLoadKg, AxleProfileDto? Profile, AxleProfileDto? Preset);

/// <summary>İş emri alanları (diyalogda düzenlenir, planla saklanır).</summary>
public sealed class WorkOrderModel
{
    public string? Reference { get; set; }
    public string? ContainerNumber { get; set; }
    public string? SealNumber { get; set; }
    public DateOnly? LoadingDate { get; set; }
    public string? Materials { get; set; }
    public string? WarehouseResponsible { get; set; }
    public string? ExportResponsible { get; set; }
    public string? Notes { get; set; }
    public string? Plate { get; set; }
    public string? TrailerPlate { get; set; }
    public string? DriverName { get; set; }
    public string? LoadingPlace { get; set; }
    public string? DeliveryPlace { get; set; }
    public string? LoadingCountry { get; set; }
    public string? DeliveryCountry { get; set; }
}

/// <summary>İş emri ve kayıt durumu.</summary>
/// <param name="IsSaved">Alanlar planda kayıtlı mı, yoksa araç ve seferden öneri mi.</param>
public sealed record WorkOrderDto(WorkOrderModel WorkOrder, bool IsSaved);

/// <summary>İş emri diyaloğunun sonucu: alanlar ve PDF seçimleri.</summary>
/// <param name="Print">Yalnız kaydetmek için kapatıldıysa false.</param>
public sealed record LoadPlanPdfRequest(
    WorkOrderModel WorkOrder, bool IncludeSteps = true, bool IncludePallets = true, bool Print = true);

/// <summary>Yükleme adımı: art arda yüklenen aynı kalemler; sıra numaraları birden başlar.</summary>
public sealed record LoadingStepDto(
    int Number, int FirstSequence, int LastSequence, string Label, int Count,
    int? DeliverySequence, string Location);

/// <summary>Taban kullanımı — uzunluklar mm; yük metresi (LDM) ve euro palet yeri.</summary>
public sealed record FloorMetricsDto(
    int LoadLengthMm, int FrontGapMm, int DoorGapMm, double LoadingMetres,
    int PalletPlacesUsed, int PalletPlacesTotal, double FrontHalfWeightPercent = 0,
    int LoadTopMm = 0, int? DeckHeightMm = null, int? LoadTopAboveGroundMm = null,
    int? CentreOfGravityAboveGroundMm = null, bool ExceedsRoadHeight = false);

public sealed record CargoBodyPresetDto(
    string Type, string Name, int LengthMm, int WidthMm, int HeightMm,
    int MaxPayloadKg, int MaxFrontAxleLoadKg, int MaxRearAxleLoadKg, int DeckHeightMm = 0);

/// <summary>Serbest planlayıcı kalemi — ölçüler mm, ağırlık kg.</summary>
public sealed record ManualCargoInput(
    string Label, int LengthMm, int WidthMm, int HeightMm, double WeightKg,
    int Quantity = 1, string? Sku = null,
    string StackingRule = "Stackable", string AllowedRotations = "RotateXY",
    double? MaxStackWeightOnTopKg = null, int? MaxStackCount = null,
    string? Group = null, int? DeliverySequence = null,
    // Dahil/hariç yalnız ekranda: hariç kalemler sunucuya hiç gönderilmez.
    [property: System.Text.Json.Serialization.JsonIgnore] bool Included = true);

/// <summary>Bir aracın ya da kasa şablonunun bu yükle sonucu (araç karşılaştırması).</summary>
public sealed record VehicleFitDto(
    string Name, Guid? VehicleId, string? BodyType,
    int BayLengthMm, int BayWidthMm, int BayHeightMm, int MaxPayloadKg,
    int PlacedCount, int UnplacedCount, double VolumeUtilizationPercent, double WeightUtilizationPercent,
    double LoadingMetres, bool IsAxleBalanceValid, int BlockedDeliveryCount, bool Recommended);

public sealed record VehicleComparisonDto(
    int UnitCount, double TotalWeightKg, List<VehicleFitDto> Fleet, List<VehicleFitDto> Presets);

/// <summary>Excel'den okunan kalemler ve alınamayan satırların nedenleri.</summary>
public sealed record CargoSheetResult(List<ManualCargoInput> Items, List<string> Errors);

/// <summary>Bölünmüş yükün bir aracı.</summary>
public sealed record SplitPlanDto(
    Guid PlanId, int Index, string VehicleName, string? PlateNumber, int ItemCount,
    double VolumeUtilizationPercent, double WeightUtilizationPercent, double TotalWeightKg,
    int UnplacedCount, DateTime? LoadingCompletedAt);

public sealed record SplitLoadResult(List<SplitPlanDto> Plans, int LeftBehindCount);

/// <summary>Araçlara bölme diyaloğunun sonucu; boş araç listesi bütün filo demektir.</summary>
public sealed record SplitLoadChoice(List<Guid> VehicleIds, bool KeepOrdersTogether);

/// <summary>Sığmayan kalem özeti (plan üzerinde jsonb olarak saklanır).</summary>
public sealed record UnplacedSummary(string Label, string Reason);

public sealed class LoadPlanService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<LoadPlanDto>?> GetPlansAsync(
        int page = 1, int pageSize = 20, Guid? vehicleId = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PagedResult<LoadPlanDto>>(
            $"/int/v1/load-plans?page={page}&pageSize={pageSize}"
            + (vehicleId is null ? "" : $"&vehicleId={vehicleId}"), ct);

    public async Task<LoadPlanDetailDto?> GetPlanAsync(Guid id, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<LoadPlanDetailDto>($"/int/v1/load-plans/{id}", ct);

    /// <summary>
    /// Planın PDF çıktısını üretir. Açı görüntüleri istemciden gider — yerleşim tarayıcıda
    /// WebGL ile çiziliyor ve sunucuda yeniden üretmek ikinci bir render motoru demek olurdu.
    /// Plan verisini sunucu kendi kaydından okur.
    /// </summary>
    public async Task<(Stream? Content, string? Error)> DownloadPdfAsync(
        Guid id, IEnumerable<object> views, LoadPlanPdfRequest? request = null,
        IEnumerable<object>? stepImages = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            $"/int/v1/load-plans/{id}/pdf",
            new { views, workOrder = request?.WorkOrder, includeSteps = request?.IncludeSteps ?? false, stepImages,
                includePallets = request?.IncludePallets ?? false }, ct);

        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadAsStreamAsync(ct), null);

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return (null, problem?.GetValueOrDefault("error") ?? "PDF üretilemedi.");
    }

    public async Task<WorkOrderDto?> GetWorkOrderAsync(Guid id, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<WorkOrderDto>($"/int/v1/load-plans/{id}/work-order", ct);

    public async Task<bool> SaveWorkOrderAsync(Guid id, WorkOrderModel workOrder, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/load-plans/{id}/work-order", workOrder, ct)).IsSuccessStatusCode;

    /// <summary>Sipariş veya sefer planına ait en güncel planı getirir; yoksa null.</summary>
    public async Task<LoadPlanDetailDto?> GetPlanForSourceAsync(
        string source, Guid sourceId, CancellationToken ct = default)
    {
        var response = await Http.GetAsync($"/int/v1/load-plans/for-source?source={source}&sourceId={sourceId}", ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<LoadPlanDetailDto>(ct)
            : null;
    }

    public async Task<Guid?> CreateManualAsync(
        Guid vehicleId, string name, IReadOnlyList<ManualCargoInput> items,
        string? notes = null, PackingOptionsDto? options = null, PalletizingOptionsDto? palletizing = null,
        CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/load-plans/manual",
            new { vehicleId, name, items, notes, options, palletizing }, ct);

        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<CreatedResult>(ct))?.Id
            : null;
    }

    /// <summary>Yükü (tam olarak bir kaynak: kalemler, sipariş ya da sefer) bütün araçlarda dener.</summary>
    public async Task<VehicleComparisonDto?> CompareVehiclesAsync(
        IReadOnlyList<ManualCargoInput>? items = null, Guid? orderId = null, Guid? manifestId = null,
        PackingOptionsDto? options = null, PalletizingOptionsDto? palletizing = null,
        IReadOnlyList<ManifestOrderChoice>? orders = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/load-plans/compare-vehicles",
            new { items, orderId, manifestId, options, palletizing, orders }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<VehicleComparisonDto>(ct)
            : null;
    }

    public async Task<List<PalletTypeDto>?> GetPalletTypesAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<PalletTypeDto>>("/int/v1/load-plans/pallet-types", ct);

    /// <summary>Yükü bu araçta bütün palet tipleriyle dener; en iyisi ilk sırada.</summary>
    public async Task<List<PalletFitDto>?> ComparePalletsAsync(
        Guid vehicleId, PalletizingOptionsDto palletizing, IReadOnlyList<ManualCargoInput>? items = null,
        Guid? orderId = null, Guid? manifestId = null, PackingOptionsDto? options = null,
        IReadOnlyList<ManifestOrderChoice>? orders = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/load-plans/compare-pallets",
            new { vehicleId, palletizing, items, orderId, manifestId, options, orders }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<List<PalletFitDto>>(ct)
            : null;
    }

    public async Task<Guid?> CreateFromOrderAsync(
        Guid orderId, Guid vehicleId, PackingOptionsDto? options = null, PalletizingOptionsDto? palletizing = null,
        CancellationToken ct = default)
    {
        var response = await PostOptionalAsync(
            $"/int/v1/load-plans/from-order?orderId={orderId}&vehicleId={vehicleId}" + options?.ToQuery(), palletizing, ct);
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<CreatedResult>(ct))?.Id
            : null;
    }

    public async Task<Stream> DownloadCargoTemplateAsync(CancellationToken ct = default) =>
        await Http.GetStreamAsync("/int/v1/load-plans/cargo-template", ct);

    /// <summary>Excel yük listesini okutur; kaydetmez. <paramref name="unit"/> başlıkta birim yoksa kullanılır.</summary>
    public async Task<(CargoSheetResult? Result, string? Error)> ImportCargoAsync(
        Stream content, string fileName, string unit, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var file = new StreamContent(content);
        form.Add(file, "file", fileName);

        var response = await Http.PostAsync($"/int/v1/load-plans/cargo-import?unit={unit}", form, ct);
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<CargoSheetResult>(ct), null);

        try
        {
            var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
            return (null, problem?.GetValueOrDefault("error") ?? "Dosya okunamadı.");
        }
        catch (System.Text.Json.JsonException) { return (null, "Dosya okunamadı."); }
    }

    /// <summary>Yükü gerektiği kadar araca böler; yerleşen yük yoksa null.</summary>
    public async Task<SplitLoadResult?> SplitAsync(
        SplitLoadChoice choice, string? name = null, IReadOnlyList<ManualCargoInput>? items = null,
        Guid? orderId = null, Guid? manifestId = null, IReadOnlyList<ManifestOrderChoice>? orders = null,
        PackingOptionsDto? options = null, PalletizingOptionsDto? palletizing = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/load-plans/split", new
        {
            name, items, orderId, manifestId, orders, choice.VehicleIds, choice.KeepOrdersTogether, options, palletizing,
        }, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<SplitLoadResult>(ct)
            : null;
    }

    public async Task<List<SplitPlanDto>?> GetSplitPlansAsync(Guid groupId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<SplitPlanDto>>($"/int/v1/load-plans/split/{groupId}", ct);

    /// <summary>Seferdeki siparişlerin yükü, teslim sırasıyla.</summary>
    public async Task<List<ManifestCargoOrderDto>?> GetManifestCargoAsync(Guid manifestId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<ManifestCargoOrderDto>>(
            $"/int/v1/load-plans/manifest-cargo?manifestId={manifestId}", ct);

    public async Task<Guid?> CreateFromManifestAsync(
        Guid manifestId, Guid? vehicleId = null, PackingOptionsDto? options = null,
        PalletizingOptionsDto? palletizing = null, IReadOnlyList<ManifestOrderChoice>? orders = null,
        CancellationToken ct = default)
    {
        var url = $"/int/v1/load-plans/from-manifest?manifestId={manifestId}"
                  + (vehicleId is null ? "" : $"&vehicleId={vehicleId}")
                  + options?.ToQuery();

        var response = await Http.PostAsJsonAsync(url, new { palletizing, orders }, ct);
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<CreatedResult>(ct))?.Id
            : null;
    }

    /// <summary>Paletleme yoksa gövdesiz gönderir; sunucu boş gövdeyi "paletleme yok" sayar.</summary>
    private Task<HttpResponseMessage> PostOptionalAsync(
        string url, PalletizingOptionsDto? palletizing, CancellationToken ct) =>
        palletizing is null ? Http.PostAsync(url, null, ct) : Http.PostAsJsonAsync(url, palletizing, ct);

    /// <summary>
    /// 3B görünümde elle taşınan/döndürülen parçayı kalıcılaştırır. Sunucu yerleşimi yeniden
    /// doğrular: 200 kabul, 422 ret (ikisi de aynı gövdeyi taşır); diğer durumlarda null.
    /// </summary>
    public async Task<PlacementUpdateResult?> UpdateItemPlacementAsync(
        Guid planId, Guid itemId, PlacementUpdate placement, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/load-plans/{planId}/items/{itemId}", placement, ct);

        return response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.UnprocessableEntity
            ? await response.Content.ReadFromJsonAsync<PlacementUpdateResult>(ct)
            : null;
    }

    /// <summary>Kalemleri yüklendi işaretler ya da işareti kaldırır; güncel detayı döner.</summary>
    public async Task<LoadPlanDetailDto?> SetLoadedAsync(
        Guid planId, IReadOnlyList<Guid> itemIds, bool loaded, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            $"/int/v1/load-plans/{planId}/loaded", new { itemIds, loaded }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<LoadPlanDetailDto>(ct)
            : null;
    }

    // ── Elle düzenleme ──────────────────────────────────────────────────────────

    public Task<LoadPlanEditResult?> SetPinnedAsync(Guid planId, IReadOnlyList<Guid> itemIds, bool pinned) =>
        EditAsync(Http.PostAsJsonAsync($"/int/v1/load-plans/{planId}/pinned", new { itemIds, pinned }));

    public Task<LoadPlanEditResult?> MoveToRampAsync(Guid planId, IReadOnlyList<Guid> itemIds) =>
        EditAsync(Http.PostAsJsonAsync($"/int/v1/load-plans/{planId}/ramp", new { itemIds }));

    public Task<LoadPlanEditResult?> LoadFromRampAsync(Guid planId, IReadOnlyList<Guid> itemIds) =>
        EditAsync(Http.PostAsJsonAsync($"/int/v1/load-plans/{planId}/ramp/load", new { itemIds }));

    public Task<LoadPlanEditResult?> ReplanAsync(Guid planId) =>
        EditAsync(Http.PostAsync($"/int/v1/load-plans/{planId}/replan", null));

    public Task<LoadPlanEditResult?> RestoreLayoutAsync(Guid planId, IReadOnlyList<ItemLayout> items) =>
        EditAsync(Http.PutAsJsonAsync($"/int/v1/load-plans/{planId}/layout", new { items }));

    /// <summary>422 de gövde taşır (neden reddedildi); başka hata null döner.</summary>
    private static async Task<LoadPlanEditResult?> EditAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        return response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.UnprocessableEntity
            ? await response.Content.ReadFromJsonAsync<LoadPlanEditResult>()
            : null;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/load-plans/{id}", ct)).IsSuccessStatusCode;

    public async Task<List<CargoBodyPresetDto>?> GetBodyPresetsAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<CargoBodyPresetDto>>("/int/v1/vehicles/cargo-body-presets", ct);

    /// <summary>Aracın aks ayarları; araç yoksa ya da kasa ölçüsü girilmemişse null.</summary>
    public async Task<VehicleAxlesDto?> GetVehicleAxlesAsync(Guid vehicleId, CancellationToken ct = default)
    {
        var response = await Http.GetAsync($"/int/v1/vehicles/{vehicleId}/axles", ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<VehicleAxlesDto>(ct)
            : null;
    }

    /// <summary>Aks ayarlarını kaydeder; hata metni döner, kaydedildiyse null.</summary>
    public async Task<string?> SetVehicleAxlesAsync(
        Guid vehicleId, int? maxFrontAxleLoadKg, int? maxRearAxleLoadKg, AxleProfileDto? profile,
        CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync($"/int/v1/vehicles/{vehicleId}/axles",
            new { vehicleId, maxFrontAxleLoadKg, maxRearAxleLoadKg, profile }, ct);
        if (response.IsSuccessStatusCode) return null;

        if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
            return (await response.Content.ReadFromJsonAsync<ErrorBody>(ct))?.Error ?? "Kaydedilemedi.";
        return "Kaydedilemedi — yetkinizi kontrol edin.";
    }

    private sealed record ErrorBody(string? Error);

    /// <summary>Aracın yük alanı ölçülerini ayarlar; ölçü verilmezse şablon uygulanır.</summary>
    public async Task<bool> SetCargoBodyAsync(
        Guid vehicleId, string bodyType, int? lengthMm = null, int? widthMm = null, int? heightMm = null,
        int? maxPayloadKg = null, int? maxFrontAxleLoadKg = null, int? maxRearAxleLoadKg = null,
        int? deckHeightMm = null, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync($"/int/v1/vehicles/{vehicleId}/cargo-body",
            new { vehicleId, bodyType, lengthMm, widthMm, heightMm, maxPayloadKg, maxFrontAxleLoadKg, maxRearAxleLoadKg, deckHeightMm }, ct);
        return response.IsSuccessStatusCode;
    }

    private sealed record CreatedResult(Guid Id);
}
