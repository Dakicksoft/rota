using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Ledger;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Mutabakat talebinin üretimi ve jetonla yanıtlanması. Jeton kiracıdan bağımsız
/// çalıştığı için kapsam kontrolü burada doğrulanır.
/// </summary>
[TestFixture]
public sealed class ReconciliationServiceTests
{
    private static readonly DateTime Now = new(2026, 6, 5, 9, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => ReconciliationServiceTests.Now;
    }

    private sealed class RecordingEmail : IEmailService
    {
        public List<(string To, string Subject)> Sent { get; } = [];

        public Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default)
        {
            Sent.Add((toEmail, subject));
            return Task.CompletedTask;
        }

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

    private TestApplicationDbContext _db = null!;
    private RecordingEmail _email = null!;
    private ReconciliationService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _email = new RecordingEmail();

        _service = new ReconciliationService(
            _db, new BaBsService(_db), _email, new FixedClock(),
            NullLogger<ReconciliationService>.Instance);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<Contact> SeedCustomerWithBalanceAsync(
        string name, long balance, string? taxNumber = "1234567890")
    {
        var customer = Contact.Create(name, "customer", email: "cari@ornek.com");
        customer.SetTaxIdentity(taxNumber, "Kadıköy");
        _db.Contacts.Add(customer);

        var invoice = LedgerInvoice.Create("FTR-2026-0100", new DateOnly(2026, 5, 10),
            customer.Id, "contact", dueDate: new DateOnly(2026, 6, 10));

        invoice.Recalculate([LedgerInvoiceItem.Create(invoice.Id, "Taşıma", balance, taxRate: 0)]);
        invoice.MarkSent(Now.AddDays(-20));

        _db.LedgerInvoices.Add(invoice);
        await _db.SaveChangesAsync();

        return customer;
    }

    [Test]
    public async Task Acik_bakiyeli_cari_icin_talep_uretilir()
    {
        await SeedCustomerWithBalanceAsync("Anadolu Nakliyat", 50_000_00);

        var created = await _service.GenerateAsync(ReconciliationKind.CurrentAccount, 2026, 5);

        Assert.That(created, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(created[0].OurAmount, Is.EqualTo(50_000_00));
            Assert.That(created[0].Number, Is.EqualTo("MTB-2026-0001"));
            Assert.That(created[0].PartyTaxNumber, Is.EqualTo("1234567890"));
        });
    }

    [Test]
    public async Task Ayni_donem_icin_ikinci_talep_acilmaz()
    {
        // Karşı tarafa iki farklı bağlantı gitmesi mutabakatı karıştırır.
        await SeedCustomerWithBalanceAsync("Anadolu Nakliyat", 50_000_00);

        await _service.GenerateAsync(ReconciliationKind.CurrentAccount, 2026, 5);
        var second = await _service.GenerateAsync(ReconciliationKind.CurrentAccount, 2026, 5);

        Assert.That(second, Is.Empty);
        Assert.That(await _db.ReconciliationRequests.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task Bakiyesi_olmayan_cari_talep_uretmez()
    {
        var customer = Contact.Create("Bakiyesiz", "customer");
        _db.Contacts.Add(customer);
        await _db.SaveChangesAsync();

        var created = await _service.GenerateAsync(ReconciliationKind.CurrentAccount, 2026, 5);

        Assert.That(created, Is.Empty);
    }

    [Test]
    public async Task Gonderim_eposta_yollar()
    {
        await SeedCustomerWithBalanceAsync("Anadolu Nakliyat", 50_000_00);
        var request = (await _service.GenerateAsync(ReconciliationKind.CurrentAccount, 2026, 5))[0];

        var result = await _service.SendAsync(request.Id);

        Assert.That(result.Success, Is.True);
        Assert.That(_email.Sent, Has.Count.EqualTo(1));
        Assert.That(_email.Sent[0].To, Is.EqualTo("cari@ornek.com"));
    }

    [Test]
    public async Task Jetonla_gorunum_ic_bilgi_sizdirmaz()
    {
        await SeedCustomerWithBalanceAsync("Anadolu Nakliyat", 50_000_00);
        var request = (await _service.GenerateAsync(ReconciliationKind.CurrentAccount, 2026, 5))[0];
        await _service.SendAsync(request.Id);

        var view = await _service.ViewByTokenAsync(request.Token);

        Assert.That(view, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(view!.PartyName, Is.EqualTo("Anadolu Nakliyat"));
            Assert.That(view.OurAmount, Is.EqualTo(50_000_00));
            Assert.That(view.CanRespond, Is.True);
        });
    }

    [Test]
    public async Task Gecersiz_jeton_bos_doner()
    {
        Assert.That(await _service.ViewByTokenAsync("olmayan-jeton"), Is.Null);
        Assert.That(await _service.ViewByTokenAsync(""), Is.Null);
    }

    [Test]
    public async Task Ayni_tutar_bildirimi_mutabik_yapar()
    {
        await SeedCustomerWithBalanceAsync("Anadolu Nakliyat", 50_000_00);
        var request = (await _service.GenerateAsync(ReconciliationKind.CurrentAccount, 2026, 5))[0];
        await _service.SendAsync(request.Id);

        var result = await _service.RespondAsync(request.Token, 50_000_00);
        var reloaded = await _db.ReconciliationRequests.SingleAsync();

        Assert.That(result.Success, Is.True);
        Assert.That(reloaded.Status, Is.EqualTo(ReconciliationStatus.Agreed));
    }

    [Test]
    public async Task Farkli_tutar_bildirimi_ihtilaf_yaratir()
    {
        await SeedCustomerWithBalanceAsync("Anadolu Nakliyat", 50_000_00);
        var request = (await _service.GenerateAsync(ReconciliationKind.CurrentAccount, 2026, 5))[0];
        await _service.SendAsync(request.Id);

        await _service.RespondAsync(request.Token, 45_000_00, "Bir fatura elimize ulaşmadı");
        var reloaded = await _db.ReconciliationRequests.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(reloaded.Status, Is.EqualTo(ReconciliationStatus.Disputed));
            Assert.That(reloaded.Difference, Is.EqualTo(5_000_00));
        });
    }

    [Test]
    public async Task Gonderilmemis_talep_yanitlanamaz()
    {
        await SeedCustomerWithBalanceAsync("Anadolu Nakliyat", 50_000_00);
        var request = (await _service.GenerateAsync(ReconciliationKind.CurrentAccount, 2026, 5))[0];

        var result = await _service.RespondAsync(request.Token, 50_000_00);

        Assert.That(result.Success, Is.False);
    }

    [Test]
    public async Task Suresi_dolan_talepler_toplu_kapatilir()
    {
        await SeedCustomerWithBalanceAsync("Anadolu Nakliyat", 50_000_00);
        var request = (await _service.GenerateAsync(ReconciliationKind.CurrentAccount, 2026, 5))[0];
        await _service.SendAsync(request.Id);

        // Süresi dolmamışken kapanmamalı.
        Assert.That(await _service.ExpireOverdueAsync(), Is.Zero);

        request.Renew(Now.AddDays(-60), validDays: 1);
        await _db.SaveChangesAsync();

        Assert.That(await _service.ExpireOverdueAsync(), Is.EqualTo(1));
        Assert.That((await _db.ReconciliationRequests.SingleAsync()).Status,
            Is.EqualTo(ReconciliationStatus.Expired));
    }
}

/// <summary>Ba/Bs derleyicisinin belge kaynaklarını doğru seçtiği.</summary>
[TestFixture]
public sealed class BaBsServiceTests
{
    private TestApplicationDbContext _db = null!;
    private BaBsService _service = null!;

    private static readonly DateTime Now = new(2026, 6, 5, 9, 0, 0, DateTimeKind.Utc);

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _service = new BaBsService(_db);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<Contact> CustomerAsync(string name, string taxNumber)
    {
        var customer = Contact.Create(name, "customer");
        customer.SetTaxIdentity(taxNumber, "Kadıköy");
        _db.Contacts.Add(customer);
        await _db.SaveChangesAsync();
        return customer;
    }

    private async Task InvoiceAsync(
        Contact customer, string number, long net, int day, bool electronic = false,
        bool draft = false)
    {
        var invoice = LedgerInvoice.Create(number, new DateOnly(2026, 5, day),
            customer.Id, "contact");

        invoice.Recalculate([LedgerInvoiceItem.Create(invoice.Id, "Taşıma", net, taxRate: 0.20m)]);
        if (!draft) invoice.MarkSent(Now);
        if (electronic) invoice.SetEInvoice(Guid.NewGuid(), "efatura", "sent");

        _db.LedgerInvoices.Add(invoice);
        await _db.SaveChangesAsync();
    }

    [Test]
    public async Task Bs_kdv_haric_tutarla_derlenir()
    {
        // Bildirim KDV'siz tutarla verilir; genel toplam yazılırsa beyan şişer.
        var customer = await CustomerAsync("Anadolu", "1234567890");
        await InvoiceAsync(customer, "FTR-1", 20_000_00, 10);

        var report = await _service.BuildAsync(2026, 5);

        Assert.That(report.Sales.Lines, Has.Count.EqualTo(1));
        Assert.That(report.Sales.Lines[0].TotalAmount, Is.EqualTo(20_000_00));
    }

    [Test]
    public async Task Taslak_fatura_bildirime_girmez()
    {
        var customer = await CustomerAsync("Anadolu", "1234567890");
        await InvoiceAsync(customer, "FTR-1", 20_000_00, 10, draft: true);

        var report = await _service.BuildAsync(2026, 5);

        Assert.That(report.Sales.Lines, Is.Empty);
    }

    [Test]
    public async Task E_fatura_bildirimden_cikarilir()
    {
        var customer = await CustomerAsync("Anadolu", "1234567890");
        await InvoiceAsync(customer, "FTR-1", 20_000_00, 10, electronic: true);

        var report = await _service.BuildAsync(2026, 5);

        Assert.Multiple(() =>
        {
            Assert.That(report.Sales.Lines, Is.Empty);
            Assert.That(report.Sales.Excluded, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Masraf_fisinin_yalnizca_faturali_kalemleri_ba_ya_girer()
    {
        // Fiş ve gider pusulası Ba bildirimine yazılmaz.
        var claim = ExpenseClaim.Create("MSR-1", "Mayıs", new DateOnly(2026, 5, 12));

        var lines = new[]
        {
            ExpenseClaimLine.Create(claim.Id, ExpenseCategory.Office, "Kira", new DateOnly(2026, 5, 12),
                30_000_00, 0.20m, ExpenseDocumentKind.Invoice, "FTR-KIRA", "Yıldız Gayrimenkul",
                "9876543210"),
            ExpenseClaimLine.Create(claim.Id, ExpenseCategory.Supplies, "Kırtasiye",
                new DateOnly(2026, 5, 12), 20_000_00, 0.20m, ExpenseDocumentKind.Receipt,
                supplierName: "Market", supplierTaxNumber: "1112223334"),
        };

        claim.Recalculate(lines);
        claim.Submit(Now);

        _db.ExpenseClaims.Add(claim);
        _db.ExpenseClaimLines.AddRange(lines);
        await _db.SaveChangesAsync();

        var report = await _service.BuildAsync(2026, 5);

        Assert.That(report.Purchases.Lines, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(report.Purchases.Lines[0].TaxNumber, Is.EqualTo("9876543210"));
            Assert.That(report.Purchases.Lines[0].TotalAmount, Is.EqualTo(30_000_00));
        });
    }

    [Test]
    public async Task Son_verilme_gunu_raporda_bulunur()
    {
        var report = await _service.BuildAsync(2026, 5);

        Assert.That(report.DueDate, Is.EqualTo(new DateOnly(2026, 6, 30)));
    }

    [Test]
    public async Task Had_disaridan_verilebilir()
    {
        var customer = await CustomerAsync("Anadolu", "1234567890");
        await InvoiceAsync(customer, "FTR-1", 3_000_00, 10);

        var standart = await _service.BuildAsync(2026, 5);
        var dusuk = await _service.BuildAsync(2026, 5, threshold: 1_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(standart.Sales.Lines, Is.Empty);
            Assert.That(dusuk.Sales.Lines, Has.Count.EqualTo(1));
        });
    }
}
