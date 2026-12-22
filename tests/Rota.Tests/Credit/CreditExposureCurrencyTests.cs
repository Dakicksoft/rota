using Rota.Application.Features.Credit;
using Rota.Domain.Credit;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Tests.Credit;

/// <summary>
/// Cari riskinde para birimi.
///
/// <para><b>Bulunan hata:</b> risk fatura bakiyelerini çevirmeden topluyordu. Gerçek veride
/// Zeynep Kaya'nın açık faturaları 18.000 TL, <b>12.500 USD</b> ve 32.000 TL'ydi; ekran
/// riski "62.500,00 TL" gösteriyor, 100.000 TL'lik limitte %62,5 doluluk ve 37.500 TL boşluk
/// olduğunu söylüyordu. Gerçek risk 471.437,50 TL — limitin 4,7 katı.</para>
///
/// <para><b>Neden sadece görüntü değil:</b> aynı hesaplayıcı sipariş oluştururken de
/// çalışıyor (<c>CreateOrderCommand</c>). Limitini kat kat aşmış müşterinin siparişi
/// onaysız geçiyordu.</para>
/// </summary>
[TestFixture]
public sealed class CreditExposureCurrencyTests
{
    private static readonly DateTime Now = new(2026, 8, 15, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid CompanyId = Guid.CreateVersion7();

    private const decimal Kur = 33.715m;
    private const long Limit = 100_000_00;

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

    private async Task AddInvoiceAsync(long amount, string currency = "TRY", decimal rate = 1m)
    {
        var invoice = LedgerInvoice.Create(
            $"FTR-{Guid.NewGuid():N}"[..12], DateOnly.FromDateTime(Now.AddDays(-30)),
            customerId: _customerId, currency: currency,
            dueDate: DateOnly.FromDateTime(Now.AddDays(10)));

        invoice.CompanyId = CompanyId;
        invoice.SetExchangeRate(rate);
        invoice.Recalculate([LedgerInvoiceItem.Create(invoice.Id, "Nakliye", amount, taxRate: 0)]);
        invoice.MarkSent(Now.AddDays(-29));

        _db.LedgerInvoices.Add(invoice);
        await _db.SaveChangesAsync();
    }

    private Task<CreditExposure> ExposureAsync() =>
        CreditExposureCalculator.ForCustomerAsync(_db, _customerId, Now, CancellationToken.None);

    [Test]
    public async Task Dolar_faturasi_lira_sayilmiyor()
    {
        await AddInvoiceAsync(18_000_00);
        await AddInvoiceAsync(12_500_00, "USD", Kur);
        await AddInvoiceAsync(32_000_00);

        var exposure = await ExposureAsync();

        // 18.000 + (12.500 × 33,715 = 421.437,50) + 32.000
        Assert.Multiple(() =>
        {
            Assert.That(exposure.OpenBalance, Is.EqualTo(471_437_50));
            Assert.That(exposure.OpenBalance, Is.Not.EqualTo(62_500_00),
                "çevrilmeden toplanan eski hatalı değer");
        });
    }

    [Test]
    public async Task Limiti_asan_dolar_faturasi_onaya_dusuruyor()
    {
        // Asıl mesele bu: eski hâlde karar "Serbest" çıkıyor, limitini 4,7 kat aşmış
        // müşterinin siparişi onaysız geçiyordu.
        await AddInvoiceAsync(12_500_00, "USD", Kur);

        var exposure = await ExposureAsync();
        var result = CreditPolicy.Evaluate(Limit, BillingStatus.Current, exposure);

        Assert.Multiple(() =>
        {
            Assert.That(result.Decision, Is.EqualTo(CreditDecision.RequireApproval));
            Assert.That(result.Reason, Does.Contain("Kredi limiti aşılıyor"));
            Assert.That(result.Available, Is.LessThan(0), "limit aşıldı");
        });
    }

    [Test]
    public async Task Cevrilmeseydi_karar_serbest_cikardi()
    {
        // Hatanın etkisini doğrudan gösteriyor: aynı fatura, çevrilmemiş tutarla
        // değerlendirilirse sınırlar içinde görünüyor.
        await AddInvoiceAsync(12_500_00, "USD", Kur);

        var cevrilmemis = CreditPolicy.Evaluate(
            Limit, BillingStatus.Current, new CreditExposure(OpenBalance: 12_500_00));

        var gercek = CreditPolicy.Evaluate(Limit, BillingStatus.Current, await ExposureAsync());

        Assert.Multiple(() =>
        {
            Assert.That(cevrilmemis.Decision, Is.EqualTo(CreditDecision.Allow));
            Assert.That(gercek.Decision, Is.EqualTo(CreditDecision.RequireApproval));
        });
    }

    [Test]
    public async Task Yerel_para_faturasi_degismiyor()
    {
        await AddInvoiceAsync(45_000_00);

        var exposure = await ExposureAsync();

        Assert.That(exposure.OpenBalance, Is.EqualTo(45_000_00), "kur 1 iken tutar değişmemeli");
    }

    [Test]
    public async Task Vadesi_gecmis_tutar_da_ceviriliyor()
    {
        var invoice = LedgerInvoice.Create(
            "FTR-GECIKMIS", DateOnly.FromDateTime(Now.AddDays(-60)),
            customerId: _customerId, currency: "USD",
            dueDate: DateOnly.FromDateTime(Now.AddDays(-20)));

        invoice.CompanyId = CompanyId;
        invoice.SetExchangeRate(Kur);
        invoice.Recalculate([LedgerInvoiceItem.Create(invoice.Id, "Nakliye", 1_000_00, taxRate: 0)]);
        invoice.MarkSent(Now.AddDays(-59));

        _db.LedgerInvoices.Add(invoice);
        await _db.SaveChangesAsync();

        var exposure = await ExposureAsync();

        Assert.Multiple(() =>
        {
            Assert.That(exposure.OverdueBalance, Is.EqualTo(33_715_00), "1.000 × 33,715");
            Assert.That(exposure.OverdueInvoiceCount, Is.EqualTo(1));
        });
    }
}
