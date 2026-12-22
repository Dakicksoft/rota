namespace Rota.Application.Common.Interfaces;

/// <summary>
/// Represents the application database context interface.
/// </summary>
public interface IApplicationDbContext
{
    DbSet<ApiCallLog> ApiCallLogs { get; set; }

    DbSet<ApiKey> ApiKeys { get; set; }

    DbSet<AuditTrail> AuditTrails { get; set; }

    DbSet<Company> Companies { get; set; }

    DbSet<CompanyUser> CompanyUsers { get; set; }

    DbSet<Invite> Invites { get; set; }

    // ── IAM: ASP.NET Identity rolleri; izinler = rol claim'leri (ClaimType "Permission") ──
    DbSet<Rota.Domain.Identities.ApplicationRole> Roles { get; set; }

    DbSet<Rota.Domain.Identities.ApplicationRoleClaim> RoleClaims { get; set; }

    DbSet<StoredFile> Files { get; set; }

    /// <summary>Dosya içeriği — meta veriden ayrı tabloda, liste sorguları blob çekmesin diye.</summary>
    DbSet<FileUpload> FileUploads { get; set; }

    // ── Fleet-Ops ───────────────────────────────────────────────────────────────
    DbSet<Vehicle> Vehicles { get; set; }

    DbSet<Place> Places { get; set; }

    DbSet<ServiceArea> ServiceAreas { get; set; }

    DbSet<Zone> Zones { get; set; }

    DbSet<Route> Routes { get; set; }

    DbSet<Position> Positions { get; set; }

    DbSet<GeofenceEventLog> GeofenceEventLogs { get; set; }

    DbSet<Contact> Contacts { get; set; }

    DbSet<Vendor> Vendors { get; set; }

    DbSet<Driver> Drivers { get; set; }

    DbSet<Fleet> Fleets { get; set; }

    DbSet<FleetDriver> FleetDrivers { get; set; }

    DbSet<FleetVehicle> FleetVehicles { get; set; }

    // ── Sipariş domaini (Faz 2c) ────────────────────────────────────────────────
    DbSet<Order> Orders { get; set; }

    /// <summary>Kurumsal müşterinin portaldan gönderdiği taşıma talepleri.</summary>
    DbSet<ShipmentRequest> ShipmentRequests { get; set; }

    DbSet<Payload> Payloads { get; set; }

    DbSet<Parcel> Parcels { get; set; }

    DbSet<Waypoint> Waypoints { get; set; }

    DbSet<OrderConfig> OrderConfigs { get; set; }

    DbSet<TrackingNumber> TrackingNumbers { get; set; }

    DbSet<TrackingStatus> TrackingStatuses { get; set; }

    DbSet<Proof> Proofs { get; set; }

    // ── Fiyatlandırma (Faz 2e) ──────────────────────────────────────────────────
    DbSet<ServiceRate> ServiceRates { get; set; }

    DbSet<ServiceRateFee> ServiceRateFees { get; set; }

    DbSet<ServiceRateParcelFee> ServiceRateParcelFees { get; set; }

    DbSet<ServiceQuote> ServiceQuotes { get; set; }

    DbSet<ServiceQuoteItem> ServiceQuoteItems { get; set; }

    DbSet<PurchaseRate> PurchaseRates { get; set; }

    // ── Orkestrasyon (Faz 2g) ───────────────────────────────────────────────────
    DbSet<Manifest> Manifests { get; set; }

    DbSet<ManifestStop> ManifestStops { get; set; }

    // ── Ek modüller (Faz 2h) ────────────────────────────────────────────────────
    DbSet<FuelReport> FuelReports { get; set; }

    DbSet<Issue> Issues { get; set; }

    DbSet<Maintenance> Maintenances { get; set; }

    // ── Storefront: mağaza & katalog (Faz 4a) ───────────────────────────────────
    DbSet<Category> Categories { get; set; }

    DbSet<Store> Stores { get; set; }

    DbSet<StoreLocation> StoreLocations { get; set; }

    DbSet<StoreHour> StoreHours { get; set; }

    DbSet<Product> Products { get; set; }

    DbSet<ProductVariant> ProductVariants { get; set; }

    DbSet<ProductVariantOption> ProductVariantOptions { get; set; }

    DbSet<ProductAddon> ProductAddons { get; set; }

    DbSet<ProductAddonCategory> ProductAddonCategories { get; set; }

    // ── Storefront: sepet (Faz 4c) ──────────────────────────────────────────────
    DbSet<Cart> Carts { get; set; }

    // ── Storefront: müşteri girişi (Faz 8) ──────────────────────────────────────
    DbSet<CustomerAccount> CustomerAccounts { get; set; }
    DbSet<CustomerSession> CustomerSessions { get; set; }

    // ── Geri bildirim ───────────────────────────────────────────────────────────
    DbSet<Feedback> Feedbacks { get; set; }

    // ── e-İrsaliye (Adım 1) ─────────────────────────────────────────────────────
    DbSet<DespatchAdvice> DespatchAdvices { get; set; }
    DbSet<DespatchAdviceLine> DespatchAdviceLines { get; set; }

    // ── Ek hizmet ücretleri ve yakıt farkı (Adım 2) ─────────────────────────────
    DbSet<AccessorialTariff> AccessorialTariffs { get; set; }
    DbSet<OrderCharge> OrderCharges { get; set; }
    DbSet<FuelSurchargeSchedule> FuelSurchargeSchedules { get; set; }
    DbSet<FuelSurchargeBracket> FuelSurchargeBrackets { get; set; }

    // ── Konsolidasyon (Adım 3) ──────────────────────────────────────────────────
    DbSet<ManifestOrder> ManifestOrders { get; set; }

    // ── Randevu ve gecikme (Adım 4) ─────────────────────────────────────────────
    DbSet<WaypointDelay> WaypointDelays { get; set; }

    // ── Taşıyıcı hakedişi (Adım 5) ──────────────────────────────────────────────
    DbSet<CarrierSettlement> CarrierSettlements { get; set; }

    /// <summary>Cari devirleri — başka programdan taşınan açılış bakiyeleri.</summary>
    DbSet<CurrentAccountOpening> CurrentAccountOpenings { get; set; }

    /// <summary>Cari dekontları — faturaya bağlı olmayan düzeltmeler.</summary>
    DbSet<CurrentAccountAdjustment> CurrentAccountAdjustments { get; set; }
    DbSet<CarrierSettlementLine> CarrierSettlementLines { get; set; }

    // ── Sefer kârlılığı (Adım 6) ────────────────────────────────────────────────
    DbSet<TripExpense> TripExpenses { get; set; }
    DbSet<StandardCost> StandardCosts { get; set; }

    // ── Bildirim (Adım 8) ───────────────────────────────────────────────────────
    DbSet<Notification> Notifications { get; set; }
    DbSet<NotificationTemplate> NotificationTemplates { get; set; }
    DbSet<NotificationPreference> NotificationPreferences { get; set; }

    // ── Banka hesabı ve ekstre ──────────────────────────────────────────────────
    DbSet<BankAccount> BankAccounts { get; set; }
    DbSet<ExchangeRate> ExchangeRates { get; set; }
    DbSet<ExpenseClaim> ExpenseClaims { get; set; }
    DbSet<ExpenseClaimLine> ExpenseClaimLines { get; set; }
    DbSet<CashAdvance> CashAdvances { get; set; }
    DbSet<FixedAsset> FixedAssets { get; set; }
    DbSet<DepreciationEntry> DepreciationEntries { get; set; }
    DbSet<ReconciliationRequest> ReconciliationRequests { get; set; }
    DbSet<ComplianceDocument> ComplianceDocuments { get; set; }
    DbSet<DutyRecord> DutyRecords { get; set; }
    DbSet<Contract> Contracts { get; set; }
    DbSet<ContractTerm> ContractTerms { get; set; }
    DbSet<Employee> Employees { get; set; }
    DbSet<LeaveRequest> LeaveRequests { get; set; }
    DbSet<PayrollParameterSet> PayrollParameterSets { get; set; }
    DbSet<PayrollTaxBracket> PayrollTaxBrackets { get; set; }
    DbSet<Payslip> Payslips { get; set; }
    DbSet<Warehouse> Warehouses { get; set; }
    DbSet<StockItem> StockItems { get; set; }
    DbSet<StockBalance> StockBalances { get; set; }
    DbSet<StockMovement> StockMovements { get; set; }
    DbSet<PurchaseOrder> PurchaseOrders { get; set; }
    DbSet<PurchaseOrderLine> PurchaseOrderLines { get; set; }
    DbSet<BankTransaction> BankTransactions { get; set; }

    // ── Çek ve senet portföyü ───────────────────────────────────────────────────
    DbSet<NegotiableInstrument> NegotiableInstruments { get; set; }

    // ── Sürücü–operasyon sohbeti ────────────────────────────────────────────────
    DbSet<Conversation> Conversations { get; set; }
    DbSet<ConversationMessage> ConversationMessages { get; set; }

    // ── Kupon ve kampanya ───────────────────────────────────────────────────────
    DbSet<Discount> Discounts { get; set; }
    DbSet<DiscountRedemption> DiscountRedemptions { get; set; }

    // ── Harici referans numaraları ──────────────────────────────────────────────
    DbSet<OrderReference> OrderReferences { get; set; }

    // ── Barkod ile teslim doğrulama ─────────────────────────────────────────────
    DbSet<ParcelScan> ParcelScans { get; set; }

    // ── Sevkiyat istisnası ──────────────────────────────────────────────────────
    DbSet<ShipmentException> ShipmentExceptions { get; set; }

    // ── Navlun tarife matrisi ───────────────────────────────────────────────────
    DbSet<FreightTariff> FreightTariffs { get; set; }
    DbSet<FreightLane> FreightLanes { get; set; }
    DbSet<FreightBracket> FreightBrackets { get; set; }

    // ── Webhook ve uyarı motoru (Adım 9) ────────────────────────────────────────
    DbSet<WebhookEndpoint> WebhookEndpoints { get; set; }
    DbSet<WebhookDelivery> WebhookDeliveries { get; set; }
    DbSet<AlertRule> AlertRules { get; set; }
    DbSet<AlertIncident> AlertIncidents { get; set; }

    // ── Storefront: ödeme (Faz 4d) ──────────────────────────────────────────────
    DbSet<Gateway> Gateways { get; set; }

    DbSet<Checkout> Checkouts { get; set; }

    // ── Ledger: muhasebe (Faz 5a) ───────────────────────────────────────────────
    DbSet<LedgerAccount> LedgerAccounts { get; set; }

    /// <summary>Muhasebe dönemleri — kapalı/kilitli aylara kayıt atılmasını engeller.</summary>
    DbSet<AccountingPeriod> AccountingPeriods { get; set; }

    /// <summary>U-ETDS sefer bildirimleri — sefer başına bir kayıt.</summary>
    DbSet<UetdsNotification> UetdsNotifications { get; set; }

    /// <summary>Mal kabul belgeleri — mal kabulün geri alınabilir tek kaydı.</summary>
    DbSet<GoodsReceipt> GoodsReceipts { get; set; }

    DbSet<GoodsReceiptLine> GoodsReceiptLines { get; set; }

    /// <summary>Belge numarası sayaçları — numara hiç geri gitmesin diye ayrı tutulur.</summary>
    DbSet<NumberSequence> NumberSequences { get; set; }

    /// <summary>Resmî tatiller — izin gün hesabı bunları düşer.</summary>
    DbSet<PublicHoliday> PublicHolidays { get; set; }

    /// <summary>Çekici–dorse eşleşme geçmişi.</summary>
    DbSet<VehicleCoupling> VehicleCouplings { get; set; }

    /// <summary>Soğuk zincir sıcaklık ölçümleri — sözleşmesel kanıt.</summary>
    DbSet<TemperatureReading> TemperatureReadings { get; set; }

    /// <summary>Km/süre bazlı periyodik bakım planları.</summary>
    DbSet<MaintenancePlan> MaintenancePlans { get; set; }

    /// <summary>Kurumsal fiyat teklifleri ve satırları.</summary>
    DbSet<Quotation> Quotations { get; set; }

    DbSet<QuotationLine> QuotationLines { get; set; }

    DbSet<LedgerJournal> LedgerJournals { get; set; }

    DbSet<LedgerInvoice> LedgerInvoices { get; set; }

    DbSet<LedgerInvoiceItem> LedgerInvoiceItems { get; set; }

    DbSet<LedgerWallet> LedgerWallets { get; set; }

    DbSet<Transaction> Transactions { get; set; }

    // ── AI Copilot (Faz 6) ──────────────────────────────────────────────────────
    DbSet<AiSession> AiSessions { get; set; }

    DbSet<AiTask> AiTasks { get; set; }

    DbSet<AiTaskStep> AiTaskSteps { get; set; }

    /// <summary>Doğal dille üretilip kaydedilen raporlar.</summary>
    DbSet<SavedReport> SavedReports { get; set; }

    // ── Yük planlama (Faz 7) ────────────────────────────────────────────────────
    DbSet<LoadPlan> LoadPlans { get; set; }

    DbSet<LoadPlanItem> LoadPlanItems { get; set; }

    DbSet<Rota.Domain.Identities.ApplicationUser> Users { get; set; }

    /// <summary>
    /// Saves all changes made in this context to the database.
    /// </summary>
    /// <param name="cancellationToken">A CancellationToken to observe while waiting for the task to complete.</param>
    /// <returns>A task that represents the asynchronous save operation. The task result contains the number of state entries written to the database.</returns>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Çok adımlı bir işlemi tek sınıra alır. <see cref="ITransactionScope.CommitAsync"/>
    /// çağrılmadan kapsam kapanırsa yapılan her şey geri alınır.
    ///
    /// <para><b>Neden gerekli:</b> mal kabul gibi işlemler birden çok
    /// <c>SaveChanges</c> üretiyor (stok hareketi, sipariş satırı, yevmiye). Arada bir
    /// adım düşerse yarısı kalıcı olur ve stokla sipariş birbirinden ayrılır — bu tür
    /// bozulma aylar sonra sayımda ortaya çıkar.</para>
    ///
    /// <para>Zaten açık bir işlem varsa iç içe kapsam ona katılır ve kendi başına
    /// commit etmez; en dıştaki sınır kararı verir.</para>
    /// </summary>
    Task<ITransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default);
}

/// <summary>Bir veritabanı işlem sınırı. Commit edilmeden kapatılırsa geri alınır.</summary>
public interface ITransactionScope : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken = default);
}
