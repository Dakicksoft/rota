using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Inventory;
using Rota.Infrastructure.Inventory;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Inventory;

/// <summary>
/// Üçlü eşleştirme. Yalnızca faturaya bakarak ödemek, sipariş verilmemiş ya da hiç
/// teslim alınmamış malın ödenmesine yol açar; ödenecek tutarın dayanağı teslim alınan
/// miktardır.
/// </summary>
[TestFixture]
public sealed class ThreeWayMatchTests
{
    private static PurchaseOrderLine Line(decimal ordered, decimal received, long unitPrice)
    {
        var line = PurchaseOrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), "Yağ filtresi",
            StockValuation.ToScale(ordered), unitPrice);

        if (received > 0) line.Receive(StockValuation.ToScale(received));
        return line;
    }

    [Test]
    public void Tam_teslim_ve_dogru_tutar_eslesir()
    {
        var result = ThreeWayMatch.Evaluate([Line(10, 10, 500_00)], 5_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(MatchOutcome.Matched));
            Assert.That(result.CanPay, Is.True);
            Assert.That(result.Findings, Is.Empty);
        });
    }

    [Test]
    public void Odenecek_tutar_teslim_alinandan_hesaplanir()
    {
        // 10 sipariş, 6 teslim: ödenecek 3.000, sipariş tutarı 5.000.
        var result = ThreeWayMatch.Evaluate([Line(10, 6, 500_00)], 3_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.OrderedTotal, Is.EqualTo(5_000_00));
            Assert.That(result.ReceivedTotal, Is.EqualTo(3_000_00));
            Assert.That(result.Outcome, Is.EqualTo(MatchOutcome.Matched));
        });
    }

    [Test]
    public void Eksik_teslim_bulgusu_raporlanir()
    {
        var result = ThreeWayMatch.Evaluate([Line(10, 6, 500_00)], 3_000_00);

        Assert.That(result.Findings.Any(f => f.Contains("eksik teslim")), Is.True);
    }

    [Test]
    public void Hic_mal_gelmemisse_fatura_odenmez()
    {
        // Tolerans ne olursa olsun dayanaksız fatura geçmez.
        var result = ThreeWayMatch.Evaluate([Line(10, 0, 500_00)], 5_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(MatchOutcome.Mismatch));
            Assert.That(result.CanPay, Is.False);
            Assert.That(result.Findings[0], Does.Contain("dayanağı yok"));
        });
    }

    [Test]
    public void Kucuk_fark_tolerans_icinde_kalir()
    {
        // 5.000 üzerinden binde 10 = 50 TL; 30 TL fark kabul edilir.
        var result = ThreeWayMatch.Evaluate([Line(10, 10, 500_00)], 5_030_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(MatchOutcome.WithinTolerance));
            Assert.That(result.CanPay, Is.True);
        });
    }

    [Test]
    public void Tolerans_disindaki_fark_odemeyi_durdurur()
    {
        var result = ThreeWayMatch.Evaluate([Line(10, 10, 500_00)], 5_500_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(MatchOutcome.Mismatch));
            Assert.That(result.Difference, Is.EqualTo(500_00));
            Assert.That(result.Findings.Any(f => f.Contains("fazla")), Is.True);
        });
    }

    [Test]
    public void Eksik_fatura_da_isaretlenir()
    {
        var result = ThreeWayMatch.Evaluate([Line(10, 10, 500_00)], 4_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(MatchOutcome.Mismatch));
            Assert.That(result.Findings.Any(f => f.Contains("eksik")), Is.True);
        });
    }

    [Test]
    public void Kucuk_tutarda_mutlak_tolerans_gecerlidir()
    {
        // 50 TL'lik alımda binde 10 sadece 50 kuruş; 1 TL'lik fark yine kabul edilmeli.
        var result = ThreeWayMatch.Evaluate([Line(1, 1, 50_00)], 50_50);

        Assert.That(result.Outcome, Is.EqualTo(MatchOutcome.WithinTolerance));
    }

    [Test]
    public void Tolerans_disaridan_verilebilir()
    {
        var strict = ThreeWayMatch.Evaluate([Line(10, 10, 500_00)], 5_030_00, tolerancePermille: 1m);
        var loose = ThreeWayMatch.Evaluate([Line(10, 10, 500_00)], 5_030_00, tolerancePermille: 50m);

        Assert.Multiple(() =>
        {
            Assert.That(strict.Outcome, Is.EqualTo(MatchOutcome.Mismatch));
            Assert.That(loose.Outcome, Is.EqualTo(MatchOutcome.WithinTolerance));
        });
    }

    [Test]
    public void Siparis_edilenden_fazla_teslim_alinamaz()
    {
        var line = Line(10, 0, 500_00);

        Assert.Multiple(() =>
        {
            Assert.That(line.Receive(StockValuation.ToScale(11)), Is.False);
            Assert.That(line.Receive(StockValuation.ToScale(10)), Is.True);
            Assert.That(line.Receive(StockValuation.ToScale(1)), Is.False, "kalan kalmadı");
        });
    }
}

/// <summary>
/// Satın alma akışı. Kritik nokta mal kabulün iki işi birden yapması: sipariş kalemini
/// kapatır ve depoya giriş işler.
/// </summary>
[TestFixture]
public sealed class PurchasingServiceTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => PurchasingServiceTests.Now;
    }

    private sealed class StubLedger : ILedgerService
    {
        public Task<LedgerJournal> CreateJournalEntryAsync(
            JournalEntryRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(LedgerJournal.Create("YEV-00001", Guid.NewGuid(), Guid.NewGuid(),
                request.Amount, new DateOnly(2026, 6, 15)));

        public Task<LedgerAccount> GetOrCreateAccountAsync(string code, CancellationToken ct = default) =>
            Task.FromResult(LedgerAccount.Create(code, code, AccountType.Asset));

        public Task<int> ProvisionDefaultAccountsAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task<long> RecalculateBalanceAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult(0L);
    }

    private static long Qty(decimal quantity) => StockValuation.ToScale(quantity);

    private TestApplicationDbContext _db = null!;
    private InventoryService _inventory = null!;
    private PurchasingService _service = null!;
    private Vendor _vendor = null!;
    private Warehouse _warehouse = null!;
    private StockItem _item = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _inventory = new InventoryService(_db, new StubLedger(), new FixedClock());
        _service = new PurchasingService(_db, _inventory, new TestNumberSequences(_db), new FixedClock());

        _vendor = Vendor.Create("Beta Yedek Parça");
        _db.Vendors.Add(_vendor);
        await _db.SaveChangesAsync();

        _warehouse = await _inventory.CreateWarehouseAsync("MRK", "Merkez depo");
        _item = await _inventory.CreateItemAsync("FLT-001", "Yağ filtresi",
            StockCategory.SparePart, reorderLevel: Qty(10), preferredVendorId: _vendor.Id);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private Task<PurchaseOrder> OrderAsync(decimal quantity = 10, long unitPrice = 500_00) =>
        _service.CreateAsync(_vendor.Id, _warehouse.Id,
            [new PurchaseLineInput(_item.Id, "Yağ filtresi", Qty(quantity), unitPrice)]);

    private async Task<PurchaseOrder> ApprovedOrderAsync(decimal quantity = 10)
    {
        var order = await OrderAsync(quantity);
        await _service.SubmitAsync(order.Id);
        await _service.ApproveAsync(order.Id);
        return order;
    }

    private async Task<Guid> FirstLineIdAsync(Guid orderId) =>
        await _db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == orderId)
            .Select(l => l.Id).FirstAsync();

    [Test]
    public async Task Siparis_numarasi_yil_bazli_uretilir()
    {
        var first = await OrderAsync();
        var second = await OrderAsync();

        Assert.Multiple(() =>
        {
            Assert.That(first.Number, Is.EqualTo("SAS-2026-0001"));
            Assert.That(second.Number, Is.EqualTo("SAS-2026-0002"));
        });
    }

    [Test]
    public async Task Toplamlar_kalemlerden_hesaplanir()
    {
        var order = await OrderAsync(10, 500_00);

        Assert.Multiple(() =>
        {
            Assert.That(order.Subtotal, Is.EqualTo(5_000_00));
            Assert.That(order.TaxTotal, Is.EqualTo(1_000_00), "%20");
            Assert.That(order.Total, Is.EqualTo(6_000_00));
        });
    }

    [Test]
    public async Task Onaylanmamis_siparise_mal_kabul_yapilamaz()
    {
        var order = await OrderAsync();
        var lineId = await FirstLineIdAsync(order.Id);

        var result = await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lineId, Qty(5))]);

        Assert.That(result.Success, Is.False);
    }

    [Test]
    public async Task Mal_kabul_stogu_da_arttirir()
    {
        // İkisi tek işlemde olmalı; ayrılırsa sipariş kapanıp stok girmeyebilir.
        var order = await ApprovedOrderAsync();
        var lineId = await FirstLineIdAsync(order.Id);

        await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lineId, Qty(10))]);

        var item = await _db.StockItems.SingleAsync(i => i.Id == _item.Id);
        var reloaded = await _db.PurchaseOrders.SingleAsync(o => o.Id == order.Id);

        Assert.Multiple(() =>
        {
            Assert.That(item.Quantity, Is.EqualTo(Qty(10)));
            Assert.That(item.UnitCost, Is.EqualTo(500_00));
            Assert.That(reloaded.Status, Is.EqualTo(PurchaseOrderStatus.Received));
        });
    }

    [Test]
    public async Task Kismi_teslim_siparisi_acik_birakir()
    {
        var order = await ApprovedOrderAsync();
        var lineId = await FirstLineIdAsync(order.Id);

        await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lineId, Qty(6))]);

        var reloaded = await _db.PurchaseOrders.SingleAsync(o => o.Id == order.Id);
        var line = await _db.PurchaseOrderLines.SingleAsync(l => l.Id == lineId);

        Assert.Multiple(() =>
        {
            Assert.That(reloaded.Status, Is.EqualTo(PurchaseOrderStatus.PartiallyReceived));
            Assert.That(line.OutstandingQuantity, Is.EqualTo(Qty(4)));
        });
    }

    [Test]
    public async Task Kalandan_fazla_teslim_reddedilir_ve_stok_degismez()
    {
        var order = await ApprovedOrderAsync();
        var lineId = await FirstLineIdAsync(order.Id);

        var result = await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lineId, Qty(11))]);
        var item = await _db.StockItems.SingleAsync(i => i.Id == _item.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(item.Quantity, Is.Zero, "hiçbir satır işlenmemeli");
        });
    }

    [Test]
    public async Task Mali_girmis_siparis_iptal_edilemez()
    {
        var order = await ApprovedOrderAsync();
        var lineId = await FirstLineIdAsync(order.Id);
        await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lineId, Qty(5))]);

        var result = await _service.CancelAsync(order.Id, "Vazgeçildi");

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Does.Contain("iade"));
    }

    [Test]
    public async Task Onaylanmamis_siparis_iptal_edilebilir()
    {
        var order = await OrderAsync();

        Assert.That((await _service.CancelAsync(order.Id, "Vazgeçildi")).Success, Is.True);
    }

    [Test]
    public async Task Eslesen_fatura_siparisi_kapatir()
    {
        var order = await ApprovedOrderAsync();
        var lineId = await FirstLineIdAsync(order.Id);
        await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lineId, Qty(10))]);

        var result = await _service.AttachInvoiceAsync(order.Id, "FTR-9912", 5_000_00);
        var reloaded = await _db.PurchaseOrders.SingleAsync(o => o.Id == order.Id);

        Assert.That(result.Success, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.Status, Is.EqualTo(PurchaseOrderStatus.Closed));
            Assert.That(reloaded.InvoiceNumber, Is.EqualTo("FTR-9912"));
        });
    }

    [Test]
    public async Task Uyusmayan_fatura_baglanamaz()
    {
        var order = await ApprovedOrderAsync();
        var lineId = await FirstLineIdAsync(order.Id);
        await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lineId, Qty(10))]);

        var result = await _service.AttachInvoiceAsync(order.Id, "FTR-9912", 7_000_00);
        var reloaded = await _db.PurchaseOrders.SingleAsync(o => o.Id == order.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(reloaded.Status, Is.EqualTo(PurchaseOrderStatus.Received), "kapanmamalı");
        });
    }

    [Test]
    public async Task Mal_gelmeden_fatura_baglanamaz()
    {
        var order = await ApprovedOrderAsync();

        var result = await _service.AttachInvoiceAsync(order.Id, "FTR-9912", 5_000_00);

        Assert.That(result.Success, Is.False);
    }

    [Test]
    public async Task Kismi_teslimde_fatura_teslim_alinan_kadar_eslesir()
    {
        var order = await ApprovedOrderAsync();
        var lineId = await FirstLineIdAsync(order.Id);
        await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lineId, Qty(6))]);

        var match = await _service.MatchAsync(order.Id, 3_000_00);

        Assert.That(match!.Outcome, Is.EqualTo(MatchOutcome.Matched));
    }

    [Test]
    public async Task Kritik_seviyedeki_kalem_tedarikciye_gore_gruplanir()
    {
        await _inventory.ReceiveAsync(_item.Id, _warehouse.Id, Qty(4), 500_00);

        var suggestions = await _service.ReorderSuggestionsAsync();

        Assert.That(suggestions, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(suggestions[0].VendorName, Is.EqualTo("Beta Yedek Parça"));
            Assert.That(suggestions[0].Items[0].Code, Is.EqualTo("FLT-001"));
        });
    }

    [Test]
    public async Task Yeterli_stokta_oneri_cikmaz()
    {
        await _inventory.ReceiveAsync(_item.Id, _warehouse.Id, Qty(50), 500_00);

        Assert.That(await _service.ReorderSuggestionsAsync(), Is.Empty);
    }

    [Test]
    public async Task Olmayan_tedarikciyle_siparis_acilamaz()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _service.CreateAsync(Guid.NewGuid(), _warehouse.Id,
                [new PurchaseLineInput(_item.Id, "Filtre", Qty(1), 100_00)]));
    }

    [Test]
    public async Task Olmayan_siparis_null_eslesme_doner()
    {
        Assert.That(await _service.MatchAsync(Guid.NewGuid(), 100_00), Is.Null);
    }
}

/// <summary>
/// Mal kabulün atomikliği ve geri alınabilirliği.
///
/// <para>Önceki hâlde kabul yalnızca sipariş satırındaki sayacı artırıyordu: hangi
/// kabulde ne girdiği kayıtlı değildi, dolayısıyla yanlış kabul geri alınamıyordu.
/// Çok satırlı bir kabulün ortasında düşen adım da yarısı işlenmiş bir sipariş
/// bırakıyordu.</para>
/// </summary>
[TestFixture]
public sealed class GoodsReceiptTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => GoodsReceiptTests.Now;
    }

    private static long Qty(decimal quantity) => StockValuation.ToScale(quantity);

    private TestApplicationDbContext _db = null!;
    private InventoryService _inventory = null!;
    private LedgerService _ledger = null!;
    private PurchasingService _service = null!;
    private Vendor _vendor = null!;
    private Warehouse _warehouse = null!;
    private StockItem _filter = null!;
    private StockItem _tyre = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();

        var clock = new FixedClock();
        var rates = new ExchangeRateService(
            _db, new HttpClient(), clock, NullLogger<ExchangeRateService>.Instance);

        _ledger = new LedgerService(_db, clock, rates, new TestNumberSequences(_db));
        await _ledger.ProvisionDefaultAccountsAsync();

        _inventory = new InventoryService(_db, _ledger, clock);
        _service = new PurchasingService(_db, _inventory, new TestNumberSequences(_db), clock);

        _vendor = Vendor.Create("Beta Yedek Parça");
        _db.Vendors.Add(_vendor);
        await _db.SaveChangesAsync();

        _warehouse = await _inventory.CreateWarehouseAsync("MRK", "Merkez depo");
        _filter = await _inventory.CreateItemAsync("FLT-001", "Yağ filtresi", StockCategory.SparePart);
        _tyre = await _inventory.CreateItemAsync("LST-001", "Lastik", StockCategory.SparePart);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    /// <summary>İki kalemli, onaylanmış sipariş.</summary>
    private async Task<PurchaseOrder> OrderAsync()
    {
        var order = await _service.CreateAsync(_vendor.Id, _warehouse.Id,
        [
            new PurchaseLineInput(_filter.Id, "Yağ filtresi", Qty(10), 500_00),
            new PurchaseLineInput(_tyre.Id, "Lastik", Qty(4), 4_000_00),
        ]);

        await _service.SubmitAsync(order.Id);
        await _service.ApproveAsync(order.Id);
        return order;
    }

    private async Task<List<PurchaseOrderLine>> LinesAsync(Guid orderId) =>
        await _db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == orderId)
            .OrderBy(l => l.Sequence).ToListAsync();

    private async Task<long> BalanceAsync(Guid itemId) =>
        (await _db.StockBalances.FirstOrDefaultAsync(
            b => b.StockItemId == itemId && b.WarehouseId == _warehouse.Id))?.Quantity ?? 0;

    // ── Belge ────────────────────────────────────────────────────────────────

    [Test]
    public async Task Mal_kabul_belge_keser()
    {
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        var result = await _service.ReceiveAsync(order.Id,
            [new ReceiptLineInput(lines[0].Id, Qty(10))], deliveryNoteNumber: "IRS-9912");

        Assert.That(result.Success, Is.True);
        Assert.That(result.ReceiptId, Is.Not.Null);

        var receipt = await _db.GoodsReceipts.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(receipt.Number, Is.EqualTo("MK-2026-0001"));
            Assert.That(receipt.DeliveryNoteNumber, Is.EqualTo("IRS-9912"));
            Assert.That(receipt.TotalValue, Is.EqualTo(5_000_00));
            Assert.That(receipt.Status, Is.EqualTo(GoodsReceiptStatus.Posted));
        });
    }

    [Test]
    public async Task Kismi_kabul_ikinci_belge_uretir()
    {
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lines[0].Id, Qty(6))]);
        await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lines[0].Id, Qty(4))]);

        var receipts = await _db.GoodsReceipts.OrderBy(r => r.Number).ToListAsync();
        var received = (await LinesAsync(order.Id))[0].ReceivedQuantity;

        Assert.Multiple(() =>
        {
            Assert.That(receipts, Has.Count.EqualTo(2));
            Assert.That(receipts[1].Number, Is.EqualTo("MK-2026-0002"));
            Assert.That(received, Is.EqualTo(Qty(10)));
        });
    }

    [Test]
    public async Task Ayni_satir_iki_kez_gonderilirse_toplam_uzerinden_denetlenir()
    {
        // Tek tek bakan bir kontrol, 6+6=12 ile 10'luk satırı aşarak stoğu şişirirdi.
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        var result = await _service.ReceiveAsync(order.Id,
        [
            new ReceiptLineInput(lines[0].Id, Qty(6)),
            new ReceiptLineInput(lines[0].Id, Qty(6)),
        ]);

        var receiptCount = await _db.GoodsReceipts.CountAsync();
        var stock = await BalanceAsync(_filter.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(receiptCount, Is.Zero, "belge kesilmemeli");
            Assert.That(stock, Is.Zero, "stok girmemeli");
        });
    }

    [Test]
    public async Task Gecersiz_satir_tum_kabulu_durdurur()
    {
        // Doğrulama gönderimden önce: ilk kalem geçerli olsa bile hiçbir şey yazılmamalı,
        // yoksa stokla sipariş birbirinden ayrılır.
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        var result = await _service.ReceiveAsync(order.Id,
        [
            new ReceiptLineInput(lines[0].Id, Qty(5)),
            new ReceiptLineInput(lines[1].Id, Qty(99)),
        ]);

        var filterStock = await BalanceAsync(_filter.Id);
        var tyreStock = await BalanceAsync(_tyre.Id);
        var received = (await LinesAsync(order.Id))[0].ReceivedQuantity;
        var receipts = await _db.GoodsReceipts.CountAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(filterStock, Is.Zero);
            Assert.That(tyreStock, Is.Zero);
            Assert.That(received, Is.Zero);
            Assert.That(receipts, Is.Zero);
        });
    }

    // ── İptal ────────────────────────────────────────────────────────────────

    [Test]
    public async Task Iptal_stogu_ve_siparis_satirini_geri_alir()
    {
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        var receipt = await _service.ReceiveAsync(order.Id,
            [new ReceiptLineInput(lines[0].Id, Qty(10))]);

        var reversed = await _service.ReverseReceiptAsync(receipt.ReceiptId!.Value, "Yanlış mal geldi.");

        Assert.That(reversed.Success, Is.True);

        var afterLines = await LinesAsync(order.Id);
        var doc = await _db.GoodsReceipts.SingleAsync();

        var stock = await BalanceAsync(_filter.Id);

        Assert.Multiple(() =>
        {
            Assert.That(stock, Is.Zero, "mal depodan çıkmalı");
            Assert.That(afterLines[0].ReceivedQuantity, Is.Zero, "sipariş satırı geri alınmalı");
            Assert.That(doc.Status, Is.EqualTo(GoodsReceiptStatus.Reversed));
            Assert.That(doc.ReversalReason, Is.EqualTo("Yanlış mal geldi."));
        });
    }

    [Test]
    public async Task Tum_kabuller_iptal_edilince_siparis_onayli_hale_doner()
    {
        // "Kısmen teslim alındı" görünen ama hiç malı olmayan sipariş iptal edilemez hâle gelirdi.
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        var receipt = await _service.ReceiveAsync(order.Id,
            [new ReceiptLineInput(lines[0].Id, Qty(10))]);

        await _service.ReverseReceiptAsync(receipt.ReceiptId!.Value, "İade.");

        var after = await _db.PurchaseOrders.SingleAsync(o => o.Id == order.Id);
        Assert.That(after.Status, Is.EqualTo(PurchaseOrderStatus.Approved));
    }

    [Test]
    public async Task Tam_kabul_sonrasi_kismi_iptal_siparisi_kismen_teslim_yapar()
    {
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lines[0].Id, Qty(10))]);
        var second = await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lines[1].Id, Qty(4))]);

        Assert.That((await _db.PurchaseOrders.SingleAsync(o => o.Id == order.Id)).Status,
            Is.EqualTo(PurchaseOrderStatus.Received));

        await _service.ReverseReceiptAsync(second.ReceiptId!.Value, "Lastikler hasarlı.");

        Assert.That((await _db.PurchaseOrders.SingleAsync(o => o.Id == order.Id)).Status,
            Is.EqualTo(PurchaseOrderStatus.PartiallyReceived));
    }

    [Test]
    public async Task Kullanilan_mal_iptal_edilemez()
    {
        // Stok negatife düşerse depo kaydı gerçekle bağını koparır; iade ayrı bir süreçtir.
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        var receipt = await _service.ReceiveAsync(order.Id,
            [new ReceiptLineInput(lines[0].Id, Qty(10))]);

        await _inventory.IssueAsync(_filter.Id, _warehouse.Id, Qty(3));

        var reversed = await _service.ReverseReceiptAsync(receipt.ReceiptId!.Value, "İptal.");

        var stock = await BalanceAsync(_filter.Id);

        Assert.Multiple(() =>
        {
            Assert.That(reversed.Success, Is.False);
            Assert.That(reversed.Error, Does.Contain("iade"));
            Assert.That(stock, Is.EqualTo(Qty(7)), "stok bozulmamalı");
        });
    }

    [Test]
    public async Task Ayni_belge_iki_kez_iptal_edilemez()
    {
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        var receipt = await _service.ReceiveAsync(order.Id,
            [new ReceiptLineInput(lines[0].Id, Qty(10))]);

        await _service.ReverseReceiptAsync(receipt.ReceiptId!.Value, "İlk iptal.");
        var second = await _service.ReverseReceiptAsync(receipt.ReceiptId!.Value, "İkinci iptal.");

        Assert.That(second.Success, Is.False);
    }

    [Test]
    public async Task Iptal_giderlestirmez_satici_borcunu_azaltir()
    {
        // Mal kullanılmadı, hiç girmemiş sayılıyor: iktisap kaydı terslenir, gider doğmaz.
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        var receipt = await _service.ReceiveAsync(order.Id,
            [new ReceiptLineInput(lines[0].Id, Qty(10))]);

        await _service.ReverseReceiptAsync(receipt.ReceiptId!.Value, "İptal.");

        var stock = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.Merchandise);
        var payable = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.AccountsPayable);
        var expense = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.ServiceCost);

        Assert.Multiple(() =>
        {
            Assert.That(stock.Balance, Is.Zero, "153 sıfırlanmalı");
            Assert.That(payable.Balance, Is.Zero, "320 sıfırlanmalı");
            Assert.That(expense.Balance, Is.Zero, "iptal gider doğurmaz");
        });
    }

    [Test]
    public async Task Iptal_hareketi_ayri_tiple_kaydedilir()
    {
        // Sayım/fire raporlarına karışırsa depo performansı yanlış görünür.
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        var receipt = await _service.ReceiveAsync(order.Id,
            [new ReceiptLineInput(lines[0].Id, Qty(10))]);

        await _service.ReverseReceiptAsync(receipt.ReceiptId!.Value, "İptal.");

        var movements = await _db.StockMovements.OrderBy(m => m.Created).ToListAsync();

        Assert.Multiple(() =>
        {
            Assert.That(movements.Any(m => m.Type == StockMovementType.Purchase), Is.True);
            Assert.That(movements.Any(m => m.Type == StockMovementType.ReceiptReversal), Is.True);
            Assert.That(movements.Any(m => m.Type == StockMovementType.CountShortage), Is.False);
        });
    }

    [Test]
    public async Task Kabul_gecmisi_belgeleriyle_listelenir()
    {
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lines[0].Id, Qty(4))]);
        await _service.ReceiveAsync(order.Id, [new ReceiptLineInput(lines[1].Id, Qty(2))]);

        var receipts = await _service.ReceiptsAsync(order.Id);

        Assert.Multiple(() =>
        {
            Assert.That(receipts, Has.Count.EqualTo(2));
            Assert.That(receipts.All(r => r.Lines.Count == 1), Is.True);
            Assert.That(receipts.Sum(r => r.Receipt.TotalValue), Is.EqualTo(2_000_00 + 8_000_00));
        });
    }

    [Test]
    public async Task Faturasi_eslesmis_siparisin_kabulu_iptal_edilemez()
    {
        var order = await OrderAsync();
        var lines = await LinesAsync(order.Id);

        var receipt = await _service.ReceiveAsync(order.Id,
        [
            new ReceiptLineInput(lines[0].Id, Qty(10)),
            new ReceiptLineInput(lines[1].Id, Qty(4)),
        ]);

        await _service.AttachInvoiceAsync(order.Id, "FTR-1", 21_000_00);

        var reversed = await _service.ReverseReceiptAsync(receipt.ReceiptId!.Value, "İptal.");

        Assert.Multiple(() =>
        {
            Assert.That(reversed.Success, Is.False);
            Assert.That(reversed.Error, Does.Contain("fatura"));
        });
    }
}
