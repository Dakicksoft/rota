namespace Rota.Application.Common.Security;

/// <summary>Yerleşik (sistem) rol tanımı — seed her şirket için bunları oluşturur.</summary>
public sealed record SystemRoleDefinition(
    string Name, string DisplayName, string Description, IReadOnlyList<string> Permissions);

/// <summary>
/// Her şirkette otomatik oluşturulan yerleşik roller ve izin setleri. <see cref="CompanyUser.Role"/>
/// slug'ı bu adlardan biriyle eşleşir. Fleetbase'in şirket-başına varsayılan rollerinin karşılığı.
/// </summary>
public static class SystemRoles
{
    public const string Owner = "owner";
    public const string Admin = "admin";
    public const string Dispatcher = "dispatcher";
    public const string Driver = "driver";
    public const string Accountant = "accountant";
    public const string CallCenter = "call-center";
    public const string Sales = "sales";
    public const string Warehouse = "warehouse";
    public const string Purchasing = "purchasing";
    public const string HumanResources = "hr";
    public const string FleetMaintenance = "fleet";
    public const string Compliance = "compliance";
    public const string Member = "member";

    public static IReadOnlyList<SystemRoleDefinition> All { get; } =
    [
        new(Owner, "Sahip", "Tüm yetkilere sahip şirket sahibi.",
            [Permissions.All]),

        new(Admin, "Yönetici", "Operasyon, kullanıcı ve geliştirici yönetimi (billing hariç).",
        [
            // Görüntüleme var, değiştirme yok: unvan ve VKN'yi görmek günlük işin parçası
            // ama değiştirmek şirketin kimliğine dair bir karar — sahipte kalıyor.
            Permissions.CompanyViewSettings,
            Permissions.RequestsListRequest, Permissions.RequestsManageRequest,
            Permissions.IamListRole, Permissions.IamManageRole, Permissions.IamListPermission,
            Permissions.IamListUser, Permissions.IamManageUser,
            Permissions.DevelopersListApiKey, Permissions.DevelopersManageApiKey,
            Permissions.FilesListFile, Permissions.FilesUploadFile, Permissions.FilesDeleteFile,
            Permissions.FleetOpsAll,   // tüm Fleet-Ops (araç, adres, bölge, hizmet alanı, gelecek kaynaklar)
            Permissions.StorefrontAll, // tüm Storefront (mağaza, ürün, kategori, ödeme geçidi)
            Permissions.LedgerAll,     // tüm muhasebe (hesap, yevmiye, fatura, cüzdan, rapor)
            Permissions.DespatchAll,   // tüm e-İrsaliye
            Permissions.ChargesAll,    // tüm ücretlendirme (ek hizmet + yakıt farkı)
            Permissions.DelaysAll,     // tüm gecikme ve randevu yönetimi
            Permissions.SettlementsAll, // tüm taşıyıcı hakedişi
            Permissions.ProfitAll,     // tüm kârlılık ve standart maliyet
            Permissions.ExpenseAll,    // masraf fişi, onay ve personel avansı
            Permissions.HrAll,         // personel kartı, izin ve bordro
            Permissions.InventoryAll,  // depo, stok ve satın alma
            Permissions.NotificationsAll, // bildirim geçmişi, şablon ve kanal tercihleri
            Permissions.AuditViewTrail, // denetim izi
            Permissions.ChatAll,       // sürücü sohbeti
            Permissions.ReportsExportReport, // rapor indirme
            Permissions.ScansAll,      // barkod okutma ve mutabakat
            Permissions.ExceptionsAll, // sevkiyat istisnası ve tazminat
            Permissions.CreditAll,     // cari risk ve kredi limiti
            Permissions.FreightAll,    // navlun tarife matrisi
            Permissions.WebhooksAll,   // webhook uçları ve gönderim geçmişi
            Permissions.AlertsAll,     // uyarı kuralları ve olayları
            Permissions.AiUseCopilot, Permissions.AiViewAudit, Permissions.AiUseReporting,
        ]),

        new(Dispatcher, "Sevkiyatçı", "Araç, adres ve bölge operasyonunu yürütür.",
        [
            // Portaldan gelen talepleri değerlendirmek sevkiyatçının günlük işi.
            Permissions.RequestsListRequest, Permissions.RequestsManageRequest,
            Permissions.AiUseCopilot, Permissions.AiUseReporting,
            Permissions.FilesListFile, Permissions.FilesUploadFile,
            Permissions.FleetOpsListVehicle, Permissions.FleetOpsViewVehicle,
            Permissions.FleetOpsCreateVehicle, Permissions.FleetOpsUpdateVehicle,
            Permissions.FleetOpsListPlace, Permissions.FleetOpsViewPlace,
            Permissions.FleetOpsCreatePlace, Permissions.FleetOpsUpdatePlace,
            Permissions.FleetOpsListZone, Permissions.FleetOpsListServiceArea,
            Permissions.FleetOpsListContact, Permissions.FleetOpsViewContact,
            Permissions.FleetOpsCreateContact, Permissions.FleetOpsUpdateContact,
            Permissions.FleetOpsListVendor, Permissions.FleetOpsViewVendor,
            Permissions.FleetOpsListDriver, Permissions.FleetOpsViewDriver,
            Permissions.FleetOpsCreateDriver, Permissions.FleetOpsUpdateDriver,
            Permissions.FleetOpsListFleet, Permissions.FleetOpsViewFleet,
            Permissions.FleetOpsListOrder, Permissions.FleetOpsViewOrder,
            Permissions.FleetOpsCreateOrder, Permissions.FleetOpsUpdateOrder,
            Permissions.FleetOpsCancelOrder, Permissions.FleetOpsDispatchOrder, Permissions.FleetOpsAssignOrder,
            Permissions.FleetOpsListOrderConfig,
            Permissions.FleetOpsListLoadPlan, Permissions.FleetOpsCreateLoadPlan,
            Permissions.FleetOpsUpdateLoadPlan, Permissions.FleetOpsDeleteLoadPlan,
            Permissions.DespatchListAdvice, Permissions.DespatchCreateAdvice,
            Permissions.DespatchManageAdvice, Permissions.DespatchSendAdvice,
            Permissions.ChargesListTariff, Permissions.ChargesListCharge, Permissions.ChargesManageCharge,
            Permissions.DelaysListDelay, Permissions.DelaysManageDelay,
            Permissions.ExpenseListClaim, Permissions.ExpenseManageClaim,
            Permissions.ExpenseApproveClaim, Permissions.ExpenseManageAdvance,
            Permissions.ProfitListExpense, Permissions.ProfitManageExpense,
            Permissions.NotificationsListNotification, Permissions.NotificationsSendNotification,
            Permissions.AlertsListAlert, Permissions.AlertsManageAlert,
            Permissions.FreightListTariff, Permissions.FreightQuoteTariff,
            Permissions.CreditListCredit,
            Permissions.ExceptionsListException, Permissions.ExceptionsReportException,
            Permissions.ScansListScan, Permissions.ScansRecordScan,
            Permissions.ChatListConversation, Permissions.ChatSendMessage,
        ]),

        new(Driver, "Sürücü", "Kendi görevlerini, araçları ve adresleri görüntüler; koli okutur.",
        [
            Permissions.FleetOpsListVehicle, Permissions.FleetOpsViewVehicle,
            Permissions.FleetOpsListPlace, Permissions.FleetOpsViewPlace,
            // Okutma sahadaki asıl işi; sürücü sipariş güncelleyemese de barkod okutabilmeli.
            Permissions.ScansRecordScan, Permissions.ScansListScan,
            Permissions.ExceptionsReportException,
            // Sohbetin sahadaki tarafı sürücü; yazamazsa iz bırakan yazışma olmaz.
            Permissions.ChatListConversation, Permissions.ChatSendMessage,
        ]),

        // Muhasebe defteri tutar ama sefer planlamaz: operasyona yazma yetkisi yok,
        // buna karşılık mali tarafın tamamına sahip. Sipariş ve seferi görebilmesi şart
        // — faturayı kesebilmek için neyin taşındığını görmek gerekir.
        new(Accountant, "Muhasebeci", "Defter, fatura, tahsilat, bordro ve mali raporlar.",
        [
            Permissions.LedgerAll,
            Permissions.ExpenseAll,
            Permissions.CreditAll,
            Permissions.SettlementsAll,
            Permissions.ProfitAll,
            Permissions.HrAll,
            Permissions.DespatchAll,
            Permissions.ReportsExportReport,
            Permissions.FreightListTariff,
            Permissions.FilesListFile, Permissions.FilesUploadFile,
            Permissions.FleetOpsListOrder, Permissions.FleetOpsViewOrder,
            Permissions.FleetOpsListContact, Permissions.FleetOpsViewContact,
            Permissions.FleetOpsListVendor, Permissions.FleetOpsViewVendor,
            Permissions.AuditViewTrail,
            Permissions.AiUseCopilot, Permissions.AiUseReporting,
        ]),

        // Çağrı merkezi müşteriyle konuşur: siparişi görür, kaydeder, istisnayı bildirir.
        // Fiyat, defter ve personel bilgisine erişmez — telefondaki kişinin görebileceği
        // en dar küme, veri sızıntısının en sık kaynağı bu masadır.
        new(CallCenter, "Çağrı Merkezi", "Sipariş kaydı, takip ve müşteri bildirimi.",
        [
            Permissions.FleetOpsListOrder, Permissions.FleetOpsViewOrder,
            Permissions.FleetOpsCreateOrder, Permissions.FleetOpsUpdateOrder,
            Permissions.FleetOpsListContact, Permissions.FleetOpsViewContact,
            Permissions.FleetOpsCreateContact, Permissions.FleetOpsUpdateContact,
            Permissions.FleetOpsListPlace, Permissions.FleetOpsViewPlace,
            Permissions.FleetOpsCreatePlace,
            Permissions.FleetOpsListDriver, Permissions.FleetOpsViewDriver,
            Permissions.FleetOpsListVehicle, Permissions.FleetOpsViewVehicle,
            Permissions.ExceptionsListException, Permissions.ExceptionsReportException,
            Permissions.NotificationsAll,
            Permissions.ScansAll,
            Permissions.ChatListConversation, Permissions.ChatSendMessage,
            Permissions.FilesListFile, Permissions.FilesUploadFile,
            Permissions.AiUseCopilot, Permissions.AiUseReporting,
        ]),

        // Satış: teklif verir, tarifeye bakar, müşterinin risk durumunu görür. Deftere
        // yazamaz — kendi kestiği teklifi faturaya çeviren kişi olmamalı.
        new(Sales, "Satış", "Fiyat teklifi, tarife ve müşteri ilişkileri.",
        [
            Permissions.FreightAll,
            Permissions.ChargesListTariff, Permissions.ChargesListCharge,
            Permissions.LedgerListInvoice, Permissions.LedgerViewInvoice,
            Permissions.LedgerCreateInvoice, Permissions.LedgerManageInvoice,
            Permissions.CreditListCredit,
            Permissions.FleetOpsListContact, Permissions.FleetOpsViewContact,
            Permissions.FleetOpsCreateContact, Permissions.FleetOpsUpdateContact,
            Permissions.FleetOpsListOrder, Permissions.FleetOpsViewOrder,
            Permissions.ReportsExportReport,
            Permissions.FilesListFile, Permissions.FilesUploadFile,
            Permissions.AiUseCopilot, Permissions.AiUseReporting,
        ]),

        // Depo: mal kabul, sayım, koli okutma. Fiyat ve defter görmez.
        new(Warehouse, "Depo", "Stok, mal kabul, sayım ve koli okutma.",
        [
            Permissions.InventoryAll,
            Permissions.ScansAll,
            Permissions.ExceptionsListException, Permissions.ExceptionsReportException,
            Permissions.FleetOpsListOrder, Permissions.FleetOpsViewOrder,
            Permissions.FleetOpsListPlace, Permissions.FleetOpsViewPlace,
            Permissions.FilesListFile, Permissions.FilesUploadFile,
            Permissions.AiUseCopilot, Permissions.AiUseReporting,
        ]),

        // Satın alma: sipariş açar, tedarikçi yönetir, mal kabulü karşılar.
        new(Purchasing, "Satın Alma", "Tedarikçi, satın alma siparişi ve mal kabul.",
        [
            Permissions.InventoryAll,
            Permissions.FleetOpsListVendor, Permissions.FleetOpsViewVendor,
            Permissions.FleetOpsCreateVendor, Permissions.FleetOpsUpdateVendor,
            Permissions.ExpenseListClaim, Permissions.ExpenseManageClaim,
            Permissions.LedgerListInvoice, Permissions.LedgerViewInvoice,
            Permissions.FilesListFile, Permissions.FilesUploadFile,
            Permissions.ReportsExportReport,
            Permissions.AiUseCopilot, Permissions.AiUseReporting,
        ]),

        // İK: personel kartı, izin ve bordro. Operasyon verisine erişmez.
        new(HumanResources, "İnsan Kaynakları", "Personel kartı, izin ve bordro.",
        [
            Permissions.HrAll,
            Permissions.ExpenseListClaim, Permissions.ExpenseApproveClaim,
            Permissions.FleetOpsListDriver, Permissions.FleetOpsViewDriver,
            Permissions.FilesListFile, Permissions.FilesUploadFile,
            Permissions.ReportsExportReport,
            Permissions.AiUseCopilot, Permissions.AiUseReporting,
        ]),

        // Filo/teknik: araç, bakım planı, telematik ve araç belgeleri.
        new(FleetMaintenance, "Filo ve Bakım", "Araç, bakım planı, telematik ve araç belgeleri.",
        [
            Permissions.FleetOpsListVehicle, Permissions.FleetOpsViewVehicle,
            Permissions.FleetOpsCreateVehicle, Permissions.FleetOpsUpdateVehicle,
            Permissions.FleetOpsListFleet, Permissions.FleetOpsViewFleet,
            Permissions.FleetOpsListDriver, Permissions.FleetOpsViewDriver,
            Permissions.ProfitListExpense, Permissions.ProfitManageExpense,
            Permissions.InventoryListStock,
            Permissions.AlertsListAlert, Permissions.AlertsManageAlert,
            Permissions.FilesListFile, Permissions.FilesUploadFile,
            Permissions.AiUseCopilot, Permissions.AiUseReporting,
        ]),

        // Mevzuat: U-ETDS, AETR, belge geçerliliği ve e-İrsaliye. Denetimde ibraz
        // edilecek her şeyin sahibi bu masadır.
        new(Compliance, "Mevzuat ve Uyum", "U-ETDS, çalışma süresi, belge takibi ve e-İrsaliye.",
        [
            Permissions.DespatchAll,
            Permissions.FleetOpsListVehicle, Permissions.FleetOpsViewVehicle,
            Permissions.FleetOpsUpdateVehicle,
            Permissions.FleetOpsListDriver, Permissions.FleetOpsViewDriver,
            Permissions.FleetOpsUpdateDriver,
            Permissions.FleetOpsListOrder, Permissions.FleetOpsViewOrder,
            Permissions.AuditViewTrail,
            Permissions.ReportsExportReport,
            Permissions.FilesListFile, Permissions.FilesUploadFile,
            Permissions.AiUseCopilot, Permissions.AiUseReporting,
        ]),

        new(Member, "Üye", "Temel görüntüleme yetkileri.",
        [
            Permissions.FleetOpsListVehicle, Permissions.FleetOpsViewVehicle,
            Permissions.FleetOpsListPlace, Permissions.FleetOpsViewPlace,
        ]),
    ];
}
