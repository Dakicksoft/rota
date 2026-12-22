using Rota.Application.Features.Credit;
using Rota.Domain.Credit;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Tests.Credit;

[TestFixture]
public sealed class CreditPolicyTests
{
    private const long Limit = 100_000_00;   // 100.000 TL

    private static CreditCheckResult Evaluate(
        long? limit = Limit, BillingStatus status = BillingStatus.Current,
        long openBalance = 0, long overdueBalance = 0, int overdueCount = 0,
        int oldestOverdueDays = 0, long newOrder = 0) =>
        CreditPolicy.Evaluate(
            limit, status,
            new CreditExposure(openBalance, overdueBalance, overdueCount, oldestOverdueDays),
            newOrder);

    [Test]
    public void Clean_Customer_Within_Limit_Is_Allowed()
    {
        var result = Evaluate(openBalance: 20_000_00, newOrder: 10_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.Decision, Is.EqualTo(CreditDecision.Allow));
            Assert.That(result.Exposure, Is.EqualTo(30_000_00));
            Assert.That(result.Available, Is.EqualTo(70_000_00));
            Assert.That(result.UtilizationPercent, Is.EqualTo(30));
            Assert.That(result.IsBlocked, Is.False);
        });
    }

    [Test]
    public void Blacklisted_Customer_Is_Blocked_Regardless_Of_Numbers()
    {
        var result = Evaluate(status: BillingStatus.Blacklisted);

        Assert.Multiple(() =>
        {
            Assert.That(result.Decision, Is.EqualTo(CreditDecision.Block));
            Assert.That(result.Reason, Does.Contain("kara liste"));
        });
    }

    [Test]
    public void On_Hold_Customer_Is_Blocked_Even_With_Zero_Balance()
    {
        // Bloke, rakamlardan bağımsız bir karardır: tahsilat yapılmadan iş alınmaz.
        var result = Evaluate(status: BillingStatus.OnHold);

        Assert.That(result.Decision, Is.EqualTo(CreditDecision.Block));
    }

    [Test]
    public void Watch_Status_Produces_At_Least_A_Warning()
    {
        var result = Evaluate(status: BillingStatus.Watch, openBalance: 1_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.Decision, Is.EqualTo(CreditDecision.Warn));
            Assert.That(result.NeedsAttention, Is.True);
        });
    }

    [Test]
    public void Exceeding_The_Limit_Requires_Approval()
    {
        var result = Evaluate(openBalance: 95_000_00, newOrder: 10_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.Decision, Is.EqualTo(CreditDecision.RequireApproval));
            Assert.That(result.Reason, Does.Contain("limit").IgnoreCase);
            Assert.That(result.Available, Is.EqualTo(-5_000_00), "aşım eksi bakiye olarak görünmeli");
        });
    }

    [Test]
    public void Exactly_At_The_Limit_Is_Not_An_Overrun()
    {
        var result = Evaluate(openBalance: 90_000_00, newOrder: 10_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.Decision, Is.EqualTo(CreditDecision.Warn), "doluluk %100 — uyarı beklenir");
            Assert.That(result.Available, Is.Zero);
        });
    }

    [Test]
    public void High_Utilisation_Warns_Before_The_Limit_Is_Hit()
    {
        var result = Evaluate(openBalance: 86_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.Decision, Is.EqualTo(CreditDecision.Warn));
            Assert.That(result.Reason, Does.Contain("Limit doluluğu"));
        });
    }

    [Test]
    public void Utilisation_Just_Below_Threshold_Stays_Silent()
    {
        var result = Evaluate(openBalance: 84_000_00);

        Assert.That(result.Decision, Is.EqualTo(CreditDecision.Allow));
    }

    [Test]
    public void Recent_Overdue_Invoice_Only_Warns()
    {
        // Vade + birkaç günlük ödeme gecikmesi olağandır.
        var result = Evaluate(openBalance: 10_000_00, overdueBalance: 3_000_00,
            overdueCount: 1, oldestOverdueDays: 3);

        Assert.Multiple(() =>
        {
            Assert.That(result.Decision, Is.EqualTo(CreditDecision.Warn));
            Assert.That(result.Reason, Does.Contain("Vadesi geçmiş"));
        });
    }

    [Test]
    public void Long_Overdue_Invoice_Requires_Approval_Even_Under_The_Limit()
    {
        // İki haftayı geçen gecikme tahsilat sorunudur; limit boş olsa bile.
        var result = Evaluate(openBalance: 5_000_00, overdueBalance: 5_000_00,
            overdueCount: 2, oldestOverdueDays: 30);

        Assert.Multiple(() =>
        {
            Assert.That(result.Decision, Is.EqualTo(CreditDecision.RequireApproval));
            Assert.That(result.Reason, Does.Contain("30 gündür"));
        });
    }

    [Test]
    public void Overdue_Exactly_At_The_Threshold_Requires_Approval()
    {
        var result = Evaluate(overdueBalance: 1_00, overdueCount: 1,
            oldestOverdueDays: CreditPolicy.OverdueApprovalDays);

        Assert.That(result.Decision, Is.EqualTo(CreditDecision.RequireApproval));
    }

    [Test]
    public void Customer_Without_A_Limit_Is_Not_Constrained_By_Amount()
    {
        // Peşin çalışan müşteride limit tanımlamanın anlamı yok.
        var result = Evaluate(limit: null, openBalance: 500_000_00, newOrder: 200_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.Decision, Is.EqualTo(CreditDecision.Allow));
            Assert.That(result.Available, Is.Null);
            Assert.That(result.UtilizationPercent, Is.Zero);
        });
    }

    [Test]
    public void Customer_Without_A_Limit_Still_Flags_Overdue_Debt()
    {
        var result = Evaluate(limit: null, overdueBalance: 40_000_00,
            overdueCount: 3, oldestOverdueDays: 45);

        Assert.That(result.Decision, Is.EqualTo(CreditDecision.RequireApproval));
    }

    [Test]
    public void The_Heaviest_Reason_Is_The_One_Reported()
    {
        // Hem limit aşımı hem eski borç varken hafif gerekçeyi göstermek yanıltır.
        var result = Evaluate(status: BillingStatus.Watch, openBalance: 120_000_00,
            overdueBalance: 20_000_00, overdueCount: 2, oldestOverdueDays: 40);

        Assert.Multiple(() =>
        {
            Assert.That(result.Decision, Is.EqualTo(CreditDecision.RequireApproval));
            Assert.That(result.Reason, Is.Not.EqualTo("Müşteri izlemede."));
        });
    }

    [Test]
    public void Negative_Order_Amount_Is_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Evaluate(newOrder: -1));
    }
}

[TestFixture]
public sealed class ContactCreditTermsTests
{
    private static readonly DateTime Now = new(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc);

    private static Contact Customer() => Contact.Create("Anadolu Gıda A.Ş.", "customer");

    [Test]
    public void New_Contact_Starts_Unrestricted()
    {
        var contact = Customer();

        Assert.Multiple(() =>
        {
            Assert.That(contact.CreditLimit, Is.Null);
            Assert.That(contact.BillingStatus, Is.EqualTo(BillingStatus.Current));
            Assert.That(contact.IsCustomer, Is.True);
        });
    }

    [Test]
    public void Hold_Reason_Is_Kept_While_On_Hold()
    {
        var contact = Customer();
        contact.SetCreditTerms(50_000_00, 30, BillingStatus.OnHold, "3 fatura ödenmedi", Now);

        Assert.Multiple(() =>
        {
            Assert.That(contact.CreditHoldReason, Is.EqualTo("3 fatura ödenmedi"));
            Assert.That(contact.CreditReviewedAt, Is.EqualTo(Now));
            Assert.That(contact.PaymentTermDays, Is.EqualTo(30));
        });
    }

    [Test]
    public void Clearing_The_Hold_Also_Clears_The_Reason()
    {
        // Eski gerekçenin ekranda kalması "hâlâ bloke mi" sorusunu doğurur.
        var contact = Customer();
        contact.SetCreditTerms(50_000_00, 30, BillingStatus.OnHold, "3 fatura ödenmedi", Now);
        contact.SetCreditTerms(50_000_00, 30, BillingStatus.Current, "3 fatura ödenmedi", Now);

        Assert.That(contact.CreditHoldReason, Is.Null);
    }

    [Test]
    public void Negative_Limit_Is_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Customer().SetCreditTerms(-1, 30, BillingStatus.Current, null));
    }

    [Test]
    public void Negative_Payment_Term_Is_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Customer().SetCreditTerms(1_000_00, -5, BillingStatus.Current, null));
    }
}

/// <summary>
/// Risk tablosunun veritabanı tarafı: hangi faturaların borç sayıldığı ve gecikmenin
/// nasıl hesaplandığı. Saf politika testleri bunu görmez.
/// </summary>
[TestFixture]
public sealed class CreditExposureCalculatorTests
{
    private static readonly Guid CompanyId = Guid.CreateVersion7();
    private static readonly Guid CustomerId = Guid.CreateVersion7();
    private static readonly DateTime Now = new(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc);

    private TestApplicationDbContext _db = null!;

    [SetUp]
    public void SetUp() => _db = TestApplicationDbContext.CreateInMemory();

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task AddInvoiceAsync(
        long amount, int dueInDays, InvoiceStatus status = InvoiceStatus.Sent,
        Guid? customerId = null, long paid = 0)
    {
        var invoice = LedgerInvoice.Create(
            $"FTR-{Guid.NewGuid():N}"[..12],
            DateOnly.FromDateTime(Now.AddDays(-30)),
            customerId: customerId ?? CustomerId,
            dueDate: DateOnly.FromDateTime(Now.AddDays(dueInDays)));

        invoice.CompanyId = CompanyId;
        invoice.Recalculate([LedgerInvoiceItem.Create(invoice.Id, "Nakliye", amount, taxRate: 0)]);

        if (status == InvoiceStatus.Canceled) invoice.Cancel();
        else if (status != InvoiceStatus.Draft) invoice.MarkSent(Now.AddDays(-29));

        _db.LedgerInvoices.Add(invoice);
        await _db.SaveChangesAsync();
    }

    private Task<CreditExposure> ExposureAsync() =>
        CreditExposureCalculator.ForCustomerAsync(_db, CustomerId, Now, CancellationToken.None);

    [Test]
    public async Task Customer_Without_Invoices_Has_No_Exposure()
    {
        Assert.That(await ExposureAsync(), Is.EqualTo(CreditExposure.None));
    }

    [Test]
    public async Task Open_Balance_Sums_Unpaid_Invoices()
    {
        await AddInvoiceAsync(10_000_00, dueInDays: 10);
        await AddInvoiceAsync(5_000_00, dueInDays: 20);

        var exposure = await ExposureAsync();

        Assert.Multiple(() =>
        {
            Assert.That(exposure.OpenBalance, Is.EqualTo(15_000_00));
            Assert.That(exposure.OverdueBalance, Is.Zero, "vadesi gelmemiş fatura gecikmiş sayıldı");
        });
    }

    [Test]
    public async Task Past_Due_Invoices_Are_Counted_Separately()
    {
        await AddInvoiceAsync(10_000_00, dueInDays: 10);
        await AddInvoiceAsync(3_000_00, dueInDays: -5);
        await AddInvoiceAsync(2_000_00, dueInDays: -40);

        var exposure = await ExposureAsync();

        Assert.Multiple(() =>
        {
            Assert.That(exposure.OpenBalance, Is.EqualTo(15_000_00));
            Assert.That(exposure.OverdueBalance, Is.EqualTo(5_000_00));
            Assert.That(exposure.OverdueInvoiceCount, Is.EqualTo(2));
            Assert.That(exposure.OldestOverdueDays, Is.EqualTo(40), "en eski gecikme raporlanmalı");
        });
    }

    [Test]
    public async Task Draft_And_Cancelled_Invoices_Are_Not_Debt()
    {
        // Taslak fatura henüz borç değildir; iptal edilen de sayılmaz.
        await AddInvoiceAsync(9_000_00, dueInDays: -10, InvoiceStatus.Draft);
        await AddInvoiceAsync(7_000_00, dueInDays: -10, InvoiceStatus.Canceled);

        Assert.That((await ExposureAsync()).OpenBalance, Is.Zero);
    }

    [Test]
    public async Task Another_Customers_Invoice_Is_Not_Included()
    {
        await AddInvoiceAsync(4_000_00, dueInDays: -10, customerId: Guid.CreateVersion7());

        Assert.That((await ExposureAsync()).OpenBalance, Is.Zero);
    }
}
