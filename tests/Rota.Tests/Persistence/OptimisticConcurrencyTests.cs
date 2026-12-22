using Microsoft.EntityFrameworkCore;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Inventory;

namespace Rota.Tests.Persistence;

/// <summary>
/// İyimser kilit. Korunan değişmez tek cümle: <b>iki eşzamanlı güncellemeden ikincisi
/// birincinin sonucunu sessizce ezemez.</b>
///
/// <para>Testler iki ayrı <c>DbContext</c> kullanıyor — gerçek senaryo bu: iki HTTP
/// isteği, iki ayrı scope, ikisi de aynı satırı okuyor. Tek context içinde kimlik
/// haritası aynı nesneyi döndüreceği için çakışma hiç doğmaz ve test yalancı yeşil verir.</para>
/// </summary>
[TestFixture]
public sealed class OptimisticConcurrencyTests
{
    private string _database = null!;

    [SetUp]
    public void SetUp() => _database = $"concurrency-{Guid.NewGuid()}";

    private TestApplicationDbContext Session() => TestApplicationDbContext.CreateInMemory(_database);

    // ── Muhasebe hesabı bakiyesi ─────────────────────────────────────────────

    [Test]
    public async Task Esanzamanli_bakiye_guncellemesi_ikincisini_reddeder()
    {
        // Kayıp güncellemenin en pahalı hâli: iki fiş aynı hesabı okur, ikincisi
        // birincinin eklediği tutarı yok sayar ve önbellek bakiye defterden sapar.
        var accountId = await SeedAccountAsync();

        await using var first = Session();
        await using var second = Session();

        var a = await first.LedgerAccounts.SingleAsync(x => x.Id == accountId);
        var b = await second.LedgerAccounts.SingleAsync(x => x.Id == accountId);

        a.ApplyEntry(1_000_00, debit: true);
        await first.SaveChangesAsync();

        b.ApplyEntry(2_000_00, debit: true);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Test]
    public async Task Reddedilen_guncelleme_bakiyeyi_bozmaz()
    {
        var accountId = await SeedAccountAsync();

        await using var first = Session();
        await using var second = Session();

        var a = await first.LedgerAccounts.SingleAsync(x => x.Id == accountId);
        var b = await second.LedgerAccounts.SingleAsync(x => x.Id == accountId);

        a.ApplyEntry(1_000_00, debit: true);
        await first.SaveChangesAsync();

        b.ApplyEntry(2_000_00, debit: true);
        try { await second.SaveChangesAsync(); } catch (DbUpdateConcurrencyException) { /* Beklenen çakışma. */ }

        await using var check = Session();
        var stored = await check.LedgerAccounts.SingleAsync(x => x.Id == accountId);

        Assert.That(stored.Balance, Is.EqualTo(1_000_00),
            "ikinci güncelleme yazılmamalı; 2.000 yazılsaydı ilk fiş kaybolurdu");
    }

    [Test]
    public async Task Yeniden_okuyup_uygulayan_islem_basarili_olur()
    {
        // Çakışma çıkmaz yol değil: kaydı tazeleyip işlemi tekrarlayan istek geçer.
        var accountId = await SeedAccountAsync();

        await using (var first = Session())
        {
            var a = await first.LedgerAccounts.SingleAsync(x => x.Id == accountId);
            a.ApplyEntry(1_000_00, debit: true);
            await first.SaveChangesAsync();
        }

        await using (var retry = Session())
        {
            var b = await retry.LedgerAccounts.SingleAsync(x => x.Id == accountId);
            b.ApplyEntry(2_000_00, debit: true);
            await retry.SaveChangesAsync();
        }

        await using var check = Session();
        Assert.That((await check.LedgerAccounts.SingleAsync(x => x.Id == accountId)).Balance,
            Is.EqualTo(3_000_00), "iki fiş de deftere girmeli");
    }

    [Test]
    public async Task Surum_her_guncellemede_artar()
    {
        var accountId = await SeedAccountAsync();

        await using var db = Session();
        var account = await db.LedgerAccounts.SingleAsync(x => x.Id == accountId);
        var initial = account.Version;

        account.ApplyEntry(500_00, debit: true);
        await db.SaveChangesAsync();

        account.ApplyEntry(500_00, debit: true);
        await db.SaveChangesAsync();

        Assert.That(account.Version, Is.EqualTo(initial + 2));
    }

    [Test]
    public async Task Degismeyen_kayitta_surum_artmaz()
    {
        // Yalnızca okunan kayıt sürüm tüketmemeli; aksi hâlde okuma bile çakışma üretirdi.
        var accountId = await SeedAccountAsync();

        await using var db = Session();
        var account = await db.LedgerAccounts.SingleAsync(x => x.Id == accountId);
        var initial = account.Version;

        await db.SaveChangesAsync();

        Assert.That(account.Version, Is.EqualTo(initial));
    }

    // ── Fatura tahsilatı ─────────────────────────────────────────────────────

    [Test]
    public async Task Esanzamanli_tahsilat_faturayi_fazla_tahsil_edemez()
    {
        // İki tahsilat aynı bakiyeyi okur: ikisi de "bakiye yeterli" der ve fatura
        // toplamının iki katı tahsil edilmiş görünür.
        var invoiceId = await SeedInvoiceAsync();
        var at = new DateTime(2026, 5, 20, 10, 0, 0, DateTimeKind.Utc);

        await using var first = Session();
        await using var second = Session();

        var a = await first.LedgerInvoices.SingleAsync(x => x.Id == invoiceId);
        var b = await second.LedgerInvoices.SingleAsync(x => x.Id == invoiceId);

        a.RecordPayment(120_000_00, at);
        await first.SaveChangesAsync();

        b.RecordPayment(120_000_00, at);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());

        await using var check = Session();
        var stored = await check.LedgerInvoices.SingleAsync(x => x.Id == invoiceId);

        Assert.That(stored.AmountPaid, Is.EqualTo(120_000_00), "fatura bir kez tahsil edilmeli");
    }

    // ── Stok ─────────────────────────────────────────────────────────────────

    [Test]
    public async Task Esanzamanli_depo_cikisi_stogu_eksiye_dusuremez()
    {
        var (_, balanceId) = await SeedStockAsync(quantity: StockValuation.ToScale(10));

        await using var first = Session();
        await using var second = Session();

        var a = await first.StockBalances.SingleAsync(x => x.Id == balanceId);
        var b = await second.StockBalances.SingleAsync(x => x.Id == balanceId);

        a.Adjust(-StockValuation.ToScale(8));
        await first.SaveChangesAsync();

        // İkinci istek hâlâ 10 görüyor ve 8 daha çıkarmak istiyor: kilit olmasa
        // depo −6'ya düşerdi.
        b.Adjust(-StockValuation.ToScale(8));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());

        await using var check = Session();
        Assert.That((await check.StockBalances.SingleAsync(x => x.Id == balanceId)).Quantity,
            Is.EqualTo(StockValuation.ToScale(2)));
    }

    [Test]
    public async Task Stok_karti_ortalama_maliyeti_korunur()
    {
        var (itemId, _) = await SeedStockAsync(quantity: StockValuation.ToScale(10));

        await using var first = Session();
        await using var second = Session();

        var a = await first.StockItems.SingleAsync(x => x.Id == itemId);
        var b = await second.StockItems.SingleAsync(x => x.Id == itemId);

        a.Apply(StockValuation.Receive(a.Position, StockValuation.ToScale(5), 200_00));
        await first.SaveChangesAsync();

        b.Apply(StockValuation.Receive(b.Position, StockValuation.ToScale(5), 400_00));

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    // ── Korunan varlıkların kapsamı ──────────────────────────────────────────

    [Test]
    public void Para_ve_stok_tutan_varliklar_kilitli()
    {
        // Yeni bir para/stok varlığı eklenirken korumanın unutulmaması için kapsam
        // burada açıkça yazılı.
        Type[] expected =
        [
            typeof(LedgerAccount), typeof(LedgerInvoice), typeof(StockItem), typeof(StockBalance),
            typeof(BankAccount), typeof(CashAdvance), typeof(PurchaseOrderLine),
            typeof(CarrierSettlement),
        ];

        Assert.That(expected.All(t => typeof(IVersioned).IsAssignableFrom(t)), Is.True);
    }

    // ── Kurulum ──────────────────────────────────────────────────────────────

    private async Task<Guid> SeedAccountAsync()
    {
        await using var db = Session();
        var account = LedgerAccount.Create(ChartOfAccounts.Bank, "Bankalar", AccountType.Asset);
        db.LedgerAccounts.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private async Task<Guid> SeedInvoiceAsync()
    {
        await using var db = Session();

        var invoice = LedgerInvoice.Create("RTA2026000000001", new DateOnly(2026, 5, 20));
        var item = LedgerInvoiceItem.Create(
            invoice.Id, "Taşıma hizmeti", 100_000_00, 1, 20m, 0, null, 1);

        invoice.Recalculate([item]);

        db.LedgerInvoices.Add(invoice);
        db.LedgerInvoiceItems.Add(item);
        await db.SaveChangesAsync();

        return invoice.Id;
    }

    private async Task<(Guid ItemId, Guid BalanceId)> SeedStockAsync(long quantity)
    {
        await using var db = Session();

        var item = StockItem.Create("FLT-001", "Yağ filtresi", StockCategory.SparePart);
        item.Apply(StockValuation.Receive(item.Position, quantity, 100_00));

        var warehouse = Warehouse.Create("MRK", "Merkez depo");
        var balance = StockBalance.Create(item.Id, warehouse.Id, quantity);

        db.StockItems.Add(item);
        db.Warehouses.Add(warehouse);
        db.StockBalances.Add(balance);
        await db.SaveChangesAsync();

        return (item.Id, balance.Id);
    }
}
