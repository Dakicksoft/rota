using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Application.Features.Credit;
using Rota.Domain.Entities;

namespace Rota.Tests.Credit;

/// <summary>
/// Riskin fatura kırılımı.
///
/// <para>Yabancı para faturasında ekranda yalnızca çevrilmiş tutar görünüyordu: operatör
/// 421.437,50 TL'lik riskin 12.500 dolarlık tek bir faturadan geldiğini anlayamıyor, rakamı
/// da doğrulayamıyordu.</para>
///
/// <para><b>Bu testin asıl işi:</b> kırılım ile risk toplamı ayrı sorgulardan geliyor.
/// Süzgeçleri ayrışırsa kırılımın toplamı ekranda yazan riski vermez ve operatör hangisine
/// güveneceğini bilemez.</para>
/// </summary>
[TestFixture]
public sealed class CreditInvoiceBreakdownTests
{
    private static readonly DateTime Now = new(2026, 8, 15, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid CompanyId = Guid.CreateVersion7();

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => CreditInvoiceBreakdownTests.Now;
    }

    private TestApplicationDbContext _db = null!;
    private Guid _customerId;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();

        var customer = Contact.Create("Zeynep Kaya", "customer");
        customer.CompanyId = CompanyId;
        _db.Contacts.Add(customer);
        _customerId = customer.Id;

        await _db.SaveChangesAsync();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task AddInvoiceAsync(
        string number, long amount, string currency = "TRY", decimal rate = 1m,
        int dueInDays = 10, bool cancel = false, bool draft = false)
    {
        var invoice = LedgerInvoice.Create(
            number, DateOnly.FromDateTime(Now.AddDays(-30)),
            customerId: _customerId, currency: currency,
            dueDate: DateOnly.FromDateTime(Now.AddDays(dueInDays)));

        invoice.CompanyId = CompanyId;
        invoice.SetExchangeRate(rate);
        invoice.Recalculate([LedgerInvoiceItem.Create(invoice.Id, "Nakliye", amount, taxRate: 0)]);

        if (cancel) invoice.Cancel();
        else if (!draft) invoice.MarkSent(Now.AddDays(-29));

        _db.LedgerInvoices.Add(invoice);
        await _db.SaveChangesAsync();
    }

    private async Task<IReadOnlyList<CreditInvoiceDto>> BreakdownAsync() =>
        await new GetCreditInvoicesHandler(_db, new FixedClock())
            .Handle(new GetCreditInvoicesQuery(_customerId), CancellationToken.None);

    [Test]
    public async Task Kirilim_toplami_riskle_ayni()
    {
        await AddInvoiceAsync("FTR-1", 18_000_00);
        await AddInvoiceAsync("FTR-2", 12_500_00, "USD", 33.715m);
        await AddInvoiceAsync("FTR-3", 32_000_00);

        // Ekrana girmemesi gerekenler: taslak ve iptal.
        await AddInvoiceAsync("FTR-TASLAK", 99_000_00, draft: true);
        await AddInvoiceAsync("FTR-IPTAL", 88_000_00, cancel: true);

        var breakdown = await BreakdownAsync();

        var exposure = await CreditExposureCalculator.ForCustomerAsync(
            _db, _customerId, Now, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(breakdown, Has.Count.EqualTo(3), "taslak ve iptal kırılımda olmamalı");
            Assert.That(breakdown.Sum(i => i.BaseAmount), Is.EqualTo(exposure.OpenBalance),
                "kırılımın toplamı ekrandaki riski vermeli");
            Assert.That(exposure.OpenBalance, Is.EqualTo(471_437_50));
        });
    }

    [Test]
    public async Task Yabanci_para_faturasi_kuruyla_geliyor()
    {
        await AddInvoiceAsync("FTR-USD", 12_500_00, "USD", 33.715m);

        var invoice = (await BreakdownAsync()).Single();

        Assert.Multiple(() =>
        {
            Assert.That(invoice.IsForeignCurrency, Is.True);
            Assert.That(invoice.Balance, Is.EqualTo(12_500_00), "belgenin kendi tutarı");
            Assert.That(invoice.Currency, Is.EqualTo("USD"));
            Assert.That(invoice.Rate, Is.EqualTo(33.715m));
            Assert.That(invoice.BaseAmount, Is.EqualTo(421_437_50), "limitle karşılaştırılan");
        });
    }

    [Test]
    public async Task Yerel_para_faturasi_yabanci_sayilmiyor()
    {
        await AddInvoiceAsync("FTR-TRY", 18_000_00);

        var invoice = (await BreakdownAsync()).Single();

        Assert.That(invoice.IsForeignCurrency, Is.False);
        Assert.That(invoice.BaseAmount, Is.EqualTo(invoice.Balance));
    }

    [Test]
    public async Task Vadesi_gecen_fatura_gun_sayisiyla_isaretleniyor()
    {
        await AddInvoiceAsync("FTR-GEC", 5_000_00, dueInDays: -20);

        var invoice = (await BreakdownAsync()).Single();

        Assert.That(invoice.IsOverdue, Is.True);
        Assert.That(invoice.OverdueDays, Is.EqualTo(20));
    }

    [Test]
    public async Task En_buyuk_fatura_basta_geliyor()
    {
        // Operatör önce neye bakacağını bilmeli; sıralama TL karşılığına göre.
        await AddInvoiceAsync("FTR-KUCUK", 1_000_00);
        await AddInvoiceAsync("FTR-BUYUK", 500_00, "USD", 33.715m);

        var breakdown = await BreakdownAsync();

        Assert.That(breakdown.First().Number, Is.EqualTo("FTR-BUYUK"),
            "500 USD, 1.000 TL'den büyük");
    }
}
