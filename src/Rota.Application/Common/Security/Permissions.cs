namespace Rota.Application.Common.Security;

/// <summary>Seed'in <c>Permission</c> satırı üretmek için kullandığı izin tanımı.</summary>
public sealed record PermissionDefinition(string Service, string Action, string Resource, string Description)
{
    public string Name => $"{Service}:{Action}:{Resource}";
}

/// <summary>
/// İzin kataloğu — kod tarafında sabit tanımlı (Fleetbase'in <c>create-permissions</c> seed'inin
/// karşılığı). Seed <see cref="Catalog"/>'dan <c>Permission</c> satırlarını üretir; endpoint'ler
/// <c>.RequireAuthorization(Permissions.Xxx)</c> ile bu sabitlere referans verir.
/// Faz 2'de Fleet-Ops kaynakları (order, driver, place, zone…) eklendikçe genişler.
/// </summary>
public static class Permissions
{
    /// <summary>
    /// İzinlerin taşındığı claim tipi. Hem ASP.NET Identity rol claim'i olarak saklanır
    /// (<c>role_claims</c>) hem de login'de principal'a bu tiple basılır. Tek doğruluk kaynağı —
    /// factory/handler/seed/query hepsi bunu kullanır.
    /// </summary>
    public const string ClaimType = "Permission";

    /// <summary>Süperadmin — tüm yetkiler.</summary>
    public const string All = "*:*:*";

    // ── Şirket ayarları ───────────────────────────────────────────────────────
    // Görüntüleme yönetici için de açık: unvan ve VKN'yi görmek günlük işin parçası.
    // Değiştirme yalnızca sahipte — yasal unvan ve VKN faturaya, e-İrsaliyeye ve
    // U-ETDS bildirimine birebir geçiyor, saat dilimi ise bütün belgelerdeki saatleri
    // kaydırıyor. Bunlar şirketin kimliğine dair kararlar, operasyonel ayar değil.
    public const string CompanyViewSettings = "company:view:settings";
    public const string CompanyManageSettings = "company:manage:settings";

    // ── Müşteri talepleri ─────────────────────────────────────────────────────
    // Portaldan gelen taşıma talepleri; operasyonun günlük işi.
    public const string RequestsListRequest = "requests:list:request";
    public const string RequestsManageRequest = "requests:manage:request";

    // ── IAM ──────────────────────────────────────────────────────────────────
    public const string IamListRole = "iam:list:role";
    public const string IamManageRole = "iam:manage:role";
    public const string IamListPermission = "iam:list:permission";
    public const string IamListUser = "iam:list:user";
    public const string IamManageUser = "iam:manage:user";

    // ── Geliştirici platformu ──────────────────────────────────────────────────
    public const string DevelopersListApiKey = "developers:list:api-key";
    public const string DevelopersManageApiKey = "developers:manage:api-key";

    // ── Dosyalar ───────────────────────────────────────────────────────────────
    public const string FilesListFile = "files:list:file";
    public const string FilesUploadFile = "files:upload:file";
    public const string FilesDeleteFile = "files:delete:file";

    // ── Fleet-Ops ──────────────────────────────────────────────────────────────
    /// <summary>Tüm Fleet-Ops yetkileri (operasyon yöneticisi kısayolu).</summary>
    public const string FleetOpsAll = "fleet-ops:*:*";

    public const string FleetOpsListVehicle = "fleet-ops:list:vehicle";
    public const string FleetOpsViewVehicle = "fleet-ops:view:vehicle";
    public const string FleetOpsCreateVehicle = "fleet-ops:create:vehicle";
    public const string FleetOpsUpdateVehicle = "fleet-ops:update:vehicle";
    public const string FleetOpsDeleteVehicle = "fleet-ops:delete:vehicle";

    public const string FleetOpsListPlace = "fleet-ops:list:place";
    public const string FleetOpsViewPlace = "fleet-ops:view:place";
    public const string FleetOpsCreatePlace = "fleet-ops:create:place";
    public const string FleetOpsUpdatePlace = "fleet-ops:update:place";
    public const string FleetOpsDeletePlace = "fleet-ops:delete:place";

    public const string FleetOpsListZone = "fleet-ops:list:zone";
    public const string FleetOpsCreateZone = "fleet-ops:create:zone";
    public const string FleetOpsDeleteZone = "fleet-ops:delete:zone";

    public const string FleetOpsListServiceArea = "fleet-ops:list:service-area";
    public const string FleetOpsCreateServiceArea = "fleet-ops:create:service-area";

    /// <summary>
    /// Hizmet alanını düzenleme. Katalogda yoktu: alan oluşturulup silinebiliyor ama
    /// adı ya da rengi değiştirilemiyordu.
    /// </summary>
    public const string FleetOpsUpdateServiceArea = "fleet-ops:update:service-area";
    public const string FleetOpsDeleteServiceArea = "fleet-ops:delete:service-area";

    public const string FleetOpsListContact = "fleet-ops:list:contact";
    public const string FleetOpsViewContact = "fleet-ops:view:contact";
    public const string FleetOpsCreateContact = "fleet-ops:create:contact";
    public const string FleetOpsUpdateContact = "fleet-ops:update:contact";
    public const string FleetOpsDeleteContact = "fleet-ops:delete:contact";

    public const string FleetOpsListVendor = "fleet-ops:list:vendor";
    public const string FleetOpsViewVendor = "fleet-ops:view:vendor";
    public const string FleetOpsCreateVendor = "fleet-ops:create:vendor";
    public const string FleetOpsUpdateVendor = "fleet-ops:update:vendor";
    public const string FleetOpsDeleteVendor = "fleet-ops:delete:vendor";

    public const string FleetOpsListDriver = "fleet-ops:list:driver";
    public const string FleetOpsViewDriver = "fleet-ops:view:driver";
    public const string FleetOpsCreateDriver = "fleet-ops:create:driver";
    public const string FleetOpsUpdateDriver = "fleet-ops:update:driver";
    public const string FleetOpsDeleteDriver = "fleet-ops:delete:driver";

    public const string FleetOpsListFleet = "fleet-ops:list:fleet";
    public const string FleetOpsViewFleet = "fleet-ops:view:fleet";
    public const string FleetOpsCreateFleet = "fleet-ops:create:fleet";
    public const string FleetOpsUpdateFleet = "fleet-ops:update:fleet";
    public const string FleetOpsDeleteFleet = "fleet-ops:delete:fleet";

    public const string FleetOpsListOrder = "fleet-ops:list:order";
    public const string FleetOpsViewOrder = "fleet-ops:view:order";
    public const string FleetOpsCreateOrder = "fleet-ops:create:order";
    public const string FleetOpsUpdateOrder = "fleet-ops:update:order";
    public const string FleetOpsCancelOrder = "fleet-ops:cancel:order";
    public const string FleetOpsDispatchOrder = "fleet-ops:dispatch:order";
    public const string FleetOpsAssignOrder = "fleet-ops:assign:order";

    public const string FleetOpsListOrderConfig = "fleet-ops:list:order-config";
    public const string FleetOpsManageOrderConfig = "fleet-ops:manage:order-config";

    public const string FleetOpsListServiceRate = "fleet-ops:list:service-rate";
    public const string FleetOpsViewServiceRate = "fleet-ops:view:service-rate";
    public const string FleetOpsCreateServiceRate = "fleet-ops:create:service-rate";
    public const string FleetOpsUpdateServiceRate = "fleet-ops:update:service-rate";
    public const string FleetOpsDeleteServiceRate = "fleet-ops:delete:service-rate";
    public const string FleetOpsQuoteService = "fleet-ops:quote:service";

    public const string FleetOpsOptimizeOrder = "fleet-ops:optimize:order";
    public const string FleetOpsListManifest = "fleet-ops:list:manifest";
    public const string FleetOpsViewManifest = "fleet-ops:view:manifest";
    public const string FleetOpsManageManifest = "fleet-ops:manage:manifest";

    public const string FleetOpsListFuelReport = "fleet-ops:list:fuel-report";
    public const string FleetOpsCreateFuelReport = "fleet-ops:create:fuel-report";

    /// <summary>Fişten yanlış girilen litre/tutar/kilometre düzeltmesi. Katalogda yoktu.</summary>
    public const string FleetOpsUpdateFuelReport = "fleet-ops:update:fuel-report";
    public const string FleetOpsDeleteFuelReport = "fleet-ops:delete:fuel-report";

    public const string FleetOpsListIssue = "fleet-ops:list:issue";
    public const string FleetOpsCreateIssue = "fleet-ops:create:issue";
    public const string FleetOpsManageIssue = "fleet-ops:manage:issue";

    /// <summary>
    /// Arıza kaydını silme. Katalogda yoktu; manage'den ayrı tutuluyor çünkü o durum
    /// yürütmek (işleme al, çöz), bu ise kaydı ortadan kaldırmak.
    /// </summary>
    public const string FleetOpsDeleteIssue = "fleet-ops:delete:issue";

    public const string FleetOpsListMaintenance = "fleet-ops:list:maintenance";
    public const string FleetOpsCreateMaintenance = "fleet-ops:create:maintenance";
    public const string FleetOpsManageMaintenance = "fleet-ops:manage:maintenance";

    /// <summary>Bakım kaydını silme. Katalogda yoktu; manage durum yürütmek içindir.</summary>
    public const string FleetOpsDeleteMaintenance = "fleet-ops:delete:maintenance";

    public const string FleetOpsViewAnalytics = "fleet-ops:view:analytics";

    // ── Storefront (Faz 4) ──────────────────────────────────────────────────────
    /// <summary>Tüm Storefront yetkileri (mağaza yöneticisi kısayolu).</summary>
    public const string StorefrontAll = "storefront:*:*";

    public const string StorefrontListStore = "storefront:list:store";
    public const string StorefrontViewStore = "storefront:view:store";
    public const string StorefrontCreateStore = "storefront:create:store";
    public const string StorefrontUpdateStore = "storefront:update:store";
    public const string StorefrontDeleteStore = "storefront:delete:store";

    /// <summary>
    /// Kampanya tanımlamak doğrudan ciroyu etkiler; ürün listeleyebilen herkesin
    /// indirim yazabilmesi gerekmez.
    /// </summary>
    public const string StorefrontListDiscount = "storefront:list:discount";
    public const string StorefrontManageDiscount = "storefront:manage:discount";

    public const string StorefrontListProduct = "storefront:list:product";
    public const string StorefrontViewProduct = "storefront:view:product";
    public const string StorefrontCreateProduct = "storefront:create:product";
    public const string StorefrontUpdateProduct = "storefront:update:product";
    public const string StorefrontDeleteProduct = "storefront:delete:product";

    public const string StorefrontListCategory = "storefront:list:category";
    public const string StorefrontManageCategory = "storefront:manage:category";

    public const string StorefrontListGateway = "storefront:list:gateway";
    public const string StorefrontManageGateway = "storefront:manage:gateway";

    public const string StorefrontListCheckout = "storefront:list:checkout";
    public const string StorefrontViewAnalytics = "storefront:view:analytics";

    // ── Ledger / muhasebe (Faz 5) ───────────────────────────────────────────────
    /// <summary>Tüm muhasebe yetkileri (mali işler yöneticisi kısayolu).</summary>
    public const string LedgerAll = "ledger:*:*";

    public const string LedgerListAccount = "ledger:list:account";
    public const string LedgerManageAccount = "ledger:manage:account";

    public const string LedgerListJournal = "ledger:list:journal";
    public const string LedgerCreateJournal = "ledger:create:journal";

    public const string LedgerListInvoice = "ledger:list:invoice";
    public const string LedgerViewInvoice = "ledger:view:invoice";
    public const string LedgerCreateInvoice = "ledger:create:invoice";
    public const string LedgerManageInvoice = "ledger:manage:invoice";

    public const string LedgerListWallet = "ledger:list:wallet";
    public const string LedgerManageWallet = "ledger:manage:wallet";

    public const string LedgerViewReport = "ledger:view:report";
    public const string LedgerSendEInvoice = "ledger:send:e-invoice";

    // ── e-İrsaliye (Adım 1) ─────────────────────────────────────────────────────
    /// <summary>Tüm irsaliye yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string DespatchAll = "despatch:*:*";

    public const string DespatchListAdvice = "despatch:list:advice";
    public const string DespatchCreateAdvice = "despatch:create:advice";
    public const string DespatchManageAdvice = "despatch:manage:advice";
    public const string DespatchSendAdvice = "despatch:send:advice";

    // ── Ek hizmet ücretleri ve yakıt farkı (Adım 2) ─────────────────────────────
    /// <summary>Tüm ücretlendirme yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string ChargesAll = "charges:*:*";

    public const string ChargesListTariff = "charges:list:tariff";
    public const string ChargesManageTariff = "charges:manage:tariff";
    public const string ChargesListCharge = "charges:list:charge";
    public const string ChargesManageCharge = "charges:manage:charge";

    // ── Randevu ve gecikme (Adım 4) ─────────────────────────────────────────────
    /// <summary>Tüm gecikme yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string DelaysAll = "delays:*:*";

    public const string DelaysListDelay = "delays:list:delay";
    public const string DelaysManageDelay = "delays:manage:delay";

    /// <summary>
    /// Kusur atama ayrı bir yetki: gecikmenin kime yazılacağı ceza ve tazminat doğurur,
    /// sahadaki herkesin verebileceği bir karar değildir.
    /// </summary>
    public const string DelaysAssignFault = "delays:assign:fault";

    // ── Taşıyıcı hakedişi (Adım 5) ──────────────────────────────────────────────
    /// <summary>Tüm hakediş yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string SettlementsAll = "settlements:*:*";

    public const string SettlementsListSettlement = "settlements:list:settlement";
    public const string SettlementsManageSettlement = "settlements:manage:settlement";

    /// <summary>
    /// Onay ve ödeme ayrı yetki: ikisi de muhasebeye yazar (gider tahakkuku ve kasa çıkışı),
    /// taslak hazırlamakla aynı sorumluluk değildir.
    /// </summary>
    public const string SettlementsApproveSettlement = "settlements:approve:settlement";

    // ── Depo ve satın alma (Faz 5) ──────────────────────────────────────────────
    /// <summary>Tüm depo yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string InventoryAll = "inventory:*:*";

    public const string InventoryListStock = "inventory:list:stock";
    public const string InventoryManageStock = "inventory:manage:stock";

    /// <summary>
    /// Depo ve stok kartı tanımları — ekleme, düzenleme, silme.
    ///
    /// <para><c>manage:stock</c>'tan ayrı: o günlük depo işi (mal kabul, çıkış, sayım),
    /// bu ise ana veriyi değiştirmek. Depo görevlisinin mal kabul etmesi gerekir ama deponun
    /// kendisini silmesi gerekmez.</para>
    /// </summary>
    public const string InventoryManageCatalog = "inventory:manage:catalog";

    // ── İnsan kaynakları (Faz 4) ────────────────────────────────────────────────
    /// <summary>Tüm İK yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string HrAll = "hr:*:*";

    public const string HrListEmployee = "hr:list:employee";
    public const string HrManageEmployee = "hr:manage:employee";

    /// <summary>
    /// İzin onayı ayrı yetki: kendi iznini onaylayabilen bir yönetici kontrolü ortadan
    /// kaldırır.
    /// </summary>
    public const string HrApproveLeave = "hr:approve:leave";

    // ── Masraf fişi ve avans (Faz 1/5) ──────────────────────────────────────────
    /// <summary>Tüm masraf yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string ExpenseAll = "expense:*:*";

    public const string ExpenseListClaim = "expense:list:claim";
    public const string ExpenseManageClaim = "expense:manage:claim";

    /// <summary>
    /// Onay ayrı yetki: fişi girenle onaylayanın aynı kişi olmaması muhasebenin temel
    /// kontrolüdür.
    /// </summary>
    public const string ExpenseApproveClaim = "expense:approve:claim";

    public const string ExpenseManageAdvance = "expense:manage:advance";

    // ── Sefer kârlılığı (Adım 6) ────────────────────────────────────────────────
    /// <summary>Tüm kârlılık yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string ProfitAll = "profit:*:*";

    public const string ProfitListExpense = "profit:list:expense";
    public const string ProfitManageExpense = "profit:manage:expense";
    public const string ProfitManageStandard = "profit:manage:standard";

    /// <summary>
    /// Kâr/zarar raporu ayrı yetki: marjlar ticari sırdır, gider girebilen herkesin
    /// görmesi gerekmez.
    /// </summary>
    public const string ProfitViewReport = "profit:view:report";

    // ── Bildirim (Adım 8) ───────────────────────────────────────────────────────
    /// <summary>Tüm bildirim yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string NotificationsAll = "notifications:*:*";

    public const string NotificationsListNotification = "notifications:list:notification";

    /// <summary>
    /// Elle gönderim ayrı yetki: SMS ücretlidir ve müşteriye doğrudan ulaşır, listeyi
    /// görebilen herkesin tetikleyebilmesi gerekmez.
    /// </summary>
    public const string NotificationsSendNotification = "notifications:send:notification";

    public const string NotificationsManageTemplate = "notifications:manage:template";
    public const string NotificationsManagePreference = "notifications:manage:preference";

    // ── Denetim izi ─────────────────────────────────────────────────────────────
    /// <summary>
    /// Değişiklik kayıtlarını görüntüleme. İz başka kullanıcıların yaptığı işleri
    /// gösterdiği için dar tutulur — yönetici ve sahip dışında verilmez.
    /// </summary>
    public const string AuditViewTrail = "audit:view:trail";

    // ── Sürücü–operasyon sohbeti ────────────────────────────────────────────────
    /// <summary>Tüm sohbet yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string ChatAll = "chat:*:*";

    public const string ChatListConversation = "chat:list:conversation";

    /// <summary>Mesaj yazma; sürücü rolüne de verilir — sahadaki taraf o.</summary>
    public const string ChatSendMessage = "chat:send:message";

    // ── Rapor dışa aktarma ──────────────────────────────────────────────────────
    /// <summary>
    /// Rapor indirme. Ciro, marj ve tahsilat bilgisi taşıdığı için ayrı yetki:
    /// operasyonu yürüten herkesin kâr tablosunu indirmesi gerekmez.
    /// </summary>
    public const string ReportsExportReport = "reports:export:report";

    // ── Barkod ile teslim doğrulama ─────────────────────────────────────────────
    /// <summary>Tüm okutma yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string ScansAll = "scans:*:*";

    /// <summary>
    /// Okutma sürücünün işi; sürücünün sipariş güncelleme yetkisi olmadığı için ayrı
    /// bir izin ailesi açıldı.
    /// </summary>
    public const string ScansRecordScan = "scans:record:scan";

    public const string ScansListScan = "scans:list:scan";

    // ── Sevkiyat istisnası ──────────────────────────────────────────────────────
    /// <summary>Tüm istisna yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string ExceptionsAll = "exceptions:*:*";

    public const string ExceptionsListException = "exceptions:list:exception";

    /// <summary>Sahadan bildirim — sürücü ve operatör yapabilir.</summary>
    public const string ExceptionsReportException = "exceptions:report:exception";

    /// <summary>
    /// Sorumluluk atama ve tazminat kapatma ayrı yetki: ikisi de para doğurur.
    /// </summary>
    public const string ExceptionsManageException = "exceptions:manage:exception";

    // ── Cari risk ───────────────────────────────────────────────────────────────
    /// <summary>Tüm cari risk yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string CreditAll = "credit:*:*";

    public const string CreditListCredit = "credit:list:credit";

    /// <summary>
    /// Limit belirleme ayrı yetki: limiti yükselten kişi tahsilat riskini üstlenmiş olur.
    /// </summary>
    public const string CreditManageCredit = "credit:manage:credit";

    // ── Navlun tarife matrisi ───────────────────────────────────────────────────
    /// <summary>Tüm navlun tarifesi yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string FreightAll = "freight:*:*";

    public const string FreightListTariff = "freight:list:tariff";

    /// <summary>
    /// Tarife tanımlama ayrı yetki: fiyat matrisini değiştiren kişi doğrudan cironun
    /// üzerine yazar, teklif alabilen herkesin yapabileceği bir iş değildir.
    /// </summary>
    public const string FreightManageTariff = "freight:manage:tariff";

    public const string FreightQuoteTariff = "freight:quote:tariff";

    // ── Webhook ve uyarı motoru (Adım 9) ────────────────────────────────────────
    /// <summary>Tüm webhook yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string WebhooksAll = "webhooks:*:*";

    public const string WebhooksListEndpoint = "webhooks:list:endpoint";

    /// <summary>
    /// Uç tanımlama ayrı yetki: webhook operasyon verisini dışarı akıtır, adresi
    /// belirleyen kişi veriyi nereye göndereceğimize karar vermiş olur.
    /// </summary>
    public const string WebhooksManageEndpoint = "webhooks:manage:endpoint";

    public const string WebhooksListDelivery = "webhooks:list:delivery";
    public const string WebhooksRedeliverDelivery = "webhooks:redeliver:delivery";

    /// <summary>Tüm uyarı yetkileri (joker) — yönetici rolüne verilir.</summary>
    public const string AlertsAll = "alerts:*:*";

    public const string AlertsListAlert = "alerts:list:alert";
    public const string AlertsManageAlert = "alerts:manage:alert";
    public const string AlertsManageRule = "alerts:manage:rule";

    // ── AI Copilot (Faz 6) ──────────────────────────────────────────────────────
    /// <summary>Copilot'u kullanabilme. Copilot ayrıca kullanıcının DİĞER izinleriyle sınırlıdır —
    /// bu izin yalnızca asistanın açılmasını sağlar, veri erişimini genişletmez.</summary>
    public const string AiUseCopilot = "ai:use:copilot";

    /// <summary>Copilot denetim izini (hangi yetenek çalıştı) görüntüleme.</summary>
    public const string AiViewAudit = "ai:view:audit";

    /// <summary>
    /// Yapay zekâ destekli raporlamayı kullanabilme.
    ///
    /// <para>Bu izin yalnızca ekranı açar. Hangi veri kümesinin sorgulanabileceği kullanıcının
    /// DİĞER izinlerine bağlıdır: fatura kümesi <c>ledger:list:invoice</c>, sipariş kümesi
    /// <c>fleet-ops:list:order</c> ister. Rapor ekranı bir yetki genişletmesi değildir.</para>
    /// </summary>
    public const string AiUseReporting = "ai:use:reporting";

    // ── Yük planlama (Faz 7) ────────────────────────────────────────────────────
    public const string FleetOpsListLoadPlan = "fleet-ops:list:load-plan";
    public const string FleetOpsCreateLoadPlan = "fleet-ops:create:load-plan";
    public const string FleetOpsUpdateLoadPlan = "fleet-ops:update:load-plan";
    public const string FleetOpsDeleteLoadPlan = "fleet-ops:delete:load-plan";

    /// <summary>Seed edilecek tüm izinler. Sabitlerle aynı adları üretir.</summary>
    public static IReadOnlyList<PermissionDefinition> Catalog { get; } =
    [
        new("*", "*", "*", "Tüm yetkiler (süper yönetici)"),

        new("requests", "list", "request", "Müşteri taşıma taleplerini listele"),
        new("requests", "manage", "request", "Talebi siparişe bağla ya da reddet"),

        new("company", "view", "settings", "Şirket ayarlarını görüntüle"),
        new("company", "manage", "settings", "Şirket unvanı, VKN ve saat dilimini değiştir"),

        new("iam", "list", "role", "Rolleri listele"),
        new("iam", "manage", "role", "Rol oluştur, güncelle, sil"),
        new("iam", "list", "permission", "İzin kataloğunu listele"),
        new("iam", "list", "user", "Şirket kullanıcılarını listele"),
        new("iam", "manage", "user", "Kullanıcı davet et ve rol ata"),

        new("developers", "list", "api-key", "API anahtarlarını listele"),
        new("developers", "manage", "api-key", "API anahtarı oluştur ve iptal et"),

        new("files", "list", "file", "Dosyaları listele"),
        new("files", "upload", "file", "Dosya yükle"),
        new("files", "delete", "file", "Dosya sil"),

        new("fleet-ops", "list", "vehicle", "Araçları listele"),
        new("fleet-ops", "view", "vehicle", "Araç detayını görüntüle"),
        new("fleet-ops", "create", "vehicle", "Araç oluştur"),
        new("fleet-ops", "update", "vehicle", "Araç güncelle"),
        new("fleet-ops", "delete", "vehicle", "Araç sil"),

        new("fleet-ops", "list", "place", "Adresleri/konumları listele"),
        new("fleet-ops", "view", "place", "Adres detayını görüntüle"),
        new("fleet-ops", "create", "place", "Adres oluştur"),
        new("fleet-ops", "update", "place", "Adres güncelle"),
        new("fleet-ops", "delete", "place", "Adres sil"),

        new("fleet-ops", "list", "zone", "Bölgeleri (zone) listele"),
        new("fleet-ops", "create", "zone", "Bölge oluştur"),
        new("fleet-ops", "delete", "zone", "Bölge sil"),

        new("fleet-ops", "list", "service-area", "Hizmet alanlarını listele"),
        new("fleet-ops", "create", "service-area", "Hizmet alanı oluştur"),
        new("fleet-ops", "update", "service-area", "Hizmet alanını düzenle"),
        new("fleet-ops", "delete", "service-area", "Hizmet alanı sil"),

        new("fleet-ops", "list", "service-rate", "Tarifeleri listele"),
        new("fleet-ops", "view", "service-rate", "Tarife detayını görüntüle"),
        new("fleet-ops", "create", "service-rate", "Tarife oluştur"),
        new("fleet-ops", "delete", "service-rate", "Tarife sil"),
        new("fleet-ops", "quote", "service", "Fiyat teklifi hesapla"),

        new("fleet-ops", "optimize", "order", "Siparişleri optimize et ve sefer planı oluştur"),
        new("fleet-ops", "list", "manifest", "Sefer planlarını listele"),
        new("fleet-ops", "view", "manifest", "Sefer planı detayını görüntüle"),
        new("fleet-ops", "manage", "manifest", "Sefer planını başlat/tamamla/iptal ve durak işaretle"),

        new("fleet-ops", "list", "fuel-report", "Yakıt raporlarını listele"),
        new("fleet-ops", "create", "fuel-report", "Yakıt raporu oluştur"),
        new("fleet-ops", "update", "fuel-report", "Yakıt raporunu düzelt"),
        new("fleet-ops", "delete", "fuel-report", "Yakıt raporu sil"),

        new("fleet-ops", "list", "issue", "Arızaları listele"),
        new("fleet-ops", "create", "issue", "Arıza bildir"),
        new("fleet-ops", "manage", "issue", "Arıza durumunu güncelle/çöz"),
        new("fleet-ops", "delete", "issue", "Arıza kaydını sil"),

        new("fleet-ops", "list", "maintenance", "Bakımları listele"),
        new("fleet-ops", "create", "maintenance", "Bakım kaydı oluştur"),
        new("fleet-ops", "delete", "maintenance", "Bakım kaydını sil"),
        new("fleet-ops", "manage", "maintenance", "Bakım durumunu güncelle/tamamla"),

        new("fleet-ops", "view", "analytics", "Operasyon özet metriklerini görüntüle"),

        new("fleet-ops", "list", "contact", "Kişileri/müşterileri listele"),
        new("fleet-ops", "view", "contact", "Kişi detayını görüntüle"),
        new("fleet-ops", "create", "contact", "Kişi oluştur"),
        new("fleet-ops", "update", "contact", "Kişi güncelle"),
        new("fleet-ops", "delete", "contact", "Kişi sil"),

        new("fleet-ops", "list", "vendor", "Tedarikçileri/taşıyıcıları listele"),
        new("fleet-ops", "view", "vendor", "Tedarikçi detayını görüntüle"),
        new("fleet-ops", "create", "vendor", "Tedarikçi oluştur"),
        new("fleet-ops", "update", "vendor", "Tedarikçi güncelle"),
        new("fleet-ops", "delete", "vendor", "Tedarikçi sil"),

        new("fleet-ops", "list", "driver", "Sürücüleri listele"),
        new("fleet-ops", "view", "driver", "Sürücü detayını görüntüle"),
        new("fleet-ops", "create", "driver", "Sürücü oluştur"),
        new("fleet-ops", "update", "driver", "Sürücü güncelle"),
        new("fleet-ops", "delete", "driver", "Sürücü sil"),

        new("fleet-ops", "list", "fleet", "Filoları listele"),
        new("fleet-ops", "view", "fleet", "Filo detayını görüntüle"),
        new("fleet-ops", "create", "fleet", "Filo oluştur"),
        new("fleet-ops", "update", "fleet", "Filo güncelle"),
        new("fleet-ops", "delete", "fleet", "Filo sil"),

        new("fleet-ops", "list", "order", "Siparişleri listele"),
        new("fleet-ops", "view", "order", "Sipariş detayını görüntüle"),
        new("fleet-ops", "create", "order", "Sipariş oluştur"),
        new("fleet-ops", "update", "order", "Sipariş güncelle"),
        new("fleet-ops", "cancel", "order", "Sipariş iptal et"),
        new("fleet-ops", "dispatch", "order", "Sipariş sevk et"),
        new("fleet-ops", "assign", "order", "Siparişe sürücü/araç ata"),

        new("fleet-ops", "list", "order-config", "Sipariş yapılandırmalarını listele"),
        new("fleet-ops", "manage", "order-config", "Sipariş yapılandırması oluştur/güncelle/sil"),

        new("storefront", "list", "store", "Mağazaları listele"),
        new("storefront", "view", "store", "Mağaza detayını görüntüle"),
        new("storefront", "create", "store", "Mağaza oluştur"),
        new("storefront", "update", "store", "Mağaza güncelle"),
        new("storefront", "delete", "store", "Mağaza sil"),

        new("storefront", "list", "product", "Ürünleri listele"),
        new("storefront", "view", "product", "Ürün detayını görüntüle"),
        new("storefront", "create", "product", "Ürün oluştur"),
        new("storefront", "update", "product", "Ürün güncelle"),
        new("storefront", "delete", "product", "Ürün sil"),

        new("storefront", "list", "category", "Kategorileri listele"),
        new("storefront", "manage", "category", "Kategori oluştur/güncelle/sil"),

        new("storefront", "list", "gateway", "Ödeme geçitlerini listele"),
        new("storefront", "manage", "gateway", "Ödeme geçidi oluştur/güncelle/sil"),

        new("storefront", "list", "checkout", "Ödeme/checkout kayıtlarını listele"),
        new("storefront", "view", "analytics", "Mağaza özet metriklerini görüntüle"),

        new("ledger", "list", "account", "Hesap planını listele"),
        new("ledger", "manage", "account", "Hesap oluştur/güncelle ve bakiye mutabakatı"),

        new("ledger", "list", "journal", "Yevmiye kayıtlarını listele"),
        new("ledger", "create", "journal", "Elle yevmiye kaydı gir"),

        new("ledger", "list", "invoice", "Faturaları listele"),
        new("ledger", "view", "invoice", "Fatura detayını görüntüle"),
        new("ledger", "create", "invoice", "Fatura kes"),
        new("ledger", "manage", "invoice", "Tahsilat işle, gelir tahakkuk ettir, iptal et"),

        new("ledger", "list", "wallet", "Cüzdanları listele"),
        new("ledger", "manage", "wallet", "Cüzdan işlemleri (yatırma/çekme/transfer/dondurma)"),

        new("ledger", "view", "report", "Mali raporları görüntüle"),
        new("ledger", "send", "e-invoice", "e-Fatura / e-Arşiv gönder"),

        new("despatch", "list", "advice", "İrsaliyeleri listele"),
        new("despatch", "create", "advice", "Sevk irsaliyesi düzenle"),
        new("despatch", "manage", "advice", "İrsaliye taşıma bilgisini güncelle, iptal et"),
        new("despatch", "send", "advice", "e-İrsaliyeyi GİB'e gönder"),

        new("charges", "list", "tariff", "Ek hizmet ve yakıt farkı tarifelerini listele"),
        new("charges", "manage", "tariff", "Ek hizmet tarifesi ve yakıt farkı kademesi tanımla"),
        new("charges", "list", "charge", "Siparişin ek ücret kalemlerini görüntüle"),
        new("charges", "manage", "charge", "Ek ücret ekle, düzenle, faturaya dâhil et"),

        new("delays", "list", "delay", "Gecikmeleri ve randevu performansını görüntüle"),
        new("delays", "manage", "delay", "Randevu belirle, varış/ayrılış damgala, gecikme hesapla"),
        new("delays", "assign", "fault", "Gecikmenin sorumlusunu belirle"),

        new("settlements", "list", "settlement", "Taşıyıcı hakedişlerini görüntüle"),
        new("settlements", "manage", "settlement", "Hakediş taslağı üret, satır ekle/çıkar, iptal et"),
        new("settlements", "approve", "settlement", "Hakedişi onayla ve ödeme işle"),

        new("inventory", "list", "stock", "Depo ve stok durumunu görüntüle"),
        new("inventory", "manage", "stock", "Stok girişi, çıkışı, transfer ve sayım"),
        new("inventory", "manage", "catalog", "Depo ve stok kartı tanımları (ekle, düzenle, sil)"),

        new("hr", "list", "employee", "Personel kartlarını ve izin bakiyelerini görüntüle"),
        new("hr", "manage", "employee", "Personel kartı aç, güncelle, ayrılış işle"),
        new("hr", "approve", "leave", "İzin taleplerini onayla ve reddet"),

        new("expense", "list", "claim", "Masraf fişlerini ve avansları görüntüle"),
        new("expense", "manage", "claim", "Masraf fişi oluştur, düzenle, onaya gönder"),
        new("expense", "approve", "claim", "Masraf fişini onayla, reddet ve geri ödemesini yap"),
        new("expense", "manage", "advance", "Personel/yol avansı ver ve iade al"),

        new("profit", "list", "expense", "Sefer giderlerini ve standart maliyetleri görüntüle"),
        new("profit", "manage", "expense", "Sefere gider ekle ve sil"),
        new("profit", "manage", "standard", "Güzergâh standart maliyeti tanımla"),
        new("profit", "view", "report", "Sefer kâr/zarar raporunu görüntüle"),

        new("notifications", "list", "notification", "Bildirim geçmişini görüntüle"),
        new("notifications", "send", "notification", "Elle bildirim gönder ve başarısızları yeniden dene"),
        new("notifications", "manage", "template", "Bildirim şablonlarını düzenle"),
        new("notifications", "manage", "preference", "Kanal tercihlerini (e-posta/SMS/uygulama içi) değiştir"),

        new("audit", "view", "trail", "Değişiklik (denetim) kayıtlarını görüntüle"),

        new("chat", "list", "conversation", "Sürücü sohbetlerini görüntüle"),
        new("chat", "send", "message", "Sürücüye mesaj yaz, konuşmayı kapat/aç"),

        new("storefront", "list", "discount", "Kuponları ve kampanya etkisini görüntüle"),
        new("storefront", "manage", "discount", "Kupon tanımla, güncelle, kapat"),

        new("reports", "export", "report", "Lojistik raporlarını Excel/PDF indir"),

        new("scans", "record", "scan", "Koli barkodu okut"),
        new("scans", "list", "scan", "Okutma geçmişini ve mutabakatı görüntüle"),

        new("exceptions", "list", "exception", "Sevkiyat istisnalarını görüntüle"),
        new("exceptions", "report", "exception", "Sahadan istisna bildir"),
        new("exceptions", "manage", "exception", "Sorumluluk ata, tazminatı kapat ya da reddet"),

        new("credit", "list", "credit", "Cari risk tablosunu görüntüle"),
        new("credit", "manage", "credit", "Kredi limiti, vade ve tahsilat durumu belirle"),

        new("freight", "list", "tariff", "Navlun tarifelerini görüntüle"),
        new("freight", "manage", "tariff", "Navlun tarifesi, güzergâh ve kademe tanımla"),
        new("freight", "quote", "tariff", "Tarifeden navlun fiyatı sorgula"),

        new("webhooks", "list", "endpoint", "Webhook uçlarını görüntüle"),
        new("webhooks", "manage", "endpoint", "Webhook ucu tanımla, sırrı döndür, kapat"),
        new("webhooks", "list", "delivery", "Gönderim geçmişini ve gövdeyi görüntüle"),
        new("webhooks", "redeliver", "delivery", "Başarısız gönderimi yeniden kuyruğa al"),

        new("alerts", "list", "alert", "Uyarıları ve kuralları görüntüle"),
        new("alerts", "manage", "alert", "Uyarıyı üstlen ve kapat"),
        new("alerts", "manage", "rule", "Uyarı kuralı ve eşiklerini tanımla"),

        new("ai", "use", "copilot", "Operasyon asistanını kullan"),
        new("ai", "view", "audit", "Asistan denetim izini görüntüle"),
        new("ai", "use", "reporting", "Yapay zekâ destekli raporlamayı kullan"),

        new("fleet-ops", "list", "load-plan", "Yükleme planlarını listele"),
        new("fleet-ops", "create", "load-plan", "Yükleme planı oluştur"),
        new("fleet-ops", "update", "load-plan", "Yükleme planında parça taşı/döndür"),
        new("fleet-ops", "delete", "load-plan", "Yükleme planı sil"),
    ];
}
