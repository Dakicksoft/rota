using Rota.Domain.Compliance;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Inventory;
using Rota.Domain.Packing;

namespace Rota.Infrastructure.Reporting;

/// <summary>
/// Kırılım etiketleri.
///
/// <para>Etiket veritabanında üretiliyor (<see cref="Dim.Enum{TRow,TEnum}"/> bunları bir
/// <c>CASE</c> ifadesine açıyor), bu yüzden burada yazılan metin doğrudan grafik ekseninde
/// görünür. Tanınmayan değer için enum adı bırakılıyor: uydurma çeviri, yanlış çeviridir.</para>
/// </summary>
internal static class ReportLabels
{
    public static string Vehicle(VehicleStatus status) => status switch
    {
        VehicleStatus.Available => "Müsait",
        VehicleStatus.EnRoute => "Yolda",
        VehicleStatus.OffDuty => "Görev dışı",
        VehicleStatus.Maintenance => "Bakımda",
        VehicleStatus.Retired => "Kullanımdan kalktı",
        _ => status.ToString(),
    };

    public static string Unit(VehicleUnitType type) => type switch
    {
        VehicleUnitType.Rigid => "Kamyon",
        VehicleUnitType.Tractor => "Çekici",
        VehicleUnitType.Trailer => "Dorse",
        _ => type.ToString(),
    };

    public static string Body(CargoBodyType type) => type switch
    {
        CargoBodyType.Van => "Panelvan",
        CargoBodyType.Truck7_5t => "Kamyon 7,5 t",
        CargoBodyType.Truck12t => "Kamyon 12 t",
        CargoBodyType.SemiTrailerStandard => "Standart dorse",
        CargoBodyType.SemiTrailerMega => "Mega dorse",
        CargoBodyType.Container20ft => "20' konteyner",
        CargoBodyType.Container40ft => "40' konteyner",
        CargoBodyType.Container40ftHighCube => "40' High Cube",
        CargoBodyType.Container45ftHighCube => "45' High Cube",
        CargoBodyType.ReeferTrailer => "Frigorifik dorse",
        CargoBodyType.Custom => "Özel",
        _ => type.ToString(),
    };

    public static string Equipment(EquipmentType type) => type switch
    {
        EquipmentType.Curtainsider => "Tenteli",
        EquipmentType.DryBox => "Kapalı kasa",
        EquipmentType.Reefer => "Frigorifik",
        EquipmentType.Flatbed => "Açık kasa",
        EquipmentType.Lowbed => "Lowbed",
        EquipmentType.Tipper => "Damperli",
        EquipmentType.Silo => "Silobas",
        EquipmentType.Tanker => "Tanker",
        EquipmentType.ContainerChassis => "Konteyner şasi",
        EquipmentType.PowerOnly => "Yalnız çekici",
        _ => type.ToString(),
    };

    public static string Regime(TemperatureRegime regime) => regime switch
    {
        TemperatureRegime.Ambient => "Kontrolsüz",
        TemperatureRegime.Cool => "Serin",
        TemperatureRegime.Chilled => "Soğuk",
        TemperatureRegime.Frozen => "Donuk",
        TemperatureRegime.DeepFrozen => "Derin donuk",
        _ => regime.ToString(),
    };

    public static string Invoice(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Draft => "Taslak",
        InvoiceStatus.Sent => "Gönderildi",
        InvoiceStatus.Viewed => "Görüntülendi",
        InvoiceStatus.Partial => "Kısmi tahsil",
        InvoiceStatus.Paid => "Tahsil edildi",
        InvoiceStatus.Overdue => "Vadesi geçti",
        InvoiceStatus.Canceled => "İptal",
        InvoiceStatus.Refunded => "İade",
        _ => status.ToString(),
    };

    public static string Settlement(SettlementStatus status) => status switch
    {
        SettlementStatus.Draft => "Taslak",
        SettlementStatus.Approved => "Onaylandı",
        SettlementStatus.PartiallyPaid => "Kısmi ödendi",
        SettlementStatus.Paid => "Ödendi",
        SettlementStatus.Cancelled => "İptal",
        _ => status.ToString(),
    };

    public static string Quotation(QuotationStatus status) => status switch
    {
        QuotationStatus.Draft => "Taslak",
        QuotationStatus.Sent => "Gönderildi",
        QuotationStatus.Accepted => "Kabul edildi",
        QuotationStatus.Rejected => "Reddedildi",
        QuotationStatus.Expired => "Süresi doldu",
        QuotationStatus.Superseded => "Revize edildi",
        QuotationStatus.Withdrawn => "Geri çekildi",
        _ => status.ToString(),
    };

    public static string LossReason(QuotationLossReason reason) => reason switch
    {
        QuotationLossReason.None => "Yok",
        QuotationLossReason.Price => "Fiyat",
        QuotationLossReason.Capacity => "Kapasite",
        QuotationLossReason.Competitor => "Rakip",
        QuotationLossReason.Cancelled => "İptal",
        QuotationLossReason.NoResponse => "Yanıt yok",
        _ => "Diğer",
    };

    public static string TripExpense(TripExpenseType type) => type switch
    {
        TripExpenseType.PerDiem => "Harcırah",
        TripExpenseType.Toll => "Geçiş ücreti",
        TripExpenseType.Parking => "Otopark",
        TripExpenseType.Accommodation => "Konaklama",
        TripExpenseType.Fine => "Ceza",
        TripExpenseType.Ferry => "Feribot",
        TripExpenseType.Handling => "Elleçleme",
        TripExpenseType.Terminal => "Terminal",
        TripExpenseType.Repair => "Tamir",
        _ => "Diğer",
    };

    public static string Purchase(PurchaseOrderStatus status) => status switch
    {
        PurchaseOrderStatus.Draft => "Taslak",
        PurchaseOrderStatus.Submitted => "Onaya sunuldu",
        PurchaseOrderStatus.Approved => "Onaylandı",
        PurchaseOrderStatus.PartiallyReceived => "Kısmi teslim",
        PurchaseOrderStatus.Received => "Teslim alındı",
        PurchaseOrderStatus.Closed => "Kapandı",
        PurchaseOrderStatus.Cancelled => "İptal",
        _ => status.ToString(),
    };

    public static string Movement(StockMovementType type) => type switch
    {
        StockMovementType.Purchase => "Satın alma",
        StockMovementType.Issue => "Sarf",
        StockMovementType.TransferOut => "Transfer çıkış",
        StockMovementType.TransferIn => "Transfer giriş",
        StockMovementType.CountSurplus => "Sayım fazlası",
        StockMovementType.CountShortage => "Sayım eksiği",
        StockMovementType.ReturnToVendor => "Tedarikçiye iade",
        StockMovementType.Opening => "Açılış",
        StockMovementType.ReceiptReversal => "Mal kabul iptali",
        _ => type.ToString(),
    };

    public static string StockGroup(StockCategory category) => category switch
    {
        StockCategory.SparePart => "Yedek parça",
        StockCategory.Tyre => "Lastik",
        StockCategory.Fuel => "Yakıt",
        StockCategory.Packaging => "Ambalaj",
        StockCategory.Consumable => "Sarf malzeme",
        StockCategory.CustomerGoods => "Müşteri malı",
        _ => category.ToString(),
    };

    public static string Checkout(CheckoutStatus status) => status switch
    {
        CheckoutStatus.Pending => "Bekliyor",
        CheckoutStatus.AwaitingPayment => "Ödeme bekliyor",
        CheckoutStatus.Captured => "Tahsil edildi",
        CheckoutStatus.Failed => "Başarısız",
        CheckoutStatus.Canceled => "İptal",
        _ => status.ToString(),
    };

    public static string Duty(DutyActivity activity) => activity switch
    {
        DutyActivity.Driving => "Direksiyon",
        DutyActivity.OtherWork => "Diğer iş",
        DutyActivity.Availability => "Hazır bekleme",
        DutyActivity.Rest => "Dinlenme",
        _ => activity.ToString(),
    };

    public static string Holder(DocumentHolderType type) => type switch
    {
        DocumentHolderType.Vehicle => "Araç",
        DocumentHolderType.Driver => "Sürücü",
        _ => type.ToString(),
    };

    public static string Document(ComplianceDocumentType type) => type switch
    {
        ComplianceDocumentType.Inspection => "Muayene",
        ComplianceDocumentType.TrafficInsurance => "Trafik sigortası",
        ComplianceDocumentType.CascoInsurance => "Kasko",
        ComplianceDocumentType.ExhaustEmission => "Egzoz emisyon",
        ComplianceDocumentType.Registration => "Ruhsat",
        ComplianceDocumentType.AuthorityCertificate => "Yetki belgesi",
        ComplianceDocumentType.TachographCalibration => "Takograf kalibrasyonu",
        ComplianceDocumentType.AdrVehicleApproval => "ADR araç uygunluğu",
        ComplianceDocumentType.GreenCard => "Yeşil kart",
        ComplianceDocumentType.DrivingLicence => "Sürücü belgesi",
        ComplianceDocumentType.Src => "SRC belgesi",
        ComplianceDocumentType.Psychotechnical => "Psikoteknik",
        ComplianceDocumentType.HealthReport => "Sağlık raporu",
        ComplianceDocumentType.AdrDriverTraining => "ADR sürücü eğitimi",
        ComplianceDocumentType.Passport => "Pasaport",
        ComplianceDocumentType.Visa => "Vize",
        _ => type.ToString(),
    };

    public static string Uetds(UetdsBildirimDurumu status) => status switch
    {
        UetdsBildirimDurumu.Taslak => "Taslak",
        UetdsBildirimDurumu.Kuyrukta => "Kuyrukta",
        UetdsBildirimDurumu.Gonderildi => "Gönderildi",
        UetdsBildirimDurumu.Onaylandi => "Onaylandı",
        UetdsBildirimDurumu.Basarisiz => "Başarısız",
        UetdsBildirimDurumu.IptalEdildi => "İptal edildi",
        _ => status.ToString(),
    };

    // ── Serbest metin durum sözlükleri ──────────────────────────────────────
    // Bu alanlar veritabanında enum değil düz metin; etiketleri Lookup boyutu çeviriyor.

    public static readonly Dictionary<string, string> OrderStatus = new()
    {
        ["created"] = "Oluşturuldu",
        ["dispatched"] = "Sevk edildi",
        ["started"] = "Başladı",
        ["completed"] = "Tamamlandı",
        ["canceled"] = "İptal",
    };

    public static readonly Dictionary<string, string> WaypointStatus = new()
    {
        ["pending"] = "Bekliyor",
        ["arrived"] = "Varıldı",
        ["departed"] = "Ayrıldı",
        ["completed"] = "Tamamlandı",
        ["failed"] = "Başarısız",
        ["skipped"] = "Atlandı",
    };

    public static readonly Dictionary<string, string> WaypointType = new()
    {
        ["pickup"] = "Alım",
        ["dropoff"] = "Teslim",
        ["stop"] = "Ara durak",
    };

    public static readonly Dictionary<string, string> DriverStatus = new()
    {
        ["available"] = "Müsait",
        ["assigned"] = "Görevde",
        ["driving"] = "Direksiyonda",
        ["resting"] = "Molada",
        ["off-duty"] = "Görev dışı",
        ["inactive"] = "Pasif",
    };

    public static readonly Dictionary<string, string> IssueStatus = new()
    {
        ["pending"] = "Bekliyor",
        ["in-progress"] = "İşlemde",
        ["resolved"] = "Çözüldü",
        ["reopened"] = "Yeniden açıldı",
    };

    public static readonly Dictionary<string, string> FuelStatus = new()
    {
        ["pending"] = "Onay bekliyor",
        ["approved"] = "Onaylandı",
        ["rejected"] = "Reddedildi",
    };

    public static readonly Dictionary<string, string> MaintenanceStatus = new()
    {
        ["scheduled"] = "Planlandı",
        ["in-progress"] = "İşlemde",
        ["completed"] = "Tamamlandı",
        ["canceled"] = "İptal",
    };
}
