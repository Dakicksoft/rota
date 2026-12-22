using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Tests.Ledger;

[TestFixture]
public sealed class LedgerAccountTests
{
    [Test]
    public void Asset_and_expense_accounts_are_debit_normal()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LedgerAccount.IsDebitNormal(AccountType.Asset), Is.True);
            Assert.That(LedgerAccount.IsDebitNormal(AccountType.Expense), Is.True);
            Assert.That(LedgerAccount.IsDebitNormal(AccountType.Liability), Is.False);
            Assert.That(LedgerAccount.IsDebitNormal(AccountType.Equity), Is.False);
            Assert.That(LedgerAccount.IsDebitNormal(AccountType.Revenue), Is.False);
        });
    }

    [Test]
    public void Debit_increases_asset_and_decreases_revenue()
    {
        var cash = LedgerAccount.Create(ChartOfAccounts.Cash, "Kasa", AccountType.Asset);
        var sales = LedgerAccount.Create(ChartOfAccounts.DomesticSales, "Yurt İçi Satışlar", AccountType.Revenue);

        cash.ApplyEntry(10_000, debit: true);
        sales.ApplyEntry(10_000, debit: true);

        Assert.Multiple(() =>
        {
            Assert.That(cash.Balance, Is.EqualTo(10_000), "Borç, aktif hesabı artırır.");
            Assert.That(sales.Balance, Is.EqualTo(-10_000), "Borç, gelir hesabını azaltır.");
        });
    }

    [Test]
    public void Credit_increases_liability_and_revenue()
    {
        var vat = LedgerAccount.Create(ChartOfAccounts.CalculatedVat, "Hesaplanan KDV", AccountType.Liability);
        var sales = LedgerAccount.Create(ChartOfAccounts.DomesticSales, "Yurt İçi Satışlar", AccountType.Revenue);

        vat.ApplyEntry(2_000, debit: false);
        sales.ApplyEntry(10_000, debit: false);

        Assert.Multiple(() =>
        {
            Assert.That(vat.Balance, Is.EqualTo(2_000));
            Assert.That(sales.Balance, Is.EqualTo(10_000));
        });
    }

    [Test]
    public void Sale_entry_keeps_the_books_balanced()
    {
        // Borç 120 Alıcılar 12.000 / alacak 600 Satışlar 10.000 + 391 KDV 2.000
        var ar = LedgerAccount.Create(ChartOfAccounts.AccountsReceivable, "Alıcılar", AccountType.Asset);
        var sales = LedgerAccount.Create(ChartOfAccounts.DomesticSales, "Satışlar", AccountType.Revenue);
        var vat = LedgerAccount.Create(ChartOfAccounts.CalculatedVat, "Hesaplanan KDV", AccountType.Liability);

        ar.ApplyEntry(10_000, debit: true);
        sales.ApplyEntry(10_000, debit: false);
        ar.ApplyEntry(2_000, debit: true);
        vat.ApplyEntry(2_000, debit: false);

        // Aktif = Pasif + Gelir (özkaynak etkisi) → 12.000 = 2.000 + 10.000
        Assert.That(ar.Balance, Is.EqualTo(vat.Balance + sales.Balance));
    }

    [Test]
    public void Journal_rejects_same_account_on_both_sides()
    {
        var accountId = Guid.CreateVersion7();

        Assert.Throws<ArgumentException>(() => LedgerJournal.Create(
            "YEV-00001", accountId, accountId, 1_000, new DateOnly(2026, 1, 1)));
    }

    [Test]
    public void Journal_rejects_non_positive_amount()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LedgerJournal.Create(
            "YEV-00001", Guid.CreateVersion7(), Guid.CreateVersion7(), 0, new DateOnly(2026, 1, 1)));
    }

    [Test]
    public void Default_chart_of_accounts_covers_the_codes_automatic_entries_use()
    {
        var codes = ChartOfAccounts.Defaults.Select(d => d.Code).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(codes, Does.Contain(ChartOfAccounts.Cash));
            Assert.That(codes, Does.Contain(ChartOfAccounts.AccountsReceivable));
            Assert.That(codes, Does.Contain(ChartOfAccounts.DomesticSales));
            Assert.That(codes, Does.Contain(ChartOfAccounts.CalculatedVat));
            Assert.That(codes, Does.Contain(ChartOfAccounts.OtherPayables));
            Assert.That(codes.Distinct().Count(), Is.EqualTo(codes.Count), "Hesap kodları tekil olmalı.");
        });
    }
}

[TestFixture]
public sealed class LedgerInvoiceTests
{
    private static readonly DateOnly Today = new(2026, 3, 10);
    private static readonly DateTime Now = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private static (LedgerInvoice Invoice, List<LedgerInvoiceItem> Items) BuildInvoice(
        params (string Desc, long UnitPrice, decimal Qty, decimal Vat)[] lines)
    {
        var invoice = LedgerInvoice.Create("RTA2026000001", Today, dueDate: Today.AddDays(14));
        var items = lines
            .Select((l, i) => LedgerInvoiceItem.Create(invoice.Id, l.Desc, l.UnitPrice, l.Qty, l.Vat, sequence: i + 1))
            .ToList();

        invoice.Recalculate(items);
        return (invoice, items);
    }

    [Test]
    public void Line_total_and_vat_are_computed_per_line()
    {
        var item = LedgerInvoiceItem.Create(Guid.CreateVersion7(), "Taşıma", 10_000, quantity: 3, taxRate: VatRates.Standard);

        Assert.Multiple(() =>
        {
            Assert.That(item.LineTotal, Is.EqualTo(30_000));
            Assert.That(item.TaxAmount, Is.EqualTo(6_000), "%20 KDV");
        });
    }

    [Test]
    public void Discount_reduces_the_line_before_vat()
    {
        var item = LedgerInvoiceItem.Create(
            Guid.CreateVersion7(), "Taşıma", 10_000, quantity: 1, taxRate: VatRates.Standard, discount: 2_000);

        Assert.Multiple(() =>
        {
            Assert.That(item.LineTotal, Is.EqualTo(8_000));
            Assert.That(item.TaxAmount, Is.EqualTo(1_600), "KDV iskonto sonrası tutar üzerinden");
        });
    }

    [Test]
    public void Mixed_vat_rates_sum_correctly()
    {
        var (invoice, _) = BuildInvoice(
            ("Taşıma", 10_000, 1, VatRates.Standard),      // 10.000 + 2.000
            ("Gıda kolisi", 5_000, 2, VatRates.Reduced));  // 10.000 + 1.000

        Assert.Multiple(() =>
        {
            Assert.That(invoice.Subtotal, Is.EqualTo(20_000));
            Assert.That(invoice.TaxTotal, Is.EqualTo(3_000));
            Assert.That(invoice.Total, Is.EqualTo(23_000));
            Assert.That(invoice.Balance, Is.EqualTo(23_000));
        });
    }

    [Test]
    public void Partial_payment_sets_partial_status_and_remaining_balance()
    {
        var (invoice, _) = BuildInvoice(("Taşıma", 10_000, 1, VatRates.Standard));

        var ok = invoice.RecordPayment(5_000, Now);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Partial));
            Assert.That(invoice.AmountPaid, Is.EqualTo(5_000));
            Assert.That(invoice.Balance, Is.EqualTo(7_000));
        });
    }

    [Test]
    public void Full_payment_marks_paid_and_zeroes_balance()
    {
        var (invoice, _) = BuildInvoice(("Taşıma", 10_000, 1, VatRates.Standard));

        invoice.RecordPayment(invoice.Total, Now);

        Assert.Multiple(() =>
        {
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Paid));
            Assert.That(invoice.Balance, Is.Zero);
            Assert.That(invoice.PaidAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public void Overpayment_is_rejected()
    {
        var (invoice, _) = BuildInvoice(("Taşıma", 10_000, 1, VatRates.Standard));

        var ok = invoice.RecordPayment(invoice.Total + 1, Now);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False, "Bakiyeden fazla tahsilat kabul edilmemeli.");
            Assert.That(invoice.AmountPaid, Is.Zero);
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Draft));
        });
    }

    [Test]
    public void Only_sent_invoices_past_due_become_overdue()
    {
        var (draft, _) = BuildInvoice(("Taşıma", 10_000, 1, VatRates.Standard));
        var (sent, _) = BuildInvoice(("Taşıma", 10_000, 1, VatRates.Standard));
        sent.MarkSent(Now);

        Assert.Multiple(() =>
        {
            Assert.That(draft.MarkOverdueIfDue(Today.AddDays(30)), Is.False, "Taslak vadesi geçmiş sayılmaz.");
            Assert.That(sent.MarkOverdueIfDue(Today.AddDays(10)), Is.False, "Vade gelmeden geçmiş sayılmaz.");
            Assert.That(sent.MarkOverdueIfDue(Today.AddDays(30)), Is.True);
            Assert.That(sent.Status, Is.EqualTo(InvoiceStatus.Overdue));
        });
    }

    [Test]
    public void Zero_rated_line_produces_no_vat()
    {
        var (invoice, _) = BuildInvoice(("İstisna hizmet", 10_000, 1, VatRates.Zero));

        Assert.Multiple(() =>
        {
            Assert.That(invoice.TaxTotal, Is.Zero);
            Assert.That(invoice.Total, Is.EqualTo(invoice.Subtotal));
        });
    }
}
