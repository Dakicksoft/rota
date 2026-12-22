using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;
using Rota.Domain.Compliance;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Reporting;

internal sealed class FuelRow
{
    public Guid ReportId { get; set; }
    public string? Status { get; set; }
    public string? VehiclePlate { get; set; }
    public string? DriverName { get; set; }
    public string? Currency { get; set; }
    public Guid? VehicleId { get; set; }
    public Guid? DriverId { get; set; }
    public decimal? Amount { get; set; }
    public decimal? Volume { get; set; }
    public decimal? Odometer { get; set; }
    public DateTime? Created { get; set; }
}

internal sealed class MaintenanceRow
{
    public Guid MaintenanceId { get; set; }
    public string? Status { get; set; }
    public string? Type { get; set; }
    public string? VehiclePlate { get; set; }
    public Guid? VehicleId { get; set; }
    public decimal? TotalCost { get; set; }
    public decimal? LaborCost { get; set; }
    public decimal? PartsCost { get; set; }
    public DateTime? ScheduledAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? Created { get; set; }
}

internal sealed class IssueRow
{
    public Guid IssueId { get; set; }
    public string? Status { get; set; }
    public string? Priority { get; set; }
    public string? Category { get; set; }
    public string? Type { get; set; }
    public string? VehiclePlate { get; set; }
    public string? DriverName { get; set; }
    public Guid? VehicleId { get; set; }
    public Guid? DriverId { get; set; }
    public DateTime? Created { get; set; }
    public DateTime? ResolvedAt { get; set; }
}

internal sealed class ComplianceRow
{
    public Guid DocumentId { get; set; }
    public DocumentHolderType HolderType { get; set; }
    public ComplianceDocumentType Type { get; set; }
    public string? HolderName { get; set; }
    public string? Validity { get; set; }
    public string? Archived { get; set; }
    public DateTime? IssuedOn { get; set; }
    public DateTime? ExpiresOn { get; set; }
}

internal sealed class DutyRow
{
    public Guid RecordId { get; set; }
    public DutyActivity Activity { get; set; }
    public string? DriverName { get; set; }
    public string? VehiclePlate { get; set; }
    public Guid DriverId { get; set; }
    public Guid? VehicleId { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
}

internal sealed class UetdsRow
{
    public Guid NotificationId { get; set; }
    public UetdsBildirimDurumu Status { get; set; }
    public string? PlateNumber { get; set; }
    public string? DriverName { get; set; }
    public decimal? LoadCount { get; set; }
    public decimal? TotalWeightKg { get; set; }
    public decimal? Attempts { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public DateTime? DepartureAt { get; set; }
    public DateTime? Created { get; set; }
}

/// <summary>Filo ve mevzuat veri kümeleri — yakıt, bakım, arıza, belge, çalışma süresi, U-ETDS.</summary>
internal static class FleetDatasets
{
    public static IEnumerable<ReportDatasetBase> All()
    {
        yield return Fuel();
        yield return Maintenances();
        yield return Issues();
        yield return Compliance();
        yield return Duty();
        yield return Uetds();
    }

    private static ReportDatasetBase Fuel() => new ReportDataset<FuelRow>(
        key: "fuel",
        label: "Yakıt kayıtları",
        description: "Yakıt alımları; araç, sürücü, tutar (kuruş), hacim ve kilometre sayacı.",
        requiredPermission: Permissions.FleetOpsListFuelReport,
        source: db =>
            from f in db.FuelReports.AsNoTracking()
            from vehicle in db.Vehicles.Where(v => v.Id == f.VehicleId).DefaultIfEmpty()
            from driver in db.Drivers.Where(d => d.Id == f.DriverId).DefaultIfEmpty()
            select new FuelRow
            {
                ReportId = f.Id,
                Status = f.Status,
                VehiclePlate = vehicle.PlateNumber,
                DriverName = driver.Name,
                Currency = f.Currency,
                VehicleId = f.VehicleId,
                DriverId = f.DriverId,
                Amount = (decimal?)f.Amount,
                Volume = (decimal?)f.Volume,
                Odometer = (decimal?)f.Odometer,
                Created = f.Created,
            },
        dimensions:
        [
            Dim.Lookup<FuelRow>("status", "Durum", r => r.Status, ReportLabels.FuelStatus),
            Dim.Text<FuelRow>("vehiclePlate", "Araç plakası", r => r.VehiclePlate),
            Dim.Text<FuelRow>("driverName", "Sürücü", r => r.DriverName),
            Dim.Text<FuelRow>("currency", "Para birimi", r => r.Currency),
            Dim.Date<FuelRow>("created", "Kayıt tarihi", r => r.Created),
        ],
        measures:
        [
            Measure.Count("fuelCount", "Kayıt sayısı"),
            Measure.Sum<FuelRow>("amountTotal", "Toplam tutar", r => r.Amount, ReportValueKind.Money),
            Measure.Avg<FuelRow>("amountAvg", "Ortalama tutar", r => r.Amount, ReportValueKind.Money),
            Measure.Sum<FuelRow>("volumeTotal", "Toplam hacim", r => r.Volume),
            Measure.Distinct<FuelRow, Guid?>("vehicleCount", "Araç sayısı", r => r.VehicleId),
        ],
        defaultDateField: "created",
        defaultMeasure: "amountTotal");

    private static ReportDatasetBase Maintenances() => new ReportDataset<MaintenanceRow>(
        key: "maintenance",
        label: "Bakım ve onarım",
        description: "Bakım kayıtları; araç, tip, durum ve maliyet kalemleri (kuruş).",
        requiredPermission: Permissions.FleetOpsListMaintenance,
        source: db =>
            from m in db.Maintenances.AsNoTracking()
            from vehicle in db.Vehicles.Where(v => v.Id == m.VehicleId).DefaultIfEmpty()
            select new MaintenanceRow
            {
                MaintenanceId = m.Id,
                Status = m.Status,
                Type = m.Type,
                VehiclePlate = vehicle.PlateNumber,
                VehicleId = m.VehicleId,
                TotalCost = (decimal?)m.TotalCost,
                LaborCost = (decimal?)m.LaborCost,
                PartsCost = (decimal?)m.PartsCost,
                ScheduledAt = m.ScheduledAt,
                CompletedAt = m.CompletedAt,
                Created = m.Created,
            },
        dimensions:
        [
            Dim.Lookup<MaintenanceRow>("status", "Durum", r => r.Status, ReportLabels.MaintenanceStatus),
            Dim.Text<MaintenanceRow>("type", "Bakım tipi", r => r.Type),
            Dim.Text<MaintenanceRow>("vehiclePlate", "Araç plakası", r => r.VehiclePlate),
            Dim.Date<MaintenanceRow>("scheduledAt", "Planlanan tarih", r => r.ScheduledAt),
            Dim.Date<MaintenanceRow>("completedAt", "Tamamlanma tarihi", r => r.CompletedAt),
            Dim.Date<MaintenanceRow>("created", "Kayıt tarihi", r => r.Created),
        ],
        measures:
        [
            Measure.Count("maintenanceCount", "Bakım sayısı"),
            Measure.Sum<MaintenanceRow>("costTotal", "Toplam maliyet", r => r.TotalCost, ReportValueKind.Money),
            Measure.Sum<MaintenanceRow>("laborTotal", "İşçilik", r => r.LaborCost, ReportValueKind.Money),
            Measure.Sum<MaintenanceRow>("partsTotal", "Parça", r => r.PartsCost, ReportValueKind.Money),
            Measure.Distinct<MaintenanceRow, Guid?>("vehicleCount", "Araç sayısı", r => r.VehicleId),
        ],
        defaultDateField: "completedAt",
        defaultMeasure: "costTotal");

    private static ReportDatasetBase Issues() => new ReportDataset<IssueRow>(
        key: "issues",
        label: "Arıza bildirimleri",
        description: "Arıza ve olay kayıtları; öncelik, kategori, araç, sürücü ve çözüm zamanı.",
        requiredPermission: Permissions.FleetOpsListIssue,
        source: db =>
            from i in db.Issues.AsNoTracking()
            from vehicle in db.Vehicles.Where(v => v.Id == i.VehicleId).DefaultIfEmpty()
            from driver in db.Drivers.Where(d => d.Id == i.DriverId).DefaultIfEmpty()
            select new IssueRow
            {
                IssueId = i.Id,
                Status = i.Status,
                Priority = i.Priority,
                Category = i.Category,
                Type = i.Type,
                VehiclePlate = vehicle.PlateNumber,
                DriverName = driver.Name,
                VehicleId = i.VehicleId,
                DriverId = i.DriverId,
                Created = i.Created,
                ResolvedAt = i.ResolvedAt,
            },
        dimensions:
        [
            Dim.Lookup<IssueRow>("status", "Durum", r => r.Status, ReportLabels.IssueStatus),
            Dim.Text<IssueRow>("priority", "Öncelik", r => r.Priority),
            Dim.Text<IssueRow>("category", "Kategori", r => r.Category),
            Dim.Text<IssueRow>("type", "Tip", r => r.Type),
            Dim.Text<IssueRow>("vehiclePlate", "Araç plakası", r => r.VehiclePlate),
            Dim.Text<IssueRow>("driverName", "Sürücü", r => r.DriverName),
            Dim.Date<IssueRow>("created", "Bildirim tarihi", r => r.Created),
            Dim.Date<IssueRow>("resolvedAt", "Çözüm tarihi", r => r.ResolvedAt),
        ],
        measures:
        [
            Measure.Count("issueCount", "Arıza sayısı"),
            Measure.Distinct<IssueRow, Guid?>("vehicleCount", "Araç sayısı", r => r.VehicleId),
            Measure.Distinct<IssueRow, Guid?>("driverCount", "Sürücü sayısı", r => r.DriverId),
        ],
        defaultDateField: "created",
        defaultMeasure: "issueCount");

    private static ReportDatasetBase Compliance() => new ReportDataset<ComplianceRow>(
        key: "compliance",
        label: "Belgeler ve geçerlilik",
        description: "Araç ve sürücü belgeleri (muayene, sigorta, SRC, ADR…); geçerlilik durumu ve bitiş tarihi. " +
                     "Süresi dolan belge soruları için.",
        requiredPermission: Permissions.FleetOpsListVehicle,
        source: db =>
        {
            // Geçerlilik bugüne göre hesaplanır; değer sorgu kurulurken okunur, sabitlenmez.
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            return from c in db.ComplianceDocuments.AsNoTracking()
                   from vehicle in db.Vehicles.Where(v => v.Id == c.HolderId).DefaultIfEmpty()
                   from driver in db.Drivers.Where(d => d.Id == c.HolderId).DefaultIfEmpty()
                   select new ComplianceRow
                   {
                       DocumentId = c.Id,
                       HolderType = c.HolderType,
                       Type = c.Type,
                       HolderName = vehicle.PlateNumber ?? driver.Name,
                       Validity = c.ExpiresOn == null ? "Süresiz"
                           : c.ExpiresOn < today ? "Süresi dolmuş"
                           : c.ExpiresOn < today.AddDays(30) ? "30 gün içinde doluyor"
                           : "Geçerli",
                       Archived = c.IsArchived ? "Arşivlendi" : "Etkin",
                       IssuedOn = c.IssuedOn.ToDateTime(TimeOnly.MinValue),
                       ExpiresOn = c.ExpiresOn.HasValue
                           ? c.ExpiresOn.Value.ToDateTime(TimeOnly.MinValue)
                           : (DateTime?)null,
                   };
        },
        dimensions:
        [
            Dim.Enum<ComplianceRow, DocumentHolderType>("holderType", "Sahip tipi", r => r.HolderType, ReportLabels.Holder),
            Dim.Enum<ComplianceRow, ComplianceDocumentType>("documentType", "Belge tipi", r => r.Type, ReportLabels.Document),
            Dim.Text<ComplianceRow>("holderName", "Araç / sürücü", r => r.HolderName),
            Dim.Flag<ComplianceRow>("validity", "Geçerlilik", r => r.Validity,
                ["Geçerli", "30 gün içinde doluyor", "Süresi dolmuş", "Süresiz"],
                "Süresi dolan belge soruları bu alanla süzülür."),
            Dim.Flag<ComplianceRow>("archived", "Arşiv", r => r.Archived, ["Etkin", "Arşivlendi"]),
            Dim.Date<ComplianceRow>("expiresOn", "Bitiş tarihi", r => r.ExpiresOn),
            Dim.Date<ComplianceRow>("issuedOn", "Düzenlenme tarihi", r => r.IssuedOn),
        ],
        measures: [Measure.Count("documentCount", "Belge sayısı")],
        defaultDateField: "expiresOn",
        defaultMeasure: "documentCount");

    private static ReportDatasetBase Duty() => new ReportDataset<DutyRow>(
        key: "duty",
        label: "Çalışma-dinlenme kayıtları",
        description: "AETR çalışma süresi kayıtları; sürücü, araç ve etkinlik türü (direksiyon, diğer iş, " +
                     "hazır bekleme, dinlenme). Süre toplamı bu kümede yok — kayıt sayısı ve sürücü dağılımı var.",
        requiredPermission: Permissions.FleetOpsListDriver,
        source: db =>
            from r in db.DutyRecords.AsNoTracking()
            from driver in db.Drivers.Where(d => d.Id == r.DriverId).DefaultIfEmpty()
            from vehicle in db.Vehicles.Where(v => v.Id == r.VehicleId).DefaultIfEmpty()
            select new DutyRow
            {
                RecordId = r.Id,
                Activity = r.Activity,
                DriverName = driver.Name,
                VehiclePlate = vehicle.PlateNumber,
                DriverId = r.DriverId,
                VehicleId = r.VehicleId,
                StartedAt = r.StartedAt,
                EndedAt = r.EndedAt,
            },
        dimensions:
        [
            Dim.Enum<DutyRow, DutyActivity>("activity", "Etkinlik", r => r.Activity, ReportLabels.Duty),
            Dim.Text<DutyRow>("driverName", "Sürücü", r => r.DriverName),
            Dim.Text<DutyRow>("vehiclePlate", "Araç plakası", r => r.VehiclePlate),
            Dim.Date<DutyRow>("startedAt", "Başlangıç", r => r.StartedAt),
            Dim.Date<DutyRow>("endedAt", "Bitiş", r => r.EndedAt),
        ],
        measures:
        [
            Measure.Count("recordCount", "Kayıt sayısı"),
            Measure.Distinct<DutyRow, Guid>("driverCount", "Sürücü sayısı", r => r.DriverId),
        ],
        defaultDateField: "startedAt",
        defaultMeasure: "recordCount");

    private static ReportDatasetBase Uetds() => new ReportDataset<UetdsRow>(
        key: "uetds",
        label: "U-ETDS bildirimleri",
        description: "Bakanlık eşya bildirimleri; bildirim durumu, plaka, sürücü, yük adedi ve ağırlık. " +
                     "Gecikmiş ve başarısız bildirim soruları için.",
        requiredPermission: Permissions.FleetOpsListManifest,
        source: db => db.UetdsNotifications.AsNoTracking().Select(u => new UetdsRow
        {
            NotificationId = u.Id,
            Status = u.Status,
            PlateNumber = u.PlateNumber,
            DriverName = u.DriverName,
            LoadCount = u.LoadCount,
            TotalWeightKg = u.TotalWeightKg,
            Attempts = u.Attempts,
            SentAt = u.SentAt,
            ConfirmedAt = u.ConfirmedAt,
            DepartureAt = u.DepartureAt,
            Created = u.Created,
        }),
        dimensions:
        [
            Dim.Enum<UetdsRow, UetdsBildirimDurumu>("status", "Bildirim durumu", r => r.Status, ReportLabels.Uetds),
            Dim.Text<UetdsRow>("plateNumber", "Plaka", r => r.PlateNumber),
            Dim.Text<UetdsRow>("driverName", "Sürücü", r => r.DriverName),
            Dim.Date<UetdsRow>("departureAt", "Hareket zamanı", r => r.DepartureAt),
            Dim.Date<UetdsRow>("sentAt", "Gönderim zamanı", r => r.SentAt),
            Dim.Date<UetdsRow>("confirmedAt", "Onay zamanı", r => r.ConfirmedAt),
            Dim.Date<UetdsRow>("created", "Oluşturulma", r => r.Created),
        ],
        measures:
        [
            Measure.Count("notificationCount", "Bildirim sayısı"),
            Measure.Sum<UetdsRow>("loadTotal", "Toplam yük adedi", r => r.LoadCount),
            Measure.Sum<UetdsRow>("weightTotal", "Toplam ağırlık (kg)", r => r.TotalWeightKg),
            Measure.Max<UetdsRow>("attemptsMax", "En çok deneme", r => r.Attempts),
        ],
        defaultDateField: "created",
        defaultMeasure: "notificationCount");
}
