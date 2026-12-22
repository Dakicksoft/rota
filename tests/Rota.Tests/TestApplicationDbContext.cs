// See the LICENSE file in the project root for more information.

using Rota.Application.Common.Interfaces;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Infrastructure.Persistence.Conversions;
using Rota.Infrastructure.Persistence.Interceptors;
using Rota.Domain.Identities;
using Microsoft.EntityFrameworkCore;

namespace Rota.Tests;

/// <summary>
/// <see cref="IApplicationDbContext"/>'in InMemory test uyarlaması. Yalnızca test edilen
/// tabloları modeller; sözleşmedeki diğer DbSet'ler InMemory sağlayıcısıyla uyumsuz
/// eşlemeler içerebildiği için modelden çıkarılır.
/// </summary>
internal sealed class TestApplicationDbContext(DbContextOptions<TestApplicationDbContext> options)
    : DbContext(options), IApplicationDbContext
{
    // IApplicationDbContext sözleşmesini karşılamak için var; modele dahil edilmiyorlar.
    public DbSet<ApiCallLog> ApiCallLogs { get; set; } = null!;
    public DbSet<ApiKey> ApiKeys { get; set; } = null!;
    public DbSet<AuditTrail> AuditTrails { get; set; } = null!;
    public DbSet<Company> Companies { get; set; } = null!;
    public DbSet<CompanyUser> CompanyUsers { get; set; } = null!;
    public DbSet<Invite> Invites { get; set; } = null!;
    public DbSet<ApplicationRole> Roles { get; set; } = null!;
    public DbSet<ApplicationRoleClaim> RoleClaims { get; set; } = null!;
    public DbSet<StoredFile> Files { get; set; } = null!;
    public DbSet<FileUpload> FileUploads { get; set; } = null!;
    public DbSet<Vehicle> Vehicles { get; set; } = null!;
    public DbSet<Place> Places { get; set; } = null!;
    public DbSet<ServiceArea> ServiceAreas { get; set; } = null!;
    public DbSet<Zone> Zones { get; set; } = null!;
    public DbSet<Route> Routes { get; set; } = null!;
    public DbSet<Position> Positions { get; set; } = null!;
    public DbSet<GeofenceEventLog> GeofenceEventLogs { get; set; } = null!;
    public DbSet<Contact> Contacts { get; set; } = null!;
    public DbSet<Vendor> Vendors { get; set; } = null!;
    public DbSet<Driver> Drivers { get; set; } = null!;
    public DbSet<Fleet> Fleets { get; set; } = null!;
    public DbSet<FleetDriver> FleetDrivers { get; set; } = null!;
    public DbSet<FleetVehicle> FleetVehicles { get; set; } = null!;
    public DbSet<Order> Orders { get; set; } = null!;
    public DbSet<ShipmentRequest> ShipmentRequests { get; set; } = null!;
    public DbSet<Payload> Payloads { get; set; } = null!;
    public DbSet<Parcel> Parcels { get; set; } = null!;
    public DbSet<Waypoint> Waypoints { get; set; } = null!;
    public DbSet<OrderConfig> OrderConfigs { get; set; } = null!;
    public DbSet<TrackingNumber> TrackingNumbers { get; set; } = null!;
    public DbSet<TrackingStatus> TrackingStatuses { get; set; } = null!;
    public DbSet<Proof> Proofs { get; set; } = null!;
    public DbSet<ServiceRate> ServiceRates { get; set; } = null!;
    public DbSet<ServiceRateFee> ServiceRateFees { get; set; } = null!;
    public DbSet<ServiceRateParcelFee> ServiceRateParcelFees { get; set; } = null!;
    public DbSet<ServiceQuote> ServiceQuotes { get; set; } = null!;
    public DbSet<ServiceQuoteItem> ServiceQuoteItems { get; set; } = null!;
    public DbSet<PurchaseRate> PurchaseRates { get; set; } = null!;
    public DbSet<Manifest> Manifests { get; set; } = null!;
    public DbSet<ManifestStop> ManifestStops { get; set; } = null!;
    public DbSet<FuelReport> FuelReports { get; set; } = null!;
    public DbSet<Issue> Issues { get; set; } = null!;
    public DbSet<Maintenance> Maintenances { get; set; } = null!;

    // Storefront: mağaza & katalog
    public DbSet<Category> Categories { get; set; } = null!;
    public DbSet<Store> Stores { get; set; } = null!;
    public DbSet<StoreLocation> StoreLocations { get; set; } = null!;
    public DbSet<StoreHour> StoreHours { get; set; } = null!;
    public DbSet<Product> Products { get; set; } = null!;
    public DbSet<ProductVariant> ProductVariants { get; set; } = null!;
    public DbSet<ProductVariantOption> ProductVariantOptions { get; set; } = null!;
    public DbSet<ProductAddon> ProductAddons { get; set; } = null!;
    public DbSet<ProductAddonCategory> ProductAddonCategories { get; set; } = null!;
    public DbSet<Cart> Carts { get; set; } = null!;
    public DbSet<CustomerAccount> CustomerAccounts { get; set; } = null!;
    public DbSet<CustomerSession> CustomerSessions { get; set; } = null!;
    public DbSet<Feedback> Feedbacks { get; set; } = null!;
    public DbSet<DespatchAdvice> DespatchAdvices { get; set; } = null!;
    public DbSet<DespatchAdviceLine> DespatchAdviceLines { get; set; } = null!;
    public DbSet<AccessorialTariff> AccessorialTariffs { get; set; } = null!;
    public DbSet<OrderCharge> OrderCharges { get; set; } = null!;
    public DbSet<FuelSurchargeSchedule> FuelSurchargeSchedules { get; set; } = null!;
    public DbSet<FuelSurchargeBracket> FuelSurchargeBrackets { get; set; } = null!;
    public DbSet<ManifestOrder> ManifestOrders { get; set; } = null!;
    public DbSet<WaypointDelay> WaypointDelays { get; set; } = null!;
    public DbSet<CarrierSettlement> CarrierSettlements { get; set; } = null!;
    public DbSet<CurrentAccountOpening> CurrentAccountOpenings { get; set; } = null!;
    public DbSet<CurrentAccountAdjustment> CurrentAccountAdjustments { get; set; } = null!;
    public DbSet<CarrierSettlementLine> CarrierSettlementLines { get; set; } = null!;
    public DbSet<TripExpense> TripExpenses { get; set; } = null!;
    public DbSet<StandardCost> StandardCosts { get; set; } = null!;
    public DbSet<Notification> Notifications { get; set; } = null!;
    public DbSet<NotificationTemplate> NotificationTemplates { get; set; } = null!;
    public DbSet<NotificationPreference> NotificationPreferences { get; set; } = null!;
    public DbSet<BankAccount> BankAccounts { get; set; } = null!;
    public DbSet<ExchangeRate> ExchangeRates { get; set; } = null!;
    public DbSet<ExpenseClaim> ExpenseClaims { get; set; } = null!;
    public DbSet<ExpenseClaimLine> ExpenseClaimLines { get; set; } = null!;
    public DbSet<CashAdvance> CashAdvances { get; set; } = null!;
    public DbSet<FixedAsset> FixedAssets { get; set; } = null!;
    public DbSet<DepreciationEntry> DepreciationEntries { get; set; } = null!;
    public DbSet<ReconciliationRequest> ReconciliationRequests { get; set; } = null!;
    public DbSet<ComplianceDocument> ComplianceDocuments { get; set; } = null!;
    public DbSet<DutyRecord> DutyRecords { get; set; } = null!;
    public DbSet<Contract> Contracts { get; set; } = null!;
    public DbSet<ContractTerm> ContractTerms { get; set; } = null!;
    public DbSet<Employee> Employees { get; set; } = null!;
    public DbSet<LeaveRequest> LeaveRequests { get; set; } = null!;
    public DbSet<PayrollParameterSet> PayrollParameterSets { get; set; } = null!;
    public DbSet<PayrollTaxBracket> PayrollTaxBrackets { get; set; } = null!;
    public DbSet<Payslip> Payslips { get; set; } = null!;
    public DbSet<Warehouse> Warehouses { get; set; } = null!;
    public DbSet<StockItem> StockItems { get; set; } = null!;
    public DbSet<StockBalance> StockBalances { get; set; } = null!;
    public DbSet<StockMovement> StockMovements { get; set; } = null!;
    public DbSet<PurchaseOrder> PurchaseOrders { get; set; } = null!;
    public DbSet<PurchaseOrderLine> PurchaseOrderLines { get; set; } = null!;
    public DbSet<BankTransaction> BankTransactions { get; set; } = null!;
    public DbSet<NegotiableInstrument> NegotiableInstruments { get; set; } = null!;
    public DbSet<Conversation> Conversations { get; set; } = null!;
    public DbSet<ConversationMessage> ConversationMessages { get; set; } = null!;
    public DbSet<Discount> Discounts { get; set; } = null!;
    public DbSet<DiscountRedemption> DiscountRedemptions { get; set; } = null!;
    public DbSet<OrderReference> OrderReferences { get; set; } = null!;
    public DbSet<ParcelScan> ParcelScans { get; set; } = null!;
    public DbSet<ShipmentException> ShipmentExceptions { get; set; } = null!;
    public DbSet<FreightTariff> FreightTariffs { get; set; } = null!;
    public DbSet<FreightLane> FreightLanes { get; set; } = null!;
    public DbSet<FreightBracket> FreightBrackets { get; set; } = null!;
    public DbSet<WebhookEndpoint> WebhookEndpoints { get; set; } = null!;
    public DbSet<WebhookDelivery> WebhookDeliveries { get; set; } = null!;
    public DbSet<AlertRule> AlertRules { get; set; } = null!;
    public DbSet<AlertIncident> AlertIncidents { get; set; } = null!;
    public DbSet<Gateway> Gateways { get; set; } = null!;
    public DbSet<Checkout> Checkouts { get; set; } = null!;
    public DbSet<LedgerAccount> LedgerAccounts { get; set; } = null!;
    public DbSet<AccountingPeriod> AccountingPeriods { get; set; } = null!;
    public DbSet<UetdsNotification> UetdsNotifications { get; set; } = null!;
    public DbSet<GoodsReceipt> GoodsReceipts { get; set; } = null!;
    public DbSet<GoodsReceiptLine> GoodsReceiptLines { get; set; } = null!;
    public DbSet<NumberSequence> NumberSequences { get; set; } = null!;
    public DbSet<PublicHoliday> PublicHolidays { get; set; } = null!;
    public DbSet<VehicleCoupling> VehicleCouplings { get; set; } = null!;
    public DbSet<TemperatureReading> TemperatureReadings { get; set; } = null!;
    public DbSet<MaintenancePlan> MaintenancePlans { get; set; } = null!;
    public DbSet<Quotation> Quotations { get; set; } = null!;
    public DbSet<QuotationLine> QuotationLines { get; set; } = null!;
    public DbSet<LedgerJournal> LedgerJournals { get; set; } = null!;
    public DbSet<LedgerInvoice> LedgerInvoices { get; set; } = null!;
    public DbSet<LedgerInvoiceItem> LedgerInvoiceItems { get; set; } = null!;
    public DbSet<LedgerWallet> LedgerWallets { get; set; } = null!;
    public DbSet<Transaction> Transactions { get; set; } = null!;
    public DbSet<AiSession> AiSessions { get; set; } = null!;
    public DbSet<AiTask> AiTasks { get; set; } = null!;
    public DbSet<AiTaskStep> AiTaskSteps { get; set; } = null!;
    public DbSet<SavedReport> SavedReports { get; set; } = null!;
    public DbSet<LoadPlan> LoadPlans { get; set; } = null!;
    public DbSet<LoadPlanItem> LoadPlanItems { get; set; } = null!;
    public DbSet<ApplicationUser> Users { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Ignore<ApiCallLog>();
        modelBuilder.Ignore<ApiKey>();
        modelBuilder.Ignore<ApplicationUser>();
        modelBuilder.Ignore<ApplicationRole>();
        modelBuilder.Ignore<ApplicationRoleClaim>();
        // CompanyUser modelde: uyarı bildirimlerinin alıcısı "şirkette uyarı görebilen roldeki
        // kullanıcılar" olarak çözülüyor, o sorgu bu tabloyu okuyor. Navigasyonu yok, InMemory
        // sağlayıcısıyla sorun çıkarmıyor.
        modelBuilder.Ignore<Invite>();
        modelBuilder.Ignore<Place>();
        modelBuilder.Ignore<ServiceArea>();
        modelBuilder.Ignore<Zone>();
        modelBuilder.Ignore<Route>();
        modelBuilder.Ignore<Fleet>();
        modelBuilder.Ignore<FleetDriver>();
        modelBuilder.Ignore<FleetVehicle>();
        modelBuilder.Ignore<Payload>();
        modelBuilder.Ignore<OrderConfig>();
        modelBuilder.Ignore<TrackingStatus>();
        modelBuilder.Ignore<Proof>();
        modelBuilder.Ignore<ServiceRate>();
        modelBuilder.Ignore<ServiceRateFee>();
        modelBuilder.Ignore<ServiceRateParcelFee>();
        modelBuilder.Ignore<ServiceQuote>();
        modelBuilder.Ignore<ServiceQuoteItem>();
        modelBuilder.Ignore<PurchaseRate>();
        modelBuilder.Ignore<ManifestStop>();
        modelBuilder.Ignore<FuelReport>();
        modelBuilder.Ignore<Issue>();
        modelBuilder.Ignore<Category>();
        modelBuilder.Ignore<Store>();
        modelBuilder.Ignore<StoreLocation>();
        modelBuilder.Ignore<StoreHour>();
        modelBuilder.Ignore<Product>();
        modelBuilder.Ignore<ProductVariant>();
        modelBuilder.Ignore<ProductVariantOption>();
        modelBuilder.Ignore<ProductAddon>();
        modelBuilder.Ignore<ProductAddonCategory>();
        modelBuilder.Ignore<Cart>();
        modelBuilder.Ignore<Gateway>();
        modelBuilder.Ignore<Checkout>();
        modelBuilder.Ignore<LedgerWallet>();
        modelBuilder.Ignore<Transaction>();
        modelBuilder.Ignore<AiSession>();
        modelBuilder.Ignore<AiTask>();
        modelBuilder.Ignore<AiTaskStep>();
        modelBuilder.Ignore<LoadPlan>();
        modelBuilder.Ignore<LoadPlanItem>();
        modelBuilder.Ignore<CustomerAccount>();
        modelBuilder.Ignore<CustomerSession>();
        modelBuilder.Ignore<Feedback>();
        modelBuilder.Ignore<DespatchAdvice>();
        modelBuilder.Ignore<DespatchAdviceLine>();
        modelBuilder.Ignore<AccessorialTariff>();
        modelBuilder.Ignore<OrderCharge>();
        modelBuilder.Ignore<FuelSurchargeSchedule>();
        modelBuilder.Ignore<FuelSurchargeBracket>();
        modelBuilder.Ignore<ManifestOrder>();
        modelBuilder.Ignore<WaypointDelay>();
        modelBuilder.Ignore<TripExpense>();
        modelBuilder.Ignore<StandardCost>();

        // Bildirim akışı InMemory'de doğrulanır: servis kiracıyı Contact/Company üzerinden
        // çözdüğü için bu ikisi de modelde tutulur.
        // Uyarı motoru bu tabloları tarar; InMemory testinde modelde olmaları gerekir.
        modelBuilder.Entity<Order>().HasKey(o => o.Id);
        modelBuilder.Entity<Waypoint>().HasKey(w => w.Id);
        modelBuilder.Entity<Driver>().HasKey(d => d.Id);
        modelBuilder.Entity<Vehicle>().HasKey(v => v.Id);
        // Üretimde jsonb; eşlenmezse EF bunu anahtarsız bir varlık sanıp modeli kuramıyor.
        modelBuilder.Entity<Vehicle>().Property(v => v.AxleProfile).HasJsonConversion();
        modelBuilder.Entity<Maintenance>().HasKey(m => m.Id);
        modelBuilder.Entity<LedgerInvoice>().HasKey(i => i.Id);
        modelBuilder.Entity<GeofenceEventLog>().HasKey(g => g.Id);

        modelBuilder.Entity<BankAccount>().HasKey(a => a.Id);
        modelBuilder.Entity<BankTransaction>().HasKey(t => t.Id);
        modelBuilder.Entity<ExchangeRate>().HasKey(r => r.Id);
        modelBuilder.Entity<ExpenseClaim>().HasKey(c => c.Id);
        modelBuilder.Entity<ExpenseClaimLine>().HasKey(l => l.Id);
        modelBuilder.Entity<CashAdvance>().HasKey(a => a.Id);
        modelBuilder.Entity<FixedAsset>().HasKey(a => a.Id);
        modelBuilder.Entity<DepreciationEntry>().HasKey(e => e.Id);
        modelBuilder.Entity<ReconciliationRequest>().HasKey(r => r.Id);
        modelBuilder.Entity<ComplianceDocument>().HasKey(d => d.Id);
        modelBuilder.Entity<DutyRecord>().HasKey(r => r.Id);
        modelBuilder.Entity<Contract>().HasKey(c => c.Id);
        modelBuilder.Entity<ContractTerm>().HasKey(t => t.Id);
        modelBuilder.Entity<Employee>().HasKey(e => e.Id);
        modelBuilder.Entity<LeaveRequest>().HasKey(r => r.Id);
        modelBuilder.Entity<PayrollParameterSet>().HasKey(p => p.Id);
        modelBuilder.Entity<PayrollTaxBracket>().HasKey(b => b.Id);
        modelBuilder.Entity<Payslip>().HasKey(p => p.Id);
        modelBuilder.Entity<Warehouse>().HasKey(w => w.Id);
        modelBuilder.Entity<StockItem>().HasKey(i => i.Id);
        modelBuilder.Entity<StockBalance>().HasKey(b => b.Id);
        modelBuilder.Entity<StockMovement>().HasKey(m => m.Id);
        modelBuilder.Entity<PurchaseOrder>().HasKey(o => o.Id);
        modelBuilder.Entity<PurchaseOrderLine>().HasKey(l => l.Id);
        modelBuilder.Entity<LedgerAccount>().HasKey(a => a.Id);
        modelBuilder.Entity<AccountingPeriod>().HasKey(p => p.Id);
        modelBuilder.Entity<UetdsNotification>().HasKey(n => n.Id);
        modelBuilder.Entity<GoodsReceipt>().HasKey(r => r.Id);
        modelBuilder.Entity<GoodsReceiptLine>().HasKey(l => l.Id);
        modelBuilder.Entity<NumberSequence>().HasKey(n => n.Id);
        modelBuilder.Entity<PublicHoliday>().HasKey(h => h.Id);
        modelBuilder.Entity<VehicleCoupling>().HasKey(c => c.Id);
        modelBuilder.Entity<TemperatureReading>().HasKey(r => r.Id);
        modelBuilder.Entity<Position>().HasKey(p => p.Id);
        modelBuilder.Entity<MaintenancePlan>().HasKey(p => p.Id);
        modelBuilder.Entity<Quotation>().HasKey(q => q.Id);
        modelBuilder.Entity<QuotationLine>().HasKey(l => l.Id);
        modelBuilder.Entity<Manifest>().HasKey(m => m.Id);
        modelBuilder.Entity<StoredFile>().HasKey(f => f.Id);
        modelBuilder.Entity<FileUpload>().HasKey(u => u.Id);

        // Denetim izi sözlük/liste alanlarını jsonb'de tutuyor; bellek içi sağlayıcı
        // dönüşümü kendiliğinden bilmiyor, testte açıkça tanımlanıyor.
        modelBuilder.Entity<AuditTrail>(builder =>
        {
            builder.HasKey(a => a.Id);
            builder.Ignore(a => a.Owner);
            builder.Ignore(a => a.TemporaryProperties);
            builder.Property(a => a.OldValues).HasJsonConversion();
            builder.Property(a => a.NewValues).HasJsonConversion();
            builder.Property(a => a.AffectedColumns).HasJsonConversion();
            builder.Property(a => a.PrimaryKey).HasJsonConversion();
        });
        modelBuilder.Entity<LedgerJournal>().HasKey(j => j.Id);
        modelBuilder.Entity<CarrierSettlement>().HasKey(s => s.Id);
        modelBuilder.Entity<CarrierSettlementLine>().HasKey(l => l.Id);
        modelBuilder.Entity<Vendor>().HasKey(v => v.Id);
        modelBuilder.Entity<NegotiableInstrument>().HasKey(i => i.Id);
        modelBuilder.Entity<Conversation>().HasKey(c => c.Id);
        modelBuilder.Entity<ConversationMessage>().HasKey(m => m.Id);
        modelBuilder.Entity<Discount>().HasKey(d => d.Id);
        modelBuilder.Entity<DiscountRedemption>().HasKey(r => r.Id);
        modelBuilder.Entity<OrderReference>().HasKey(r => r.Id);
        modelBuilder.Entity<ParcelScan>().HasKey(s => s.Id);
        modelBuilder.Entity<Parcel>().HasKey(p => p.Id);
        modelBuilder.Entity<TrackingNumber>().HasKey(t => t.Id);
        modelBuilder.Entity<ShipmentException>().HasKey(e => e.Id);
        modelBuilder.Entity<FreightTariff>().HasKey(t => t.Id);
        modelBuilder.Entity<FreightLane>().HasKey(l => l.Id);
        modelBuilder.Entity<FreightBracket>().HasKey(b => b.Id);
        modelBuilder.Entity<WebhookEndpoint>().HasKey(e => e.Id);
        modelBuilder.Entity<WebhookDelivery>().HasKey(d => d.Id);
        modelBuilder.Entity<AlertRule>().HasKey(r => r.Id);
        modelBuilder.Entity<AlertIncident>().HasKey(i => i.Id);
        modelBuilder.Entity<Notification>().HasKey(n => n.Id);
        modelBuilder.Entity<NotificationTemplate>().HasKey(t => t.Id);
        modelBuilder.Entity<NotificationPreference>().HasKey(p => p.Id);
        modelBuilder.Entity<Company>().HasKey(c => c.Id);
        modelBuilder.Entity<Contact>().HasKey(c => c.Id);
        modelBuilder.Entity<LedgerInvoiceItem>().HasKey(i => i.Id);

        // İyimser kilit testlerde de gerçek davranışı göstersin: bellek içi sağlayıcı
        // eşzamanlılık jetonunu denetler ve DbUpdateConcurrencyException fırlatır.
        foreach (var entity in modelBuilder.Model.GetEntityTypes()
                     .Where(e => typeof(IVersioned).IsAssignableFrom(e.ClrType)))
        {
            modelBuilder.Entity(entity.ClrType)
                .Property(nameof(IVersioned.Version)).IsConcurrencyToken();
        }
    }

    /// <summary>
    /// Bellek içi sağlayıcı işlem desteklemiyor; kapsam katılımcı davranır. Atomiklik
    /// testleri bu yüzden "hata hâlinde hiçbir şey yazılmamalı" yerine "hata hâlinde
    /// doğrulama gönderimden önce durmalı" değişmezini kontrol ediyor.
    /// </summary>
    public Task<ITransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<ITransactionScope>(NoOpScope.Instance);

    private sealed class NoOpScope : ITransactionScope
    {
        public static NoOpScope Instance { get; } = new();
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    public static TestApplicationDbContext CreateInMemory(string? name = null) =>
        new(new DbContextOptionsBuilder<TestApplicationDbContext>()
            .UseInMemoryDatabase(name ?? $"test-{Guid.NewGuid()}")
            .AddInterceptors(new ConcurrencyVersionInterceptor())
            .Options);
}
