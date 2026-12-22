using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;

namespace Rota.Infrastructure.Reporting;

// ── Satır tipleri ───────────────────────────────────────────────────────────
// Her küme ihtiyacı olan bağları kendi kurar ve düz bir satıra yansıtır. Yabancı anahtar
// olmadığı için gezinme özelliği yok; bağlar sol birleşim deyimiyle (`Where(...).DefaultIfEmpty()`)
// kuruluyor — eşleşme yoksa satır düşmüyor, alan boş kalıyor. Sipariş atanmamış bir araca
// bakıyorsa o sipariş rapordan silinmemeli.

internal sealed class OrderRow
{
    public Guid OrderId { get; set; }
    public string? Status { get; set; }
    public string? Type { get; set; }
    public string? PickupCountry { get; set; }
    public string? PickupCity { get; set; }
    public string? PickupProvince { get; set; }
    public string? DropoffCountry { get; set; }
    public string? DropoffCity { get; set; }
    public string? DropoffProvince { get; set; }
    public string? VehiclePlate { get; set; }
    public string? DriverName { get; set; }
    public string? CustomerName { get; set; }
    public string? Assignment { get; set; }
    public Guid? VehicleId { get; set; }
    public Guid? DriverId { get; set; }
    public Guid? CustomerId { get; set; }
    public DateTime? Created { get; set; }
    public DateTime? ScheduledAt { get; set; }
    public DateTime? DispatchedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public decimal? Distance { get; set; }
    public decimal? Duration { get; set; }
}

internal sealed class StopRow
{
    public Guid WaypointId { get; set; }
    public Guid OrderId { get; set; }
    public string? Status { get; set; }
    public string? Type { get; set; }
    public string? Country { get; set; }
    public string? City { get; set; }
    public string? Province { get; set; }
    public string? PlaceName { get; set; }
    public string? VehiclePlate { get; set; }
    public string? DriverName { get; set; }
    public string? OrderStatus { get; set; }
    public Guid? VehicleId { get; set; }
    public Guid? DriverId { get; set; }
    public DateTime? ArrivedAt { get; set; }
    public DateTime? DepartedAt { get; set; }
    public DateTime? PlannedAt { get; set; }
    public DateTime? Created { get; set; }
}

internal sealed class DriverRow
{
    public Guid DriverId { get; set; }
    public string? Status { get; set; }
    public string? City { get; set; }
    public string? Country { get; set; }
    public string? Online { get; set; }
    public string? HasVehicle { get; set; }
    public string? Name { get; set; }
    public DateTime? Created { get; set; }
    public DateTime? LastSeenAt { get; set; }
}

internal sealed class VehicleRow
{
    public Guid VehicleId { get; set; }
    public Rota.Domain.Enums.VehicleStatus Status { get; set; }
    public Rota.Domain.Entities.VehicleUnitType UnitType { get; set; }
    public Rota.Domain.Packing.CargoBodyType? BodyType { get; set; }
    public Rota.Domain.Packing.EquipmentType? Equipment { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
    public string? Plate { get; set; }
    public string? Online { get; set; }
    public decimal? Year { get; set; }
    public decimal? MaxPayloadKg { get; set; }
    public DateTime? Created { get; set; }
}

/// <summary>Operasyon veri kümeleri — sipariş, durak, sürücü ve araç.</summary>
internal static class OperationsDatasets
{
    public static IEnumerable<ReportDatasetBase> All()
    {
        yield return Orders();
        yield return Stops();
        yield return Drivers();
        yield return Vehicles();
    }

    private static ReportDatasetBase Orders() => new ReportDataset<OrderRow>(
        key: "orders",
        label: "Siparişler",
        description: "Siparişler; alım ve teslim adresi (ülke/il/şehir), atanan araç ve sürücü, " +
                     "müşteri, mesafe ve süre. Sipariş bazlı sayım ve dağılım soruları için.",
        requiredPermission: Permissions.FleetOpsListOrder,
        source: db =>
            from o in db.Orders.AsNoTracking()
            from payload in db.Payloads.Where(p => p.Id == o.PayloadId).DefaultIfEmpty()
            from pickup in db.Places.Where(pl => pl.Id == payload.PickupId).DefaultIfEmpty()
            from dropoff in db.Places.Where(pl => pl.Id == payload.DropoffId).DefaultIfEmpty()
            from vehicle in db.Vehicles.Where(v => v.Id == o.VehicleAssignedId).DefaultIfEmpty()
            from driver in db.Drivers.Where(d => d.Id == o.DriverAssignedId).DefaultIfEmpty()
            from customer in db.Contacts.Where(c => c.Id == o.CustomerId).DefaultIfEmpty()
            select new OrderRow
            {
                OrderId = o.Id,
                Status = o.Status,
                Type = o.Type,
                PickupCountry = pickup.Country,
                PickupCity = pickup.City,
                PickupProvince = pickup.Province,
                DropoffCountry = dropoff.Country,
                DropoffCity = dropoff.City,
                DropoffProvince = dropoff.Province,
                VehiclePlate = vehicle.PlateNumber,
                DriverName = driver.Name,
                CustomerName = customer.Name,
                Assignment = o.DriverAssignedId == null ? "Atanmamış" : "Atanmış",
                VehicleId = o.VehicleAssignedId,
                DriverId = o.DriverAssignedId,
                CustomerId = o.CustomerId,
                Created = o.Created,
                ScheduledAt = o.ScheduledAt,
                DispatchedAt = o.DispatchedAt,
                StartedAt = o.StartedAt,
                Distance = (decimal?)o.Distance,
                Duration = (decimal?)o.Time,
            },
        dimensions:
        [
            Dim.Lookup<OrderRow>("status", "Durum", r => r.Status, ReportLabels.OrderStatus),
            Dim.Text<OrderRow>("type", "Sipariş tipi", r => r.Type),
            Dim.Country<OrderRow>("pickupCountry", "Alım ülkesi", r => r.PickupCountry),
            Dim.Text<OrderRow>("pickupCity", "Alım şehri", r => r.PickupCity),
            Dim.Text<OrderRow>("pickupProvince", "Alım ili", r => r.PickupProvince),
            Dim.Country<OrderRow>("dropoffCountry", "Teslim ülkesi", r => r.DropoffCountry,
                "Yurt dışı sevkiyat sorularında bu alan kullanılır."),
            Dim.Text<OrderRow>("dropoffCity", "Teslim şehri", r => r.DropoffCity),
            Dim.Text<OrderRow>("dropoffProvince", "Teslim ili", r => r.DropoffProvince),
            Dim.Text<OrderRow>("vehiclePlate", "Araç plakası", r => r.VehiclePlate),
            Dim.Text<OrderRow>("driverName", "Sürücü", r => r.DriverName),
            Dim.Text<OrderRow>("customerName", "Müşteri", r => r.CustomerName),
            Dim.Flag<OrderRow>("assignment", "Atama durumu", r => r.Assignment, ["Atanmış", "Atanmamış"]),
            Dim.Date<OrderRow>("created", "Oluşturulma", r => r.Created),
            Dim.Date<OrderRow>("scheduledAt", "Planlanan zaman", r => r.ScheduledAt),
            Dim.Date<OrderRow>("dispatchedAt", "Sevk zamanı", r => r.DispatchedAt),
            Dim.Date<OrderRow>("startedAt", "Başlama zamanı", r => r.StartedAt),
        ],
        measures:
        [
            Measure.Count("orderCount", "Sipariş sayısı"),
            Measure.Distinct<OrderRow, Guid?>("vehicleCount", "Araç sayısı", r => r.VehicleId,
                "Farklı araç sayısı — 'kaç aracım' sorularının karşılığı."),
            Measure.Distinct<OrderRow, Guid?>("driverCount", "Sürücü sayısı", r => r.DriverId),
            Measure.Distinct<OrderRow, Guid?>("customerCount", "Müşteri sayısı", r => r.CustomerId),
            Measure.Sum<OrderRow>("distanceTotal", "Toplam mesafe", r => r.Distance, ReportValueKind.Distance),
            Measure.Avg<OrderRow>("distanceAvg", "Ortalama mesafe", r => r.Distance, ReportValueKind.Distance),
            Measure.Sum<OrderRow>("durationTotal", "Toplam süre", r => r.Duration, ReportValueKind.Duration),
        ],
        defaultDateField: "created",
        defaultMeasure: "orderCount");

    private static ReportDatasetBase Stops() => new ReportDataset<StopRow>(
        key: "stops",
        label: "Duraklar ve teslimatlar",
        description: "Sipariş durakları (alım/teslim/ara durak); gerçekleşen varış ve ayrılış zamanı, " +
                     "durak adresi, araç ve sürücü. Fiilen yapılan teslimatlar bu kümeden sayılır — " +
                     "siparişte tamamlanma zamanı tutulmuyor, varış zamanı burada.",
        requiredPermission: Permissions.FleetOpsListOrder,
        source: db =>
            from w in db.Waypoints.AsNoTracking()
            from place in db.Places.Where(pl => pl.Id == w.PlaceId).DefaultIfEmpty()
            from order in db.Orders.Where(o => o.PayloadId == w.PayloadId).DefaultIfEmpty()
            from vehicle in db.Vehicles.Where(v => v.Id == order.VehicleAssignedId).DefaultIfEmpty()
            from driver in db.Drivers.Where(d => d.Id == order.DriverAssignedId).DefaultIfEmpty()
            select new StopRow
            {
                WaypointId = w.Id,
                OrderId = order.Id,
                Status = w.Status,
                Type = w.Type,
                Country = place.Country,
                City = place.City,
                Province = place.Province,
                PlaceName = place.Name,
                VehiclePlate = vehicle.PlateNumber,
                DriverName = driver.Name,
                OrderStatus = order.Status,
                VehicleId = order.VehicleAssignedId,
                DriverId = order.DriverAssignedId,
                ArrivedAt = w.ArrivedAt,
                DepartedAt = w.DepartedAt,
                PlannedAt = w.TimeWindowEnd,
                Created = w.Created,
            },
        dimensions:
        [
            Dim.Lookup<StopRow>("stopType", "Durak tipi", r => r.Type, ReportLabels.WaypointType,
                "Teslim için 'dropoff', alım için 'pickup'."),
            Dim.Lookup<StopRow>("status", "Durak durumu", r => r.Status, ReportLabels.WaypointStatus),
            Dim.Country<StopRow>("country", "Ülke", r => r.Country,
                "Durağın bulunduğu ülke. Yurt dışına yapılan teslim sorularında bu alan kullanılır."),
            Dim.Text<StopRow>("city", "Şehir", r => r.City),
            Dim.Text<StopRow>("province", "İl", r => r.Province),
            Dim.Text<StopRow>("placeName", "Adres adı", r => r.PlaceName),
            Dim.Text<StopRow>("vehiclePlate", "Araç plakası", r => r.VehiclePlate),
            Dim.Text<StopRow>("driverName", "Sürücü", r => r.DriverName),
            Dim.Lookup<StopRow>("orderStatus", "Sipariş durumu", r => r.OrderStatus, ReportLabels.OrderStatus),
            Dim.Date<StopRow>("arrivedAt", "Varış zamanı", r => r.ArrivedAt,
                "Fiilî teslim/alım zamanı — 'ne zaman götürdü' sorularının tarih alanı."),
            Dim.Date<StopRow>("departedAt", "Ayrılış zamanı", r => r.DepartedAt),
            Dim.Date<StopRow>("plannedAt", "Randevu bitişi", r => r.PlannedAt),
            Dim.Date<StopRow>("created", "Oluşturulma", r => r.Created),
        ],
        measures:
        [
            Measure.Count("stopCount", "Durak sayısı"),
            Measure.Distinct<StopRow, Guid?>("vehicleCount", "Araç sayısı", r => r.VehicleId,
                "Farklı araç sayısı — 'kaç aracım götürdü' sorularının karşılığı."),
            Measure.Distinct<StopRow, Guid?>("driverCount", "Sürücü sayısı", r => r.DriverId),
            Measure.Distinct<StopRow, Guid>("orderCount", "Sipariş sayısı", r => r.OrderId),
        ],
        defaultDateField: "arrivedAt",
        defaultMeasure: "stopCount");

    private static ReportDatasetBase Drivers() => new ReportDataset<DriverRow>(
        key: "drivers",
        label: "Sürücüler",
        description: "Sürücü kartları; durum, konum bilgisi ve son görülme. Filo mevcudu soruları için.",
        requiredPermission: Permissions.FleetOpsListDriver,
        source: db => db.Drivers.AsNoTracking().Select(d => new DriverRow
        {
            DriverId = d.Id,
            Status = d.Status,
            City = d.City,
            Country = d.Country,
            Name = d.Name,
            Online = d.Online ? "Çevrimiçi" : "Çevrimdışı",
            HasVehicle = d.VehicleId == null ? "Araçsız" : "Araçlı",
            Created = d.Created,
            LastSeenAt = d.LastSeenAt,
        }),
        dimensions:
        [
            Dim.Lookup<DriverRow>("status", "Durum", r => r.Status, ReportLabels.DriverStatus),
            Dim.Text<DriverRow>("name", "Sürücü", r => r.Name),
            Dim.Text<DriverRow>("city", "Şehir", r => r.City),
            Dim.Country<DriverRow>("country", "Ülke", r => r.Country),
            Dim.Flag<DriverRow>("online", "Bağlantı", r => r.Online, ["Çevrimiçi", "Çevrimdışı"]),
            Dim.Flag<DriverRow>("hasVehicle", "Araç ataması", r => r.HasVehicle, ["Araçlı", "Araçsız"]),
            Dim.Date<DriverRow>("created", "Kayıt tarihi", r => r.Created),
            Dim.Date<DriverRow>("lastSeenAt", "Son görülme", r => r.LastSeenAt),
        ],
        measures: [Measure.Count("driverCount", "Sürücü sayısı")],
        defaultDateField: "created",
        defaultMeasure: "driverCount");

    private static ReportDatasetBase Vehicles() => new ReportDataset<VehicleRow>(
        key: "vehicles",
        label: "Araçlar",
        description: "Araç kartları; durum, birim tipi, kasa tipi, ekipman, marka/model ve azami yük. " +
                     "Filo kompozisyonu soruları için.",
        requiredPermission: Permissions.FleetOpsListVehicle,
        source: db => db.Vehicles.AsNoTracking().Select(v => new VehicleRow
        {
            VehicleId = v.Id,
            Status = v.Status,
            UnitType = v.UnitType,
            BodyType = v.BodyType,
            Equipment = v.Equipment,
            Make = v.Make,
            Model = v.Model,
            Plate = v.PlateNumber,
            Online = v.Online ? "Çevrimiçi" : "Çevrimdışı",
            Year = (decimal?)v.Year,
            MaxPayloadKg = (decimal?)v.MaxPayloadKg,
            Created = v.Created,
        }),
        dimensions:
        [
            Dim.Enum<VehicleRow, Rota.Domain.Enums.VehicleStatus>("status", "Durum", r => r.Status, ReportLabels.Vehicle),
            Dim.Enum<VehicleRow, Rota.Domain.Entities.VehicleUnitType>("unitType", "Birim tipi", r => r.UnitType, ReportLabels.Unit),
            Dim.Enum<VehicleRow, Rota.Domain.Packing.CargoBodyType>("bodyType", "Kasa tipi", r => r.BodyType, ReportLabels.Body),
            Dim.Enum<VehicleRow, Rota.Domain.Packing.EquipmentType>("equipment", "Ekipman", r => r.Equipment, ReportLabels.Equipment),
            Dim.Text<VehicleRow>("make", "Marka", r => r.Make),
            Dim.Text<VehicleRow>("model", "Model", r => r.Model),
            Dim.Text<VehicleRow>("plate", "Plaka", r => r.Plate),
            Dim.Flag<VehicleRow>("online", "Bağlantı", r => r.Online, ["Çevrimiçi", "Çevrimdışı"]),
            Dim.Number<VehicleRow>("year", "Model yılı", r => r.Year),
            Dim.Date<VehicleRow>("created", "Kayıt tarihi", r => r.Created),
        ],
        measures:
        [
            Measure.Count("vehicleCount", "Araç sayısı"),
            Measure.Sum<VehicleRow>("payloadTotal", "Toplam azami yük (kg)", r => r.MaxPayloadKg),
            Measure.Avg<VehicleRow>("payloadAvg", "Ortalama azami yük (kg)", r => r.MaxPayloadKg),
        ],
        defaultDateField: "created",
        defaultMeasure: "vehicleCount");
}
