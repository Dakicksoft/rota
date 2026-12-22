using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Inventory;
using Rota.Infrastructure.Inventory;

namespace Rota.Tests.Inventory;

/// <summary>
/// Depo hareketleri ve stok muhasebesi. Kritik nokta depo bazında kontrol: toplam stok
/// yetse bile o depoda olmayan mal çıkamaz.
/// </summary>
[TestFixture]
public sealed class InventoryServiceTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => InventoryServiceTests.Now;
    }

    private sealed class RecordingLedger : ILedgerService
    {
        public List<JournalEntryRequest> Entries { get; } = [];

        public Task<LedgerJournal> CreateJournalEntryAsync(
            JournalEntryRequest request, CancellationToken cancellationToken = default)
        {
            Entries.Add(request);
            return Task.FromResult(LedgerJournal.Create(
                $"YEV-{Entries.Count:00000}", Guid.NewGuid(), Guid.NewGuid(), request.Amount,
                request.EntryDate ?? new DateOnly(2026, 6, 15), request.Type, request.Description));
        }

        public Task<LedgerAccount> GetOrCreateAccountAsync(string code, CancellationToken ct = default) =>
            Task.FromResult(LedgerAccount.Create(code, code, AccountType.Asset));

        public Task<int> ProvisionDefaultAccountsAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task<long> RecalculateBalanceAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult(0L);

        public JournalEntryRequest? For(string debit) =>
            Entries.FirstOrDefault(e => e.DebitAccountCode == debit);
    }

    private static long Qty(decimal quantity) => StockValuation.ToScale(quantity);

    private TestApplicationDbContext _db = null!;
    private RecordingLedger _ledger = null!;
    private InventoryService _service = null!;
    private Warehouse _main = null!;
    private Warehouse _branch = null!;
    private StockItem _item = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _ledger = new RecordingLedger();
        _service = new InventoryService(_db, _ledger, new FixedClock());

        _main = await _service.CreateWarehouseAsync("MRK", "Merkez depo");
        _branch = await _service.CreateWarehouseAsync("ANK", "Ankara depo");
        _item = await _service.CreateItemAsync("FLT-001", "Yağ filtresi", StockCategory.SparePart,
            reorderLevel: Qty(10));

        _ledger.Entries.Clear();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private Task<StockResult> ReceiveAsync(long quantity, long unitCost, Warehouse? warehouse = null) =>
        _service.ReceiveAsync(_item.Id, (warehouse ?? _main).Id, quantity, unitCost);

    [Test]
    public async Task Giris_stok_hesabini_borclandirir()
    {
        await ReceiveAsync(Qty(20), 150_00);

        var entry = _ledger.Entries.Single();

        Assert.Multiple(() =>
        {
            Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.Merchandise));
            Assert.That(entry.CreditAccountCode, Is.EqualTo(ChartOfAccounts.AccountsPayable));
            Assert.That(entry.Amount, Is.EqualTo(3_000_00));
        });
    }

    [Test]
    public async Task Cikis_hizmet_maliyetine_giderlesir()
    {
        // Yedek parça taşımanın doğrudan maliyetidir; genel yönetim gideri değil.
        await ReceiveAsync(Qty(20), 150_00);
        _ledger.Entries.Clear();

        await _service.IssueAsync(_item.Id, _main.Id, Qty(5));

        var entry = _ledger.Entries.Single();

        Assert.Multiple(() =>
        {
            Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.ServiceCost));
            Assert.That(entry.CreditAccountCode, Is.EqualTo(ChartOfAccounts.Merchandise));
            Assert.That(entry.Amount, Is.EqualTo(750_00));
        });
    }

    [Test]
    public async Task Ortalama_maliyet_girislerle_guncellenir()
    {
        await ReceiveAsync(Qty(10), 100_00);
        await ReceiveAsync(Qty(10), 200_00);

        var item = await _db.StockItems.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(item.Quantity, Is.EqualTo(Qty(20)));
            Assert.That(item.UnitCost, Is.EqualTo(150_00));
        });
    }

    [Test]
    public async Task Depoda_olmayan_mal_cikamaz()
    {
        // Toplam 20 var ama hepsi merkez depoda; Ankara'dan çıkış yapılamaz.
        await ReceiveAsync(Qty(20), 150_00);

        var result = await _service.IssueAsync(_item.Id, _branch.Id, Qty(1));

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("Bu depoda"));
        });
    }

    [Test]
    public async Task Stoktan_fazla_cikis_reddedilir()
    {
        await ReceiveAsync(Qty(5), 100_00);
        _ledger.Entries.Clear();

        var result = await _service.IssueAsync(_item.Id, _main.Id, Qty(6));

        Assert.That(result.Success, Is.False);
        Assert.That(_ledger.Entries, Is.Empty);
    }

    [Test]
    public async Task Transfer_toplam_stogu_degistirmez()
    {
        await ReceiveAsync(Qty(20), 150_00);
        _ledger.Entries.Clear();

        var result = await _service.TransferAsync(_item.Id, _main.Id, _branch.Id, Qty(8));

        var item = await _db.StockItems.SingleAsync();
        var balances = await _db.StockBalances.ToListAsync();

        Assert.That(result.Success, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(item.Quantity, Is.EqualTo(Qty(20)), "toplam değişmemeli");
            Assert.That(item.TotalValue, Is.EqualTo(3_000_00));
            Assert.That(balances.Single(b => b.WarehouseId == _main.Id).Quantity, Is.EqualTo(Qty(12)));
            Assert.That(balances.Single(b => b.WarehouseId == _branch.Id).Quantity, Is.EqualTo(Qty(8)));
        });
    }

    [Test]
    public async Task Transfer_muhasebe_kaydi_dogurmaz()
    {
        // Mal yer değiştirdi, varlık toplamı değişmedi.
        await ReceiveAsync(Qty(20), 150_00);
        _ledger.Entries.Clear();

        await _service.TransferAsync(_item.Id, _main.Id, _branch.Id, Qty(8));

        Assert.That(_ledger.Entries, Is.Empty);
    }

    [Test]
    public async Task Transfer_iki_hareket_kaydeder()
    {
        await ReceiveAsync(Qty(20), 150_00);
        await _service.TransferAsync(_item.Id, _main.Id, _branch.Id, Qty(8));

        var movements = await _db.StockMovements
            .Where(m => m.Type == StockMovementType.TransferIn || m.Type == StockMovementType.TransferOut)
            .ToListAsync();

        Assert.That(movements, Has.Count.EqualTo(2));
        Assert.That(movements.Sum(m => m.Quantity), Is.Zero, "iki hareket birbirini götürür");
    }

    [Test]
    public async Task Ayni_depoya_transfer_reddedilir()
    {
        await ReceiveAsync(Qty(20), 150_00);

        var result = await _service.TransferAsync(_item.Id, _main.Id, _main.Id, Qty(5));

        Assert.That(result.Success, Is.False);
    }

    [Test]
    public async Task Kaynak_depoda_yetersiz_stokla_transfer_olmaz()
    {
        await ReceiveAsync(Qty(5), 100_00);

        var result = await _service.TransferAsync(_item.Id, _main.Id, _branch.Id, Qty(10));

        Assert.That(result.Success, Is.False);
    }

    [Test]
    public async Task Sayim_fazlasi_stogu_artirir()
    {
        await ReceiveAsync(Qty(10), 150_00);
        _ledger.Entries.Clear();

        await _service.CountAsync(_item.Id, _main.Id, Qty(12));

        var item = await _db.StockItems.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(item.Quantity, Is.EqualTo(Qty(12)));
            Assert.That(item.UnitCost, Is.EqualTo(150_00), "ortalama değişmemeli");
        });
    }

    [Test]
    public async Task Sayim_eksigi_fire_olarak_giderlesir()
    {
        await ReceiveAsync(Qty(10), 150_00);
        _ledger.Entries.Clear();

        await _service.CountAsync(_item.Id, _main.Id, Qty(8));

        var entry = _ledger.Entries.Single();

        Assert.Multiple(() =>
        {
            Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.ServiceCost));
            Assert.That(entry.Amount, Is.EqualTo(300_00));
        });
    }

    [Test]
    public async Task Sayim_tutuyorsa_hareket_dogmaz()
    {
        await ReceiveAsync(Qty(10), 150_00);
        _ledger.Entries.Clear();

        var result = await _service.CountAsync(_item.Id, _main.Id, Qty(10));

        Assert.That(result.Success, Is.True);
        Assert.That(_ledger.Entries, Is.Empty);
    }

    [Test]
    public async Task Kritik_seviyenin_altindaki_kalem_isaretlenir()
    {
        await ReceiveAsync(Qty(8), 150_00);

        var onHand = await _service.OnHandAsync(reorderOnly: true);

        Assert.That(onHand, Has.Count.EqualTo(1));
        Assert.That(onHand[0].NeedsReorder, Is.True);
    }

    [Test]
    public async Task Kritik_seviyenin_ustundeki_kalem_uyari_vermez()
    {
        await ReceiveAsync(Qty(50), 150_00);

        Assert.That(await _service.OnHandAsync(reorderOnly: true), Is.Empty);
    }

    [Test]
    public async Task Depo_suzgeci_o_depoda_bulunmayan_kalemi_gizler()
    {
        await ReceiveAsync(Qty(20), 150_00);

        var main = await _service.OnHandAsync(_main.Id);
        var branch = await _service.OnHandAsync(_branch.Id);

        Assert.Multiple(() =>
        {
            Assert.That(main, Has.Count.EqualTo(1));
            Assert.That(branch, Is.Empty);
        });
    }

    [Test]
    public async Task Hareket_gecmisi_yeniden_eskiye_siralanir()
    {
        await _service.ReceiveAsync(_item.Id, _main.Id, Qty(10), 100_00,
            date: new DateOnly(2026, 6, 1));

        await _service.ReceiveAsync(_item.Id, _main.Id, Qty(10), 120_00,
            date: new DateOnly(2026, 6, 10));

        var movements = await _service.MovementsAsync(_item.Id);

        Assert.That(movements[0].MovementDate, Is.EqualTo(new DateOnly(2026, 6, 10)));
    }

    [Test]
    public async Task Olmayan_depoya_giris_reddedilir()
    {
        var result = await _service.ReceiveAsync(_item.Id, Guid.NewGuid(), Qty(5), 100_00);

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Does.Contain("Depo bulunamadı"));
    }

    [Test]
    public async Task Musteri_mali_stok_hesabina_yazilmaz()
    {
        // Emanet mal bizim varlığımız değildir; 153'e girmez.
        var goods = await _service.CreateItemAsync("EMN-001", "Müşteri paleti",
            StockCategory.CustomerGoods);

        _ledger.Entries.Clear();
        await _service.ReceiveAsync(goods.Id, _main.Id, Qty(5), 0);

        Assert.That(_ledger.Entries, Is.Empty, "bedelsiz emanet kayıt doğurmaz");
        Assert.That(goods.LedgerAccountCode, Is.EqualTo(ChartOfAccounts.OtherReceivables));
    }
}
