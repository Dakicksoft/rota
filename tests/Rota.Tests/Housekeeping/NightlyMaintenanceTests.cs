using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Infrastructure.Compliance;
using Rota.Infrastructure.Housekeeping;
using Rota.Infrastructure.EInvoice;
using Rota.Infrastructure.Ledger;
using Rota.Infrastructure.Sales;
using Rota.Infrastructure.Telematics;

namespace Rota.Tests.Housekeeping;

/// <summary>
/// Gece bakım turu.
///
/// <para>Bu turun varlık sebebi: "vadesi geçti", "sözleşme doldu", "mutabakat
/// cevaplanmadı" gibi durumlar <b>kimse bir şey yapmadığı için</b> doğar. Kod bu
/// geçişleri yapmayı zaten biliyordu; hiçbir yerden çağrılmadığı için hiç olmuyorlardı.</para>
/// </summary>
[TestFixture]
public sealed class NightlyMaintenanceTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 3, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => NightlyMaintenanceTests.Now;
    }

    private sealed class StubUser : ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Guid? UserId { get; } = Guid.Parse("11111111-1111-1111-1111-111111111111");
        public Guid? CompanyId { get; } = Guid.Parse("22222222-2222-2222-2222-222222222222");
    }

    /// <summary>Testte e-posta gönderilmez; mutabakat adımı yalnızca zaman aşımını işler.</summary>
    private sealed class SilentEmail : IEmailService
    {
        public Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task SendAlertEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task SendWelcomeEmailAsync(string toEmail, string fullName, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task SendPasswordResetEmailAsync(string toEmail, string resetLink, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task SendCustomerEmailVerificationAsync(
            string toEmail, string storeName, string verificationLink, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task SendCustomerAccountCreatedAsync(
            string toEmail, string storeName, string temporaryPassword, string signInLink,
            CancellationToken ct = default) => Task.CompletedTask;
    }

    /// <summary>Kur çekimi turun dış dünyaya açılan tek adımı; testlerde kapalı.</summary>
    private static NightlyMaintenanceSettings Settings(
        bool syncRates = false, bool verifyBalances = true) =>
        new() { SyncExchangeRates = syncRates, VerifyLedgerBalances = verifyBalances };

    private TestApplicationDbContext _db = null!;
    private LedgerService _ledger = null!;
    private InvoiceService _invoices = null!;
    private ContractService _contracts = null!;
    private ReconciliationService _reconciliations = null!;
    private ExchangeRateService _rates = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        var clock = new FixedClock();

        _rates = new ExchangeRateService(
            _db, new HttpClient(), clock, NullLogger<ExchangeRateService>.Instance);

        _ledger = new LedgerService(_db, clock, _rates, new TestNumberSequences(_db));
        await _ledger.ProvisionDefaultAccountsAsync();

        var differences = new ExchangeDifferenceService(_db, _ledger, _rates, clock);

        _invoices = new InvoiceService(
            _db, _ledger, _rates, differences, new TestNumberSequences(_db),
            Options.Create(new EInvoiceSettings()), clock);

        _contracts = new ContractService(_db, new TestNumberSequences(_db), clock);
        _reconciliations = new ReconciliationService(
            _db, new BaBsService(_db), new SilentEmail(), clock,
            NullLogger<ReconciliationService>.Instance);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private NightlyMaintenanceService Build(NightlyMaintenanceSettings? settings = null) =>
        new(_db, _invoices, _contracts, _reconciliations, _rates,
            new MaintenancePlanService(_db, new StubUser(), new FixedClock()),
            new QuotationService(_db, new TestNumberSequences(_db), new StubUser(), new FixedClock()),
            Options.Create(settings ?? Settings()),
            NullLogger<NightlyMaintenanceService>.Instance);

    // ── Vade işaretleme ──────────────────────────────────────────────────────

    private async Task<LedgerInvoice> OverdueInvoiceAsync(int daysPastDue)
    {
        var invoice = await _invoices.CreateAsync(
            [new InvoiceLineInput("Taşıma hizmeti", 10_000_00)],
            dueDate: Today.AddDays(-daysPastDue));

        invoice.MarkSent(Now);
        await _db.SaveChangesAsync();
        return invoice;
    }

    [Test]
    public async Task Vadesi_gecen_fatura_isaretlenir()
    {
        var invoice = await OverdueInvoiceAsync(5);

        var result = await Build().RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.OverdueInvoices, Is.EqualTo(1));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Overdue));
        });
    }

    [Test]
    public async Task Vadesi_gelmemis_fatura_isaretlenmez()
    {
        var invoice = await _invoices.CreateAsync(
            [new InvoiceLineInput("Taşıma hizmeti", 10_000_00)], dueDate: Today.AddDays(10));

        invoice.MarkSent(Now);
        await _db.SaveChangesAsync();

        Assert.That((await Build().RunAsync()).OverdueInvoices, Is.Zero);
    }

    [Test]
    public async Task Tahsil_edilmis_fatura_vadesi_gecse_de_isaretlenmez()
    {
        var invoice = await OverdueInvoiceAsync(5);
        invoice.RecordPayment(invoice.Balance, Now);
        await _db.SaveChangesAsync();

        var result = await Build().RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.OverdueInvoices, Is.Zero);
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Paid));
        });
    }

    [Test]
    public async Task Ikinci_tur_ayni_faturayi_tekrar_saymaz()
    {
        // Tur her gece koşacak; her koşuda aynı faturayı sayarsa raporlama anlamsızlaşır.
        await OverdueInvoiceAsync(5);

        await Build().RunAsync();
        var second = await Build().RunAsync();

        Assert.That(second.OverdueInvoices, Is.Zero);
    }

    [Test]
    public async Task Taslak_fatura_vadesi_gecse_de_isaretlenmez()
    {
        // Gönderilmemiş faturanın vadesi geçmiş sayılmaz; müşteriye hiç ulaşmadı.
        await _invoices.CreateAsync(
            [new InvoiceLineInput("Taşıma hizmeti", 10_000_00)], dueDate: Today.AddDays(-5));

        Assert.That((await Build().RunAsync()).OverdueInvoices, Is.Zero);
    }

    // ── Sözleşme dolumu ──────────────────────────────────────────────────────

    [Test]
    public async Task Suresi_dolan_sozlesme_kapanir()
    {
        var contact = Contact.Create("Anadolu Gıda A.Ş.");
        _db.Contacts.Add(contact);
        await _db.SaveChangesAsync();

        var contract = await _contracts.CreateAsync(
            "Yıllık taşıma", ContractKind.Customer, contact.Id,
            Today.AddYears(-1), Today.AddDays(-1));

        await _contracts.ActivateAsync(contract.Id);

        var result = await Build().RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.ExpiredContracts, Is.EqualTo(1));
            Assert.That(contract.Status, Is.EqualTo(ContractStatus.Expired));
        });
    }

    [Test]
    public async Task Kendiliginden_uzayan_sozlesme_kapanmaz()
    {
        var contact = Contact.Create("Ege Market Ltd.");
        _db.Contacts.Add(contact);
        await _db.SaveChangesAsync();

        var contract = await _contracts.CreateAsync(
            "Yıllık taşıma", ContractKind.Customer, contact.Id,
            Today.AddYears(-1), Today.AddDays(-1), autoRenews: true);

        await _contracts.ActivateAsync(contract.Id);

        var result = await Build().RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.RenewedContracts, Is.EqualTo(1));
            Assert.That(result.ExpiredContracts, Is.Zero);
            Assert.That(contract.Status, Is.EqualTo(ContractStatus.Active));
        });
    }

    // ── Bakiye denetimi ──────────────────────────────────────────────────────

    [Test]
    public async Task Onbellek_bakiyesi_defterle_uyusmuyorsa_duzeltilir()
    {
        // Sapma iyimser kilit öncesinde oluşmuş ya da elle veri müdahalesinden gelmiş
        // olabilir; defter tek doğru kaynaktır.
        await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.Bank, ChartOfAccounts.DomesticSales, 5_000_00, "Test",
            EntryDate: Today));

        await _db.SaveChangesAsync();

        var bank = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.Bank);
        bank.SetBalance(999_00);   // bozulmuş önbellek
        await _db.SaveChangesAsync();

        var result = await Build().RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.RepairedBalances, Is.EqualTo(1));
            Assert.That(bank.Balance, Is.EqualTo(5_000_00));
        });
    }

    [Test]
    public async Task Tutarli_bakiye_dokunulmaz()
    {
        await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.Bank, ChartOfAccounts.DomesticSales, 5_000_00, "Test",
            EntryDate: Today));

        await _db.SaveChangesAsync();

        Assert.That((await Build().RunAsync()).RepairedBalances, Is.Zero);
    }

    [Test]
    public async Task Bakiye_denetimi_kapatilabilir()
    {
        await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.Bank, ChartOfAccounts.DomesticSales, 5_000_00, "Test",
            EntryDate: Today));

        await _db.SaveChangesAsync();

        var bank = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.Bank);
        bank.SetBalance(1_00);
        await _db.SaveChangesAsync();

        var result = await Build(Settings(verifyBalances: false)).RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.RepairedBalances, Is.Zero);
            Assert.That(bank.Balance, Is.EqualTo(1_00), "kapalıyken dokunulmamalı");
        });
    }

    // ── Dayanıklılık ─────────────────────────────────────────────────────────

    [Test]
    public async Task Bir_adim_duserse_tur_devam_eder()
    {
        // Tek bir bozuk kayıt yüzünden bütün gece bakımının atlanması, düzeltilen
        // sorundan büyük olurdu.
        await OverdueInvoiceAsync(5);

        var service = new NightlyMaintenanceService(
            _db, _invoices, new ThrowingContracts(), _reconciliations, _rates,
            new MaintenancePlanService(_db, new StubUser(), new FixedClock()),
            new QuotationService(_db, new TestNumberSequences(_db), new StubUser(), new FixedClock()),
            Options.Create(Settings()), NullLogger<NightlyMaintenanceService>.Instance);

        var result = await service.RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.OverdueInvoices, Is.EqualTo(1), "düşen adım diğerlerini durdurmamalı");
            Assert.That(result.Failures, Has.Count.EqualTo(1));
            Assert.That(result.Failures[0], Does.Contain("Sözleşme"));
        });
    }

    [Test]
    public async Task Yapacak_is_yoksa_tur_sessizdir()
    {
        var result = await Build().RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.HasWork, Is.False);
            Assert.That(result.Failures, Is.Empty);
        });
    }

    /// <summary>
    /// Sözleşme adımını bilerek düşüren ikiz. Yalnızca <c>ProcessExpiriesAsync</c>
    /// patlar; diğer üyeler çağrılırsa test yanlış kurulmuş demektir.
    /// </summary>
    private sealed class ThrowingContracts : IContractService
    {
        public Task<(int Expired, int Renewed)> ProcessExpiriesAsync(CancellationToken ct = default) =>
            throw new InvalidOperationException("Bozuk sözleşme kaydı.");

        public Task<Contract> CreateAsync(
            string title, ContractKind kind, Guid partyId, DateOnly startsOn,
            DateOnly? endsOn = null, bool autoRenews = false, int renewalMonths = 12,
            Guid? freightTariffId = null,
            IReadOnlyDictionary<ContractTermType, long>? terms = null,
            string? notes = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<ContractResult> ActivateAsync(Guid contractId, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ContractResult> TerminateAsync(Guid contractId, string reason, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ContractResult> RenewAsync(Guid contractId, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ContractResult> SetTermAsync(
            Guid contractId, ContractTermType type, long value, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<Contract?> EffectiveForAsync(
            Guid partyId, ContractKind kind, DateOnly? on = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<long?> TermValueAsync(
            Guid contractId, ContractTermType type, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ContractAlert>> ExpiringAsync(
            int withinDays = 60, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
