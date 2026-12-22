using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Amortisman tablosu. Amortisman "maliyet bölü ömür" değildir: azalan bakiyelerde oran
/// tavanı, binek otoda kıst kuralı ve son yıl kapanışı ayrı ayrı doğrulanır.
/// </summary>
[TestFixture]
public sealed class DepreciationScheduleTests
{
    private static readonly DateOnly January = new(2026, 1, 15);
    private static readonly DateOnly October = new(2026, 10, 5);

    [Test]
    public void Normal_yontemde_her_yil_esit_tutar_ayrilir()
    {
        var rows = DepreciationSchedule.Build(
            100_000_00, 0, 5, DepreciationMethod.StraightLine, January);

        Assert.That(rows, Has.Count.EqualTo(5));
        Assert.Multiple(() =>
        {
            Assert.That(rows.All(r => r.Amount == 20_000_00), Is.True);
            Assert.That(rows[^1].Accumulated, Is.EqualTo(100_000_00));
            Assert.That(rows[^1].BookValue, Is.Zero);
        });
    }

    [Test]
    public void Kalinti_deger_amortismana_tabi_tutari_dusurur()
    {
        var rows = DepreciationSchedule.Build(
            100_000_00, 20_000_00, 4, DepreciationMethod.StraightLine, January);

        Assert.Multiple(() =>
        {
            Assert.That(rows[0].Amount, Is.EqualTo(20_000_00));
            Assert.That(rows[^1].BookValue, Is.EqualTo(20_000_00), "hurda değer defterde kalır");
        });
    }

    [Test]
    public void Ticari_taşitta_ekim_alimi_da_tam_yil_amortisman_alir()
    {
        // Kıst yalnızca binek otoya özgüdür; kamyonda iktisap ayı tam yılı değiştirmez.
        var rows = DepreciationSchedule.Build(
            100_000_00, 0, 5, DepreciationMethod.StraightLine, October);

        Assert.That(rows[0].Amount, Is.EqualTo(20_000_00));
        Assert.That(rows[0].Months, Is.EqualTo(12));
    }

    [Test]
    public void Binek_otoda_ilk_yil_kist_uygulanir()
    {
        // Ekimde alınan binek oto ilk yıl 3/12 amortisman ayırır.
        var rows = DepreciationSchedule.Build(
            120_000_00, 0, 5, DepreciationMethod.StraightLine, October, proRataFirstYear: true);

        Assert.Multiple(() =>
        {
            Assert.That(rows[0].Months, Is.EqualTo(3));
            Assert.That(rows[0].Amount, Is.EqualTo(6_000_00), "24.000 × 3/12");
        });
    }

    [Test]
    public void Kist_nedeniyle_ayrilamayan_kisim_son_yila_eklenir()
    {
        // Toplam yine maliyete eşit olmalı; eksik kalan 9 ay altıncı yılda kapanır.
        var rows = DepreciationSchedule.Build(
            120_000_00, 0, 5, DepreciationMethod.StraightLine, October, proRataFirstYear: true);

        Assert.That(rows, Has.Count.EqualTo(6), "kıst bir yıl daha uzatır");
        Assert.Multiple(() =>
        {
            Assert.That(rows.Sum(r => r.Amount), Is.EqualTo(120_000_00));
            Assert.That(rows[^1].Amount, Is.EqualTo(18_000_00), "24.000 × 9/12");
            Assert.That(rows[^1].BookValue, Is.Zero);
        });
    }

    [Test]
    public void Azalan_bakiyelerde_oran_normalin_iki_katidir()
    {
        // 5 yıl → normal %20, azalan %40.
        var rows = DepreciationSchedule.Build(
            100_000_00, 0, 5, DepreciationMethod.DecliningBalance, January);

        Assert.Multiple(() =>
        {
            Assert.That(rows[0].Amount, Is.EqualTo(40_000_00));
            Assert.That(rows[1].Amount, Is.EqualTo(24_000_00), "kalan 60.000'in %40'ı");
        });
    }

    [Test]
    public void Azalan_bakiyeler_orani_yuzde_elliyi_asamaz()
    {
        // 3 yıl → 2/3 = %66,7 ama tavan %50.
        var rows = DepreciationSchedule.Build(
            100_000_00, 0, 3, DepreciationMethod.DecliningBalance, January);

        Assert.That(rows[0].Amount, Is.EqualTo(50_000_00));
    }

    [Test]
    public void Azalan_bakiyelerde_son_yil_kalanin_tamamini_yazar()
    {
        var rows = DepreciationSchedule.Build(
            100_000_00, 0, 5, DepreciationMethod.DecliningBalance, January);

        Assert.Multiple(() =>
        {
            Assert.That(rows.Sum(r => r.Amount), Is.EqualTo(100_000_00));
            Assert.That(rows[^1].BookValue, Is.Zero);
        });
    }

    [Test]
    public void Azalan_bakiyelerde_kalinti_degerin_altina_inilmez()
    {
        var rows = DepreciationSchedule.Build(
            100_000_00, 10_000_00, 5, DepreciationMethod.DecliningBalance, January);

        Assert.That(rows.All(r => r.BookValue >= 10_000_00), Is.True);
        Assert.That(rows[^1].BookValue, Is.EqualTo(10_000_00));
    }

    [Test]
    public void Kalinti_deger_maliyete_esitse_amortisman_dogmaz()
    {
        var rows = DepreciationSchedule.Build(
            100_000_00, 100_000_00, 5, DepreciationMethod.StraightLine, January);

        Assert.That(rows, Is.Empty);
    }

    // ── Aylık dağıtım ───────────────────────────────────────────────────────────

    [Test]
    public void Yillik_tutar_on_ikiye_bolunur()
    {
        var year = new DepreciationYear(2026, 12_000_00, 12_000_00, 0, 12);

        Assert.That(DepreciationSchedule.MonthlyAmount(year, 3), Is.EqualTo(1_000_00));
    }

    [Test]
    public void Kusurat_son_ayda_kapanir()
    {
        // 100,03 TL / 12 tam bölünmez; toplam yine yıllık tutarı vermeli.
        var year = new DepreciationYear(2026, 100_03, 100_03, 0, 12);

        var total = Enumerable.Range(1, 12).Sum(m => DepreciationSchedule.MonthlyAmount(year, m));

        Assert.That(total, Is.EqualTo(100_03));
    }

    [Test]
    public void Kist_yilinda_amortisman_iktisap_ayinda_baslar()
    {
        // 3 aylık kıst yılı: ekim, kasım, aralık.
        var year = new DepreciationYear(2026, 3_000_00, 3_000_00, 0, 3);

        Assert.Multiple(() =>
        {
            Assert.That(DepreciationSchedule.MonthlyAmount(year, 9), Is.Zero);
            Assert.That(DepreciationSchedule.MonthlyAmount(year, 10), Is.EqualTo(1_000_00));
            Assert.That(DepreciationSchedule.MonthlyAmount(year, 12), Is.EqualTo(1_000_00));
        });
    }
}

/// <summary>Sabit kıymet kartının hesap eşlemesi ve durum kuralları.</summary>
[TestFixture]
public sealed class FixedAssetTests
{
    private static readonly DateOnly Acquired = new(2026, 1, 15);

    private static FixedAsset Asset(AssetClass assetClass = AssetClass.Vehicle, long cost = 100_000_00) =>
        FixedAsset.Create("SK-2026-0001", "Kamyon", assetClass, Acquired, cost, 5);

    [Test]
    public void Kiymet_sinifi_tekduzen_hesabini_belirler()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Asset(AssetClass.Vehicle).AssetAccountCode, Is.EqualTo(ChartOfAccounts.Vehicles));
            Assert.That(Asset(AssetClass.PassengerCar).AssetAccountCode, Is.EqualTo(ChartOfAccounts.Vehicles));
            Assert.That(Asset(AssetClass.Building).AssetAccountCode, Is.EqualTo(ChartOfAccounts.Buildings));
            Assert.That(Asset(AssetClass.Fixture).AssetAccountCode, Is.EqualTo(ChartOfAccounts.Fixtures));
            Assert.That(Asset(AssetClass.Rights).AssetAccountCode, Is.EqualTo(ChartOfAccounts.IntangibleRights));
        });
    }

    [Test]
    public void Maddi_olmayan_kiymet_ayri_birikmis_hesap_kullanir()
    {
        // 257 ile 268 karışırsa bilançoda maddi olmayan duran varlıklar yanlış çıkar.
        Assert.Multiple(() =>
        {
            Assert.That(Asset(AssetClass.Vehicle).AccumulatedAccountCode,
                Is.EqualTo(ChartOfAccounts.AccumulatedDepreciation));
            Assert.That(Asset(AssetClass.Rights).AccumulatedAccountCode,
                Is.EqualTo(ChartOfAccounts.AccumulatedAmortisation));
        });
    }

    [Test]
    public void Tasit_amortismani_hizmet_maliyetine_demirbas_genel_yonetime_yazilir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Asset(AssetClass.Vehicle).ExpenseAccountCode, Is.EqualTo(ChartOfAccounts.ServiceCost));
            Assert.That(Asset(AssetClass.Fixture).ExpenseAccountCode, Is.EqualTo(ChartOfAccounts.AdminExpenses));
        });
    }

    [Test]
    public void Yalnizca_binek_oto_kist_kullanir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Asset(AssetClass.PassengerCar).UsesProRataFirstYear, Is.True);
            Assert.That(Asset(AssetClass.Vehicle).UsesProRataFirstYear, Is.False);
        });
    }

    [Test]
    public void Iktisaptan_onceki_donem_amortisman_almaz()
    {
        var asset = Asset();

        Assert.Multiple(() =>
        {
            Assert.That(asset.CanDepreciate(2025, 12), Is.False);
            Assert.That(asset.CanDepreciate(2026, 1), Is.True);
        });
    }

    [Test]
    public void Ayni_donem_iki_kez_tahakkuk_etmez()
    {
        var asset = Asset();
        asset.ApplyDepreciation(1_000_00, 2026, 3);

        Assert.Multiple(() =>
        {
            Assert.That(asset.CanDepreciate(2026, 3), Is.False);
            Assert.That(asset.CanDepreciate(2026, 2), Is.False, "geriye dönük tahakkuk yok");
            Assert.That(asset.CanDepreciate(2026, 4), Is.True);
        });
    }

    [Test]
    public void Amortisman_bitince_kiymet_kapanir()
    {
        var asset = Asset(cost: 1_000_00);
        asset.ApplyDepreciation(1_000_00, 2026, 1);

        Assert.Multiple(() =>
        {
            Assert.That(asset.Status, Is.EqualTo(FixedAssetStatus.FullyDepreciated));
            Assert.That(asset.BookValue, Is.Zero);
            Assert.That(asset.CanDepreciate(2026, 2), Is.False);
        });
    }

    [Test]
    public void Satis_kari_net_defter_degeriyle_olculur()
    {
        var asset = Asset(cost: 100_000_00);
        asset.ApplyDepreciation(60_000_00, 2026, 12);
        asset.Dispose(new DateOnly(2027, 1, 10), 50_000_00);

        Assert.That(asset.DisposalGain, Is.EqualTo(10_000_00), "50.000 bedel − 40.000 defter değeri");
    }

    [Test]
    public void Elden_cikarilan_kiymet_ikinci_kez_cikarilamaz()
    {
        var asset = Asset();
        asset.Dispose(new DateOnly(2027, 1, 10), 0);

        Assert.That(asset.Dispose(new DateOnly(2027, 2, 10), 0), Is.False);
    }

    [Test]
    public void Kalinti_deger_maliyetten_buyuk_olamaz()
    {
        Assert.Throws<ArgumentException>(() =>
            FixedAsset.Create("SK-1", "Kamyon", AssetClass.Vehicle, Acquired, 100_00, 5,
                salvageValue: 200_00));
    }

    [Test]
    public void Duran_varlik_hesaplari_planda_tanimli()
    {
        var codes = ChartOfAccounts.Defaults.Select(d => d.Code).ToList();

        Assert.That(codes, Does.Contain(ChartOfAccounts.Vehicles)
            .And.Contains(ChartOfAccounts.AccumulatedDepreciation)
            .And.Contains(ChartOfAccounts.ExtraordinaryIncome)
            .And.Contains(ChartOfAccounts.ExtraordinaryExpense));
    }
}
