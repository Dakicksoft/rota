using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Tarifeler ────────────────────────────────────────────────────────────────
public sealed record ServiceRateDto(
    Guid Id, string PublicId, string ServiceName, string? ServiceType, string RateCalculationMethod,
    long? BaseFee, long? PerUnitFee, string? PerUnitType, string Currency, bool HasCodFee, bool HasPeakHoursFee, DateTime? Created,
    string? CodCalculationMethod = null, long? CodFlatFee = null, double? CodPercent = null,
    string? PeakHoursCalculationMethod = null, long? PeakHoursFlatFee = null,
    double? PeakHoursPercent = null, TimeOnly? PeakHoursStart = null, TimeOnly? PeakHoursEnd = null)
{
    /// <summary>
    /// Kapıda ödeme ücreti — tahsil edilen para değil, tahsilat <b>hizmetinin</b> bedeli.
    /// Yüzde, tahsil edilen tutar üzerinden işliyor.
    /// </summary>
    public string CodSummary => !HasCodFee
        ? "—"
        : IsPercent(CodCalculationMethod)
            ? $"tahsilatın %{CodPercent ?? 0:0.##}'i"
            : Money(CodFlatFee);

    /// <summary>
    /// Yoğun saat ücreti. Yüzde <b>navlun</b> üzerinden — COD'den farkı bu. Saat penceresi
    /// tanımsızsa motor ücreti her saat uyguluyor; bunu söylemek şart, yoksa kullanıcı
    /// sınırlandırdığını sanır.
    /// </summary>
    public string PeakSummary
    {
        get
        {
            if (!HasPeakHoursFee) return "—";

            var amount = IsPercent(PeakHoursCalculationMethod)
                ? $"navlunun %{PeakHoursPercent ?? 0:0.##}'i"
                : Money(PeakHoursFlatFee);

            return PeakHoursStart is { } start && PeakHoursEnd is { } end
                ? $"{amount} · {start:HH\\:mm}–{end:HH\\:mm}"
                : $"{amount} · her saat";
        }
    }

    private static bool IsPercent(string? method) =>
        string.Equals(method, "percent", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Yöntemin Türkçe karşılığı; sunucudan geliyor. Boş kalırsa ham kod gösteriliyor —
    /// uydurma bir çeviri, yanlış bir çeviridir.
    /// </summary>
    public string MethodLabel { get; init; } = "";

    public string MethodText =>
        string.IsNullOrWhiteSpace(MethodLabel) ? RateCalculationMethod : MethodLabel;

    /// <summary>
    /// Tarifenin ücreti — <b>taban değil, kesilen</b>.
    ///
    /// <para>Ekran yalnızca <see cref="BaseFee"/>'yi basıyordu: metre başına ücretli bir
    /// tarife "30,00 TRY" görünüyor ama 20 km'lik teslimatta 230,00 TRY kesiyordu. Operatör
    /// bu ekrana bakıp müşteriye fiyat teyit ettiğinde yanlış rakam söylüyordu.</para>
    ///
    /// <para>Hangi alanın ücreti belirlediği yönteme göre değişiyor; formül
    /// <c>PricingEngine.Calculate</c> ile aynı sırayı izliyor.</para>
    /// </summary>
    public string FeeSummary
    {
        get
        {
            var basePart = Money(BaseFee);

            return RateCalculationMethod switch
            {
                "FixedRate" or "Algorithm" => basePart,
                "PerMeter" => Combine(basePart, PerDistance()),
                "PerDrop" => Combine(basePart, $"{Money(PerUnitFee)}/durak"),
                "MultiZoneDistance" => Combine(basePart, "mesafe kademesi"),

                // Taban ücret koli yönteminde de kesiliyor (ParcelFeeTotal: baseFee + sum);
                // gizlemek, düzeltmeye çalıştığımız hatanın aynısını üretirdi.
                "Parcel" => Combine(basePart, "koli kademesi"),
                "FreightMatrix" => Combine(basePart, "navlun matrisi"),
                _ => basePart,
            };
        }
    }

    private string Money(long? kurus) =>
        kurus.HasValue ? $"{kurus.Value / 100m:0.00} {Currency}" : "—";

    /// <summary>
    /// Mesafe başına ücret. Metre olarak saklanan tarife kilometreye çevriliyor: "0,01
    /// TRY/m" teknik olarak doğru ama kimse fiyatı böyle okumuyor; motorun hesabı da
    /// birebir aynı çıkıyor. Mil ve kilometre olduğu gibi bırakılıyor.
    /// </summary>
    private string PerDistance()
    {
        if (PerUnitFee is not { } fee) return "";

        var unit = PerUnitType?.Trim().ToLowerInvariant();

        return unit == "m"
            ? $"{fee * 1000 / 100m:0.00} {Currency}/km"
            : $"{fee / 100m:0.00} {Currency}/{(string.IsNullOrWhiteSpace(unit) ? "km" : unit)}";
    }

    private static string Combine(string basePart, string extra) =>
        string.IsNullOrWhiteSpace(extra) ? basePart : $"{basePart} + {extra}";
}

/// <summary>Kapıda ödeme / yoğun saat ücreti ayarı. Null gönderilirse ücret kaldırılır.</summary>
/// <param name="CalculationMethod"><c>flat</c> | <c>percent</c>.</param>
public sealed record FeeConfig(string CalculationMethod, long? FlatFee, double? Percent);

/// <summary>Yoğun saat ayarı; pencere boşsa ücret her saat uygulanır.</summary>
public sealed record PeakConfig(
    string CalculationMethod, long? FlatFee, double? Percent, TimeOnly? Start, TimeOnly? End);

/// <summary>
/// Mesafe/bölge kademesi. <paramref name="Min"/> ve <paramref name="Max"/> tarifenin birimi
/// cinsinden (km) ve <b>iki uç da dahil</b>; komşu kademeler sınırda çakışırsa
/// <paramref name="Priority"/> belirler.
/// </summary>
/// <param name="IsFallback">Hiçbir aralık uymazsa devreye giren kademe.</param>
public sealed record RateFeeInput(
    long Fee, double? Min, double? Max, Guid? ZoneId, Guid? ServiceAreaId,
    int Priority, bool IsFallback, string? Label);

/// <summary>Koli kademesi; boyut önce, yoksa ağırlık sınırına göre eşleşir.</summary>
public sealed record ParcelFeeInput(long Fee, string? Size, double? MaxWeight, string? WeightUnit);

/// <summary>Yeni tarife — ekranın doldurabildiği alanlar.</summary>
/// <param name="BaseFee">Kuruş. Ekran lirayı burada kuruşa çeviriyor.</param>
public sealed record NewServiceRate(
    string ServiceName, string Method, long? BaseFee, long? PerUnitFee, string? PerUnitType,
    string Currency, string? ServiceType, FeeConfig? Cod = null, PeakConfig? Peak = null,
    IReadOnlyList<RateFeeInput>? Fees = null, IReadOnlyList<ParcelFeeInput>? ParcelFees = null);

/// <summary>Tarifenin kademeleriyle birlikte tam hâli (<c>GET /service-rates/{id}</c>).</summary>
public sealed record ServiceRateDetailDto(
    ServiceRateDto Rate, IReadOnlyList<RateFeeRowDto> Fees, IReadOnlyList<ParcelFeeRowDto> ParcelFees);

public sealed record RateFeeRowDto(
    Guid Id, long Fee, double? Min, double? Max, Guid? ZoneId, Guid? ServiceAreaId,
    int Priority, bool IsFallback, string? Label);

public sealed record ParcelFeeRowDto(Guid Id, long Fee, string? Size, double? MaxWeight, string? WeightUnit);

public sealed class ServiceRateService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<ServiceRateDto>?> GetServiceRatesAsync(int page = 1, int pageSize = 50, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PagedResult<ServiceRateDto>>($"/int/v1/service-rates?page={page}&pageSize={pageSize}", ct);

    /// <summary>
    /// Tarifenin kademeleriyle birlikte tam hâli. Liste ucu kademeleri taşımıyor; kademeli
    /// bir tarifeyi düzenlemek için önce bu çekiliyor, yoksa form kademeleri boş görür ve
    /// kaydetmek hepsini silerdi.
    /// </summary>
    public async Task<ServiceRateDetailDto?> GetDetailAsync(Guid id, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<ServiceRateDetailDto>($"/int/v1/service-rates/{id}", ct);

    /// <summary>
    /// Tarife oluşturur.
    ///
    /// <para>Uç baştan beri vardı ama istemcide karşılığı yoktu: kurulum rehberi
    /// "Tarife tanımlayın" adımıyla bu sayfaya yönlendirdiği hâlde sayfada tanımlamanın
    /// yolu bulunmuyordu.</para>
    /// </summary>
    public async Task<string?> CreateAsync(NewServiceRate rate, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/service-rates", new
        {
            serviceName = rate.ServiceName,
            method = rate.Method,
            baseFee = rate.BaseFee,
            perUnitFee = rate.PerUnitFee,
            perUnitType = rate.PerUnitType,
            currency = rate.Currency,
            serviceType = rate.ServiceType,
            cod = rate.Cod,
            peak = rate.Peak,
            fees = rate.Fees,
            parcelFees = rate.ParcelFees,
        }, ct);

        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "Tarife oluşturulamadı.";
    }

    /// <summary>
    /// Tarifeyi günceller. Verilmiş teklifler tutarlarını kendi içlerinde sakladığı için
    /// fiyat değişikliği geçmişi bozmuyor.
    /// </summary>
    public async Task<string?> UpdateAsync(Guid id, NewServiceRate rate, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync($"/int/v1/service-rates/{id}", new
        {
            serviceName = rate.ServiceName,
            method = rate.Method,
            baseFee = rate.BaseFee,
            perUnitFee = rate.PerUnitFee,
            perUnitType = rate.PerUnitType,
            serviceType = rate.ServiceType,
            cod = rate.Cod,
            peak = rate.Peak,
            fees = rate.Fees,
            parcelFees = rate.ParcelFees,
        }, ct);

        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "Tarife güncellenemedi.";
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/service-rates/{id}", ct)).IsSuccessStatusCode;
}

// ── Yakıt raporları ──────────────────────────────────────────────────────────
public sealed record FuelReportDto(
    Guid Id, string PublicId, Guid? VehicleId, Guid? DriverId, double? Odometer, double? Volume, string? VolumeUnit,
    long? Amount, string Currency, string Status, DateTime? Created, string? Notes = null)
{
    public string StatusLabel { get; init; } = "";
}

public sealed class FuelReportService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<FuelReportDto>?> GetFuelReportsAsync(int page = 1, int pageSize = 50, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PagedResult<FuelReportDto>>($"/int/v1/fuel-reports?page={page}&pageSize={pageSize}", ct);

    public async Task<bool> CreateFuelReportAsync(
        Guid? vehicleId, double? volume, string? volumeUnit, long? amount,
        double? odometer = null, string? notes = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            "/int/v1/fuel-reports", new { vehicleId, volume, volumeUnit, amount, odometer, notes }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Fişten yanlış girilen rakamların düzeltmesi. Konum ve sefer bağı değişmez.</summary>
    public async Task<bool> UpdateFuelReportAsync(
        Guid id, Guid? vehicleId, double? volume, string? volumeUnit, long? amount,
        double? odometer, string? notes, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/fuel-reports/{id}",
            new { vehicleId, volume, volumeUnit, amount, odometer, notes }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteFuelReportAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/fuel-reports/{id}", ct)).IsSuccessStatusCode;
}

// ── Arızalar ─────────────────────────────────────────────────────────────────
public sealed record IssueDto(
    Guid Id, string PublicId, string Title, string? Category, string? Type, string Priority, string Status,
    Guid? VehicleId, Guid? DriverId, DateTime? ResolvedAt, DateTime? Created, string? Report = null)
{
    public string StatusLabel { get; init; } = "";
}

public sealed class IssueService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<IssueDto>?> GetIssuesAsync(int page = 1, int pageSize = 50, string? status = null, CancellationToken ct = default)
    {
        var url = $"/int/v1/issues?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={Uri.EscapeDataString(status)}");
        return await Http.GetFromJsonAsync<PagedResult<IssueDto>>(url, ct);
    }

    public async Task<bool> CreateIssueAsync(string title, string? category, string? priority, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/issues", new { title, category, priority }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateStatusAsync(Guid id, string status, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/issues/{id}/status", new { status }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Bildirimin içeriğini düzeltir. Durum ve çözüm zamanı değişmez.</summary>
    public async Task<bool> UpdateIssueAsync(
        Guid id, string title, string? category, string? type, string? priority, string? report,
        Guid? vehicleId, Guid? driverId, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/issues/{id}",
            new { title, category, type, priority, report, vehicleId, driverId }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteIssueAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/issues/{id}", ct)).IsSuccessStatusCode;
}

// ── Ek hizmet ücretleri ve yakıt farkı (Adım 2) ──────────────────────────────
// Tür ve taraf sunucudaki enum adlarıyla string olarak taşınır.
public sealed record AccessorialTariffDto(
    Guid Id, string PublicId, string Type, string Name, long UnitPrice, string Unit,
    decimal FreeUnits, long? MinimumCharge, long? MaximumCharge, Guid? CustomerId,
    bool IsActive, string? Notes, DateTime? Created);

public sealed record OrderChargeDto(
    Guid Id, string PublicId, Guid OrderId, Guid? WaypointId, string Type, string Party,
    string Description, decimal Quantity, string Unit, long UnitPrice, long Amount,
    bool IsAutomatic, bool IsBillable, Guid? InvoiceId, string? Notes, DateTime? Created);

public sealed record FuelBracketDto(Guid Id, long MinPrice, long? MaxPrice, decimal Percent);

public sealed record FuelSurchargeDto(
    Guid Id, string PublicId, string Name, long CurrentDieselPrice, DateTime? PriceUpdatedAt,
    Guid? CustomerId, bool IsActive, string? Notes,
    IReadOnlyList<FuelBracketDto> Brackets, decimal CurrentPercent);

public sealed record DetentionResultDto(int Created, int Updated, long TotalAmount, IReadOnlyList<string> Notes);

public sealed class ChargeService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    // ── Tarifeler ────────────────────────────────────────────────────────────
    public async Task<List<AccessorialTariffDto>?> GetTariffsAsync(
        bool activeOnly = false, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<AccessorialTariffDto>>(
            $"/int/v1/accessorial-tariffs?activeOnly={(activeOnly ? "true" : "false")}", ct);

    public async Task<bool> CreateTariffAsync(
        string type, long unitPrice, string? unit, string? name, decimal freeUnits,
        long? minimumCharge, long? maximumCharge, string? notes, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync("/int/v1/accessorial-tariffs",
            new { type, unitPrice, unit, name, freeUnits, minimumCharge, maximumCharge, notes }, ct))
            .IsSuccessStatusCode;

    public async Task<bool> UpdateTariffAsync(
        Guid id, long unitPrice, string? unit, string? name, decimal freeUnits,
        long? minimumCharge, long? maximumCharge, string? notes, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/accessorial-tariffs/{id}",
            new { unitPrice, unit, name, freeUnits, minimumCharge, maximumCharge, notes }, ct))
            .IsSuccessStatusCode;

    public async Task<bool> DeleteTariffAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/accessorial-tariffs/{id}", ct)).IsSuccessStatusCode;

    // ── Sipariş ücretleri ────────────────────────────────────────────────────
    public async Task<List<OrderChargeDto>?> GetOrderChargesAsync(Guid orderId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<OrderChargeDto>>($"/int/v1/orders/{orderId}/charges", ct);

    public async Task<bool> AddChargeAsync(
        Guid orderId, string type, decimal quantity, long? unitPrice = null,
        string? description = null, string party = "Customer", string? notes = null,
        CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"/int/v1/orders/{orderId}/charges",
            new { type, quantity, unitPrice, description, party, waypointId = (Guid?)null, notes }, ct))
            .IsSuccessStatusCode;

    public async Task<DetentionResultDto?> RecalculateDetentionAsync(Guid orderId, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/orders/{orderId}/charges/recalculate-detention", null, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<DetentionResultDto>(ct)
            : null;
    }

    public async Task<bool> SetBillableAsync(Guid chargeId, bool isBillable, CancellationToken ct = default) =>
        (await Http.PutAsync($"/int/v1/order-charges/{chargeId}/billable?isBillable={(isBillable ? "true" : "false")}",
            null, ct)).IsSuccessStatusCode;

    public async Task<bool> DeleteChargeAsync(Guid chargeId, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/order-charges/{chargeId}", ct)).IsSuccessStatusCode;

    // ── Yakıt farkı ──────────────────────────────────────────────────────────
    public async Task<List<FuelSurchargeDto>?> GetFuelSurchargesAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<FuelSurchargeDto>>("/int/v1/fuel-surcharges", ct);

    public async Task<bool> CreateFuelSurchargeAsync(
        string name, long currentDieselPrice, IReadOnlyList<object> brackets,
        string? notes = null, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync("/int/v1/fuel-surcharges",
            new { name, currentDieselPrice, brackets, notes }, ct)).IsSuccessStatusCode;

    public async Task<bool> UpdateDieselPriceAsync(Guid id, long price, CancellationToken ct = default) =>
        (await Http.PutAsync($"/int/v1/fuel-surcharges/{id}/diesel-price?price={price}", null, ct))
            .IsSuccessStatusCode;

    public async Task<bool> DeleteFuelSurchargeAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/fuel-surcharges/{id}", ct)).IsSuccessStatusCode;
}
