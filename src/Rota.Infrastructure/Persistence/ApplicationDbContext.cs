using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Identities;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Reflection;

namespace Rota.Infrastructure.Persistence;

/// <summary>
/// Represents the application database context.
/// </summary>
public class ApplicationDbContext : IdentityDbContext<
    ApplicationUser, ApplicationRole, Guid,
    ApplicationUserClaim, ApplicationUserRole, ApplicationUserLogin,
    ApplicationRoleClaim, ApplicationUserToken,
    ApplicationUserPasskey>, IApplicationDbContext
{
    private readonly ICurrentUserAccessor? _currentUser;

    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, ICurrentUserAccessor currentUser)
        : base(options)
    {
        _currentUser = currentUser;
    }

    /// <summary>
    /// Aktif şirket (tenant). Çok-kiracılık global query filter bunu kullanır; null ise
    /// (ör. design-time / sistem bağlamı) filtre tüm kayıtları döndürür.
    /// </summary>
    public Guid? CurrentCompanyId => _currentUser?.CompanyId;

    public DbSet<ApiCallLog> ApiCallLogs { get; set; }
    public DbSet<ApiKey> ApiKeys { get; set; }
    public DbSet<AuditTrail> AuditTrails { get; set; }

    // ── Çekirdek / operasyonel ──────────────────────────────────────────────
    public DbSet<Company> Companies { get; set; }
    public DbSet<CompanyUser> CompanyUsers { get; set; }
    public DbSet<Invite> Invites { get; set; }

    // IAM rolleri/izinleri ASP.NET Identity'de: Roles (ApplicationRole) ve RoleClaims
    // (ApplicationRoleClaim, ClaimType "Permission") IdentityDbContext'ten miras alınır.

    public DbSet<StoredFile> Files { get; set; }
    public DbSet<FileUpload> FileUploads { get; set; }

    // ── Fleet-Ops ────────────────────────────────────────────────────────────
    public DbSet<Vehicle> Vehicles { get; set; }
    public DbSet<Place> Places { get; set; }
    public DbSet<ServiceArea> ServiceAreas { get; set; }
    public DbSet<Zone> Zones { get; set; }
    public DbSet<Route> Routes { get; set; }
    public DbSet<Position> Positions { get; set; }
    public DbSet<GeofenceEventLog> GeofenceEventLogs { get; set; }
    public DbSet<Contact> Contacts { get; set; }
    public DbSet<Vendor> Vendors { get; set; }
    public DbSet<Driver> Drivers { get; set; }
    public DbSet<Fleet> Fleets { get; set; }
    public DbSet<FleetDriver> FleetDrivers { get; set; }
    public DbSet<FleetVehicle> FleetVehicles { get; set; }

    // ── Sipariş domaini ─────────────────────────────────────────────────────
    public DbSet<Order> Orders { get; set; }
    public DbSet<ShipmentRequest> ShipmentRequests { get; set; }
    public DbSet<Payload> Payloads { get; set; }
    public DbSet<Parcel> Parcels { get; set; }
    public DbSet<Waypoint> Waypoints { get; set; }
    public DbSet<OrderConfig> OrderConfigs { get; set; }
    public DbSet<TrackingNumber> TrackingNumbers { get; set; }
    public DbSet<TrackingStatus> TrackingStatuses { get; set; }
    public DbSet<Proof> Proofs { get; set; }

    // ── Fiyatlandırma ───────────────────────────────────────────────────────
    public DbSet<ServiceRate> ServiceRates { get; set; }
    public DbSet<ServiceRateFee> ServiceRateFees { get; set; }
    public DbSet<ServiceRateParcelFee> ServiceRateParcelFees { get; set; }
    public DbSet<ServiceQuote> ServiceQuotes { get; set; }
    public DbSet<ServiceQuoteItem> ServiceQuoteItems { get; set; }
    public DbSet<PurchaseRate> PurchaseRates { get; set; }

    // ── Orkestrasyon ────────────────────────────────────────────────────────
    public DbSet<Manifest> Manifests { get; set; }
    public DbSet<ManifestStop> ManifestStops { get; set; }

    // ── Ek modüller ─────────────────────────────────────────────────────────
    public DbSet<FuelReport> FuelReports { get; set; }
    public DbSet<Issue> Issues { get; set; }
    public DbSet<Maintenance> Maintenances { get; set; }

    // ── Storefront: mağaza & katalog ────────────────────────────────────────
    public DbSet<Category> Categories { get; set; }
    public DbSet<Store> Stores { get; set; }
    public DbSet<StoreLocation> StoreLocations { get; set; }
    public DbSet<StoreHour> StoreHours { get; set; }
    public DbSet<Product> Products { get; set; }
    public DbSet<ProductVariant> ProductVariants { get; set; }
    public DbSet<ProductVariantOption> ProductVariantOptions { get; set; }
    public DbSet<ProductAddon> ProductAddons { get; set; }
    public DbSet<ProductAddonCategory> ProductAddonCategories { get; set; }

    // ── Storefront: sepet ───────────────────────────────────────────────────
    public DbSet<Cart> Carts { get; set; }

    // ── Storefront: müşteri girişi ──────────────────────────────────────────
    public DbSet<CustomerAccount> CustomerAccounts { get; set; }
    public DbSet<CustomerSession> CustomerSessions { get; set; }

    // ── Geri bildirim ───────────────────────────────────────────────────────
    public DbSet<Feedback> Feedbacks { get; set; }

    // ── e-İrsaliye ──────────────────────────────────────────────────────────
    public DbSet<DespatchAdvice> DespatchAdvices { get; set; }
    public DbSet<DespatchAdviceLine> DespatchAdviceLines { get; set; }

    // ── Ek hizmet ücretleri ve yakıt farkı ──────────────────────────────────
    public DbSet<AccessorialTariff> AccessorialTariffs { get; set; }
    public DbSet<OrderCharge> OrderCharges { get; set; }
    public DbSet<FuelSurchargeSchedule> FuelSurchargeSchedules { get; set; }
    public DbSet<FuelSurchargeBracket> FuelSurchargeBrackets { get; set; }

    // ── Konsolidasyon ───────────────────────────────────────────────────────
    public DbSet<ManifestOrder> ManifestOrders { get; set; }

    // ── Randevu ve gecikme ──────────────────────────────────────────────────
    public DbSet<WaypointDelay> WaypointDelays { get; set; }

    // ── Taşıyıcı hakedişi ───────────────────────────────────────────────────
    public DbSet<CarrierSettlement> CarrierSettlements { get; set; }
    public DbSet<CurrentAccountOpening> CurrentAccountOpenings { get; set; }
    public DbSet<CurrentAccountAdjustment> CurrentAccountAdjustments { get; set; }
    public DbSet<CarrierSettlementLine> CarrierSettlementLines { get; set; }

    // ── Sefer kârlılığı ─────────────────────────────────────────────────────
    public DbSet<TripExpense> TripExpenses { get; set; }
    public DbSet<StandardCost> StandardCosts { get; set; }

    // ── Bildirim ────────────────────────────────────────────────────────────
    public DbSet<Notification> Notifications { get; set; }
    public DbSet<NotificationTemplate> NotificationTemplates { get; set; }
    public DbSet<NotificationPreference> NotificationPreferences { get; set; }

    // ── Banka hesabı ve ekstre ──────────────────────────────────────────────
    public DbSet<BankAccount> BankAccounts { get; set; }
    public DbSet<ExchangeRate> ExchangeRates { get; set; }
    public DbSet<ExpenseClaim> ExpenseClaims { get; set; }
    public DbSet<ExpenseClaimLine> ExpenseClaimLines { get; set; }
    public DbSet<CashAdvance> CashAdvances { get; set; }
    public DbSet<FixedAsset> FixedAssets { get; set; }
    public DbSet<DepreciationEntry> DepreciationEntries { get; set; }
    public DbSet<ReconciliationRequest> ReconciliationRequests { get; set; }
    public DbSet<ComplianceDocument> ComplianceDocuments { get; set; }
    public DbSet<DutyRecord> DutyRecords { get; set; }
    public DbSet<Contract> Contracts { get; set; }
    public DbSet<ContractTerm> ContractTerms { get; set; }
    public DbSet<Employee> Employees { get; set; }
    public DbSet<LeaveRequest> LeaveRequests { get; set; }
    public DbSet<PayrollParameterSet> PayrollParameterSets { get; set; }
    public DbSet<PayrollTaxBracket> PayrollTaxBrackets { get; set; }
    public DbSet<Payslip> Payslips { get; set; }
    public DbSet<Warehouse> Warehouses { get; set; }
    public DbSet<StockItem> StockItems { get; set; }
    public DbSet<StockBalance> StockBalances { get; set; }
    public DbSet<StockMovement> StockMovements { get; set; }
    public DbSet<PurchaseOrder> PurchaseOrders { get; set; }
    public DbSet<PurchaseOrderLine> PurchaseOrderLines { get; set; }
    public DbSet<BankTransaction> BankTransactions { get; set; }

    // ── Çek ve senet portföyü ───────────────────────────────────────────────
    public DbSet<NegotiableInstrument> NegotiableInstruments { get; set; }

    // ── Sürücü–operasyon sohbeti ────────────────────────────────────────────
    public DbSet<Conversation> Conversations { get; set; }
    public DbSet<ConversationMessage> ConversationMessages { get; set; }

    // ── Kupon ve kampanya ───────────────────────────────────────────────────
    public DbSet<Discount> Discounts { get; set; }
    public DbSet<DiscountRedemption> DiscountRedemptions { get; set; }

    // ── Harici referans numaraları ──────────────────────────────────────────
    public DbSet<OrderReference> OrderReferences { get; set; }

    // ── Barkod ile teslim doğrulama ─────────────────────────────────────────
    public DbSet<ParcelScan> ParcelScans { get; set; }

    // ── Sevkiyat istisnası ──────────────────────────────────────────────────
    public DbSet<ShipmentException> ShipmentExceptions { get; set; }

    // ── Navlun tarife matrisi ───────────────────────────────────────────────
    public DbSet<FreightTariff> FreightTariffs { get; set; }
    public DbSet<FreightLane> FreightLanes { get; set; }
    public DbSet<FreightBracket> FreightBrackets { get; set; }

    // ── Webhook ve uyarı motoru ─────────────────────────────────────────────
    public DbSet<WebhookEndpoint> WebhookEndpoints { get; set; }
    public DbSet<WebhookDelivery> WebhookDeliveries { get; set; }
    public DbSet<AlertRule> AlertRules { get; set; }
    public DbSet<AlertIncident> AlertIncidents { get; set; }

    // ── Storefront: ödeme ───────────────────────────────────────────────────
    public DbSet<Gateway> Gateways { get; set; }
    public DbSet<Checkout> Checkouts { get; set; }

    // ── Ledger: muhasebe ────────────────────────────────────────────────────
    public DbSet<LedgerAccount> LedgerAccounts { get; set; }
    public DbSet<AccountingPeriod> AccountingPeriods { get; set; }
    public DbSet<UetdsNotification> UetdsNotifications { get; set; }
    public DbSet<GoodsReceipt> GoodsReceipts { get; set; }
    public DbSet<GoodsReceiptLine> GoodsReceiptLines { get; set; }
    public DbSet<NumberSequence> NumberSequences { get; set; }
    public DbSet<PublicHoliday> PublicHolidays { get; set; }
    public DbSet<VehicleCoupling> VehicleCouplings { get; set; }
    public DbSet<TemperatureReading> TemperatureReadings { get; set; }
    public DbSet<MaintenancePlan> MaintenancePlans { get; set; }
    public DbSet<Quotation> Quotations { get; set; }
    public DbSet<QuotationLine> QuotationLines { get; set; }
    public DbSet<LedgerJournal> LedgerJournals { get; set; }
    public DbSet<LedgerInvoice> LedgerInvoices { get; set; }
    public DbSet<LedgerInvoiceItem> LedgerInvoiceItems { get; set; }
    public DbSet<LedgerWallet> LedgerWallets { get; set; }
    public DbSet<Transaction> Transactions { get; set; }

    // ── AI Copilot ──────────────────────────────────────────────────────────
    public DbSet<AiSession> AiSessions { get; set; }
    public DbSet<AiTask> AiTasks { get; set; }
    public DbSet<AiTaskStep> AiTaskSteps { get; set; }
    public DbSet<SavedReport> SavedReports { get; set; }

    // ── Yük planlama ────────────────────────────────────────────────────────
    public DbSet<LoadPlan> LoadPlans { get; set; }
    public DbSet<LoadPlanItem> LoadPlanItems { get; set; }

    /// <summary>
    /// Configures the schema needed for the identity framework and applies multi-tenant filters.
    /// </summary>
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Spatial (Vehicle.Location vb.) için PostGIS eklentisi — migration bunu otomatik kurar.
        builder.HasPostgresExtension("postgis");

        builder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());

        // Global query filter'lar: çok-kiracılık (ICompanyScoped → Fleetbase CompanyScope karşılığı)
        // + soft-delete (ISoftDelete → silinen kayıtları gizle). EF entity başına tek filtreye izin
        // verdiğinden, entity'nin uyguladığı arayüz kombinasyonuna göre uygun filtre kurulur.
        foreach (var entityType in builder.Model.GetEntityTypes().ToList())
        {
            var clr = entityType.ClrType;
            var scoped = typeof(ICompanyScoped).IsAssignableFrom(clr);
            var soft = typeof(ISoftDelete).IsAssignableFrom(clr);

            if (scoped && soft)
                SetTenantAndSoftDeleteFilterMethod.MakeGenericMethod(clr).Invoke(this, [builder]);
            else if (scoped)
                SetTenantFilterMethod.MakeGenericMethod(clr).Invoke(this, [builder]);
            else if (soft)
                SetSoftDeleteFilterMethod.MakeGenericMethod(clr).Invoke(this, [builder]);
        }
    }

    private static readonly MethodInfo SetTenantFilterMethod =
        typeof(ApplicationDbContext).GetMethod(nameof(SetTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo SetSoftDeleteFilterMethod =
        typeof(ApplicationDbContext).GetMethod(nameof(SetSoftDeleteFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo SetTenantAndSoftDeleteFilterMethod =
        typeof(ApplicationDbContext).GetMethod(nameof(SetTenantAndSoftDeleteFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private void SetTenantFilter<TEntity>(ModelBuilder builder) where TEntity : class, ICompanyScoped =>
        builder.Entity<TEntity>().HasQueryFilter(e => CurrentCompanyId == null || e.CompanyId == CurrentCompanyId);

    private void SetSoftDeleteFilter<TEntity>(ModelBuilder builder) where TEntity : class, ISoftDelete =>
        builder.Entity<TEntity>().HasQueryFilter(e => e.Deleted == null);

    private void SetTenantAndSoftDeleteFilter<TEntity>(ModelBuilder builder) where TEntity : class, ICompanyScoped, ISoftDelete =>
        builder.Entity<TEntity>().HasQueryFilter(e => (CurrentCompanyId == null || e.CompanyId == CurrentCompanyId) && e.Deleted == null);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
    }

    /// <summary>
    /// İşlem sınırı açar. Sağlayıcı işlem desteklemiyorsa (testlerdeki bellek içi
    /// sağlayıcı) ya da zaten açık bir işlem varsa, kapsam katılımcı olur: kendi
    /// başına commit ya da rollback etmez, kararı en dıştaki sınıra bırakır.
    /// </summary>
    public async Task<ITransactionScope> BeginTransactionAsync(
        CancellationToken cancellationToken = default)
    {
        if (Database.CurrentTransaction is not null || !Database.IsRelational())
            return NoOpTransactionScope.Instance;

        return new RelationalTransactionScope(
            await Database.BeginTransactionAsync(cancellationToken));
    }

    private sealed class RelationalTransactionScope(IDbContextTransaction transaction) : ITransactionScope
    {
        private bool _committed;

        public async Task CommitAsync(CancellationToken cancellationToken = default)
        {
            await transaction.CommitAsync(cancellationToken);
            _committed = true;
        }

        public async ValueTask DisposeAsync()
        {
            // Commit edilmeden kapanan kapsam geri alınır — hata yolunda çağıranın
            // rollback'i unutması, yarım işlemin kalıcı olmasından daha olası.
            if (!_committed) await transaction.RollbackAsync();

            await transaction.DisposeAsync();
        }
    }

    private sealed class NoOpTransactionScope : ITransactionScope
    {
        public static NoOpTransactionScope Instance { get; } = new();

        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
