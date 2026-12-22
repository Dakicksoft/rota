using Rota.Application.Features.Ledger.CurrentAccount;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Cari listesinin toplu okuması.
///
/// <para><b>Bulunan sorun:</b> liste her müşteri ve tedarikçi için ayrı ayrı hareket
/// sorguları açıyordu (N+1). Yüz carili bir filoda ekran birkaç yüz sorgu çalıştırıyor ve
/// cari sayısıyla doğrusal yavaşlıyordu.</para>
///
/// <para><b>Bu testin asıl işi:</b> toplu okuma ile tek taraflı okuma ayrı kod yolları.
/// Ayrışırlarsa listedeki bakiye ile ekstredeki kapanış birbirini tutmaz ve hangisinin
/// doğru olduğu anlaşılmaz. Test ikisini aynı veriyle karşılaştırıyor.</para>
/// </summary>
[TestFixture]
public sealed class CurrentAccountBatchReadTests
{
    private TestApplicationDbContext _db = null!;
    private Guid _customerId;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();

        var customer = Contact.Create("Zeynep Kaya", "customer");
        _db.Contacts.Add(customer);
        _customerId = customer.Id;

        // İki TL faturası + bir dolar faturası: kur çevriminin iki yolda da aynı
        // uygulandığını görmek için.
        _db.LedgerInvoices.Add(Invoice("FTR-1", new DateOnly(2026, 6, 14), 18_000_00));
        _db.LedgerInvoices.Add(Invoice("FTR-2", new DateOnly(2026, 7, 29), 32_000_00));

        var usd = Invoice("FTR-3", new DateOnly(2026, 7, 27), 12_500_00, "USD");
        usd.SetExchangeRate(34.20m);
        _db.LedgerInvoices.Add(usd);

        _db.CurrentAccountOpenings.Add(CurrentAccountOpening.Create(
            _customerId, PartyKind.Customer, 5_000_00, new DateOnly(2026, 1, 1)));

        _db.CurrentAccountAdjustments.Add(CurrentAccountAdjustment.Create(
            _customerId, PartyKind.Customer, -2_500_00, new DateOnly(2026, 8, 1), "İade", "610"));

        await _db.SaveChangesAsync();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private LedgerInvoice Invoice(string number, DateOnly issued, long total, string currency = "TRY")
    {
        var invoice = LedgerInvoice.Create(number, issued, _customerId, "contact", currency: currency);
        invoice.Recalculate([LedgerInvoiceItem.Create(invoice.Id, "Taşıma", total, taxRate: 0m)]);
        invoice.MarkSent(issued.ToDateTime(TimeOnly.MinValue));

        return invoice;
    }

    [Test]
    public async Task Toplu_okuma_tek_tarafli_okumayla_ayni_sonucu_veriyor()
    {
        var tekil = await CurrentAccountReader.MovementsAsync(
            _db, _customerId, PartyKind.Customer, CancellationToken.None);

        var toplu = await CurrentAccountReader.MovementsByPartyAsync(
            _db, [_customerId], PartyKind.Customer, CancellationToken.None);

        var topluHareketler = toplu[_customerId];

        Assert.Multiple(() =>
        {
            Assert.That(topluHareketler, Has.Count.EqualTo(tekil.Count),
                "iki yol aynı hareketleri üretmeli");

            Assert.That(topluHareketler.Sum(m => m.Debit - m.Credit),
                Is.EqualTo(tekil.Sum(m => m.Debit - m.Credit)),
                "listedeki bakiye ile ekstredeki kapanış tutmalı");
        });
    }

    [Test]
    public async Task Toplu_okuma_devir_ve_dekontu_iceriyor()
    {
        var toplu = await CurrentAccountReader.MovementsByPartyAsync(
            _db, [_customerId], PartyKind.Customer, CancellationToken.None);

        var kinds = toplu[_customerId].Select(m => m.Kind).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(kinds, Does.Contain(StatementMovementKind.Opening));
            Assert.That(kinds, Does.Contain(StatementMovementKind.Adjustment));
            Assert.That(kinds.Count(k => k == StatementMovementKind.Invoice), Is.EqualTo(3));
        });
    }

    [Test]
    public async Task Dolar_faturasi_toplu_okumada_da_ceviriliyor()
    {
        var toplu = await CurrentAccountReader.MovementsByPartyAsync(
            _db, [_customerId], PartyKind.Customer, CancellationToken.None);

        var dolar = toplu[_customerId].Single(m => m.OriginalCurrency == "USD");

        Assert.That(dolar.Debit, Is.EqualTo(427_500_00), "12.500 × 34,20");
        Assert.That(dolar.OriginalAmount, Is.EqualTo(12_500_00));
    }

    [Test]
    public async Task Hareketi_olmayan_taraf_listede_bos_geliyor()
    {
        var bos = Guid.CreateVersion7();

        var toplu = await CurrentAccountReader.MovementsByPartyAsync(
            _db, [bos], PartyKind.Customer, CancellationToken.None);

        Assert.That(toplu.GetValueOrDefault(bos), Is.Null.Or.Empty);
    }

    [Test]
    public async Task Bos_liste_sorgu_acmiyor()
    {
        var toplu = await CurrentAccountReader.MovementsByPartyAsync(
            _db, [], PartyKind.Customer, CancellationToken.None);

        Assert.That(toplu, Is.Empty);
    }
}
