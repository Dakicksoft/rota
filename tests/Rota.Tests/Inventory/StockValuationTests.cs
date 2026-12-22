using Rota.Domain.Inventory;

namespace Rota.Tests.Inventory;

/// <summary>
/// Ağırlıklı ortalama maliyet. En sık yapılan hata çıkışta ortalamayı yeniden
/// hesaplamaktır: çıkış birim maliyeti değiştirmez, yalnızca miktarı ve toplam değeri
/// orantılı azaltır.
/// </summary>
[TestFixture]
public sealed class StockValuationTests
{
    private static long Qty(decimal quantity) => StockValuation.ToScale(quantity);

    [Test]
    public void Ilk_giris_birim_maliyeti_belirler()
    {
        var effect = StockValuation.Receive(StockPosition.Empty, Qty(10), 100_00);

        Assert.Multiple(() =>
        {
            Assert.That(effect.After.Quantity, Is.EqualTo(Qty(10)));
            Assert.That(effect.After.TotalValue, Is.EqualTo(1_000_00));
            Assert.That(effect.After.UnitCost, Is.EqualTo(100_00));
        });
    }

    [Test]
    public void Farkli_fiyattan_giris_ortalamayi_kaydirir()
    {
        // 10 adet × 100 TL, sonra 10 adet × 200 TL → ortalama 150 TL.
        var first = StockValuation.Receive(StockPosition.Empty, Qty(10), 100_00);
        var second = StockValuation.Receive(first.After, Qty(10), 200_00);

        Assert.Multiple(() =>
        {
            Assert.That(second.After.Quantity, Is.EqualTo(Qty(20)));
            Assert.That(second.After.UnitCost, Is.EqualTo(150_00));
        });
    }

    [Test]
    public void Cikis_birim_maliyeti_degistirmez()
    {
        var stock = StockValuation.Receive(
            StockValuation.Receive(StockPosition.Empty, Qty(10), 100_00).After,
            Qty(10), 200_00).After;

        var issue = StockValuation.Issue(stock, Qty(5));

        Assert.Multiple(() =>
        {
            Assert.That(issue.After.UnitCost, Is.EqualTo(150_00), "ortalama sabit kalmalı");
            Assert.That(issue.CostOfIssue, Is.EqualTo(750_00), "5 × 150");
            Assert.That(issue.After.Quantity, Is.EqualTo(Qty(15)));
        });
    }

    [Test]
    public void Stogun_tamami_cikinca_deger_sifirlanir()
    {
        // Oransal hesap kuruş artığı bırakabilir; stok sıfırken değer de sıfır olmalı.
        var stock = StockValuation.Receive(StockPosition.Empty, Qty(3), 333_33).After;
        var issue = StockValuation.Issue(stock, Qty(3));

        Assert.Multiple(() =>
        {
            Assert.That(issue.After.Quantity, Is.Zero);
            Assert.That(issue.After.TotalValue, Is.Zero);
            Assert.That(issue.After.UnitCost, Is.Zero);
        });
    }

    [Test]
    public void Kismi_cikislarin_toplami_giris_degerine_esittir()
    {
        var stock = StockValuation.Receive(StockPosition.Empty, Qty(3), 333_33).After;

        var first = StockValuation.Issue(stock, Qty(1));
        var second = StockValuation.Issue(first.After, Qty(1));
        var third = StockValuation.Issue(second.After, Qty(1));

        var total = first.CostOfIssue + second.CostOfIssue + third.CostOfIssue;

        Assert.That(total, Is.EqualTo(stock.TotalValue), "kuruş kaybı olmamalı");
    }

    [Test]
    public void Stoktan_fazla_cikis_reddedilir()
    {
        var stock = StockValuation.Receive(StockPosition.Empty, Qty(5), 100_00).After;

        Assert.Throws<InvalidOperationException>(() => StockValuation.Issue(stock, Qty(6)));
    }

    [Test]
    public void Kesirli_miktar_binde_olcegiyle_tutulur()
    {
        // 1,5 kg × 200 TL = 300 TL.
        var effect = StockValuation.Receive(StockPosition.Empty, Qty(1.5m), 200_00);

        Assert.Multiple(() =>
        {
            Assert.That(effect.After.Quantity, Is.EqualTo(1_500));
            Assert.That(effect.After.TotalValue, Is.EqualTo(300_00));
            Assert.That(StockValuation.Format(1_500), Is.EqualTo("1,5")
                .Or.EqualTo("1.5"));
        });
    }

    [Test]
    public void Bos_stoga_giris_yapilabilir_cikis_yapilamaz()
    {
        Assert.Throws<InvalidOperationException>(() =>
            StockValuation.Issue(StockPosition.Empty, Qty(1)));
    }

    [Test]
    public void Sifir_ve_eksi_miktar_reddedilir()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                StockValuation.Receive(StockPosition.Empty, 0, 100_00));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                StockValuation.Receive(StockPosition.Empty, -1, 100_00));
        });
    }

    // ── Sayım ───────────────────────────────────────────────────────────────────

    [Test]
    public void Sayim_fazlasi_mevcut_ortalamayla_deger_alir()
    {
        var stock = StockValuation.Receive(StockPosition.Empty, Qty(10), 150_00).After;
        var effect = StockValuation.Count(stock, Qty(12));

        Assert.Multiple(() =>
        {
            Assert.That(effect.QuantityChange, Is.EqualTo(Qty(2)));
            Assert.That(effect.After.UnitCost, Is.EqualTo(150_00), "ortalama değişmemeli");
            Assert.That(effect.After.TotalValue, Is.EqualTo(1_800_00));
        });
    }

    [Test]
    public void Sayim_eksigi_fire_olarak_duser()
    {
        var stock = StockValuation.Receive(StockPosition.Empty, Qty(10), 150_00).After;
        var effect = StockValuation.Count(stock, Qty(8));

        Assert.Multiple(() =>
        {
            Assert.That(effect.QuantityChange, Is.EqualTo(-Qty(2)));
            Assert.That(effect.CostOfIssue, Is.EqualTo(300_00));
        });
    }

    [Test]
    public void Sayim_tutuyorsa_hareket_dogmaz()
    {
        var stock = StockValuation.Receive(StockPosition.Empty, Qty(10), 150_00).After;
        var effect = StockValuation.Count(stock, Qty(10));

        Assert.Multiple(() =>
        {
            Assert.That(effect.QuantityChange, Is.Zero);
            Assert.That(effect.ValueChange, Is.Zero);
        });
    }

    [Test]
    public void Hareket_yonu_dogru_siniflanir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(StockValuation.IsInbound(StockMovementType.Purchase), Is.True);
            Assert.That(StockValuation.IsInbound(StockMovementType.TransferIn), Is.True);
            Assert.That(StockValuation.IsInbound(StockMovementType.Issue), Is.False);
            Assert.That(StockValuation.IsInbound(StockMovementType.CountShortage), Is.False);
        });
    }
}
