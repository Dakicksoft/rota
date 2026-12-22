using Rota.Domain.People;

namespace Rota.Tests.People;

/// <summary>
/// Bordro hesabı. Can alıcı nokta kümülatif matrah: gelir vergisi aylık kazanca değil,
/// yıl başından beri biriken matraha uygulanır. Testlerdeki oranlar gerçek bir yıla ait
/// değil, hesabın davranışını sabitlemek için seçilmiş yuvarlak değerlerdir.
/// </summary>
[TestFixture]
public sealed class PayrollCalculatorTests
{
    /// <summary>Sınanabilir olsun diye sadeleştirilmiş parametre seti.</summary>
    private static PayrollParameters Parameters(
        bool exemption = false, decimal stampDuty = 0.00759m) =>
        new(2026,
            MinimumWageGross: 20_000_00,
            SgkEmployeeRate: 0.14m,
            UnemploymentEmployeeRate: 0.01m,
            SgkEmployerRate: 0.205m,
            UnemploymentEmployerRate: 0.02m,
            StampDutyRate: stampDuty,
            SgkCeilingMultiplier: 7.5m,
            ApplyMinimumWageExemption: exemption,
            TaxBrackets:
            [
                new TaxBracket(100_000_00, 0.15m),
                new TaxBracket(200_000_00, 0.20m),
                new TaxBracket(null, 0.27m),
            ]);

    [Test]
    public void Sgk_kesintileri_brutten_hesaplanir()
    {
        var result = PayrollCalculator.Calculate(50_000_00, 0, Parameters());

        Assert.Multiple(() =>
        {
            Assert.That(result.SgkEmployee, Is.EqualTo(7_000_00), "%14");
            Assert.That(result.UnemploymentEmployee, Is.EqualTo(500_00), "%1");
            Assert.That(result.IncomeTaxBase, Is.EqualTo(42_500_00), "brüt − kesintiler");
        });
    }

    [Test]
    public void Isveren_paylari_ayri_hesaplanir()
    {
        var result = PayrollCalculator.Calculate(50_000_00, 0, Parameters());

        Assert.Multiple(() =>
        {
            Assert.That(result.SgkEmployer, Is.EqualTo(10_250_00), "%20,5");
            Assert.That(result.UnemploymentEmployer, Is.EqualTo(1_000_00), "%2");
            Assert.That(result.EmployerCost, Is.EqualTo(61_250_00));
        });
    }

    [Test]
    public void Sgk_matrahi_tavanla_sinirlidir()
    {
        // Tavan 7,5 × 20.000 = 150.000. 200.000 brütte prim yine tavandan kesilir.
        var result = PayrollCalculator.Calculate(200_000_00, 0, Parameters());

        Assert.Multiple(() =>
        {
            Assert.That(result.SgkEmployee, Is.EqualTo(21_000_00), "150.000'in %14'ü");
            Assert.That(result.SgkEmployer, Is.EqualTo(30_750_00));
        });
    }

    [Test]
    public void Ilk_dilimde_vergi_yuzde_on_bestir()
    {
        var result = PayrollCalculator.Calculate(50_000_00, 0, Parameters(stampDuty: 0m));

        // Matrah 42.500 → tamamı ilk dilimde.
        Assert.That(result.IncomeTax, Is.EqualTo(6_375_00));
    }

    [Test]
    public void Dilim_atlandiginda_yalnizca_asan_kisim_ust_orandan_vergilenir()
    {
        // Kümülatif 90.000 iken 20.000 matrah eklenirse: 10.000 × %15 + 10.000 × %20.
        var parameters = Parameters(stampDuty: 0m);
        var gross = 20_000_00 + Sgk(20_000_00, parameters);

        var result = PayrollCalculator.Calculate(gross, 90_000_00, parameters);

        Assert.That(result.IncomeTaxBase, Is.EqualTo(20_000_00));
        Assert.That(result.IncomeTax, Is.EqualTo(1_500_00 + 2_000_00));
    }

    [Test]
    public void Ayni_maas_yil_icinde_daha_cok_vergilenir()
    {
        // Aynı brüt, ocakta ve kasımda: dilim atlandığı için net düşer.
        var parameters = Parameters();
        var months = Enumerable.Repeat(50_000_00L, 12).ToList();

        var year = PayrollCalculator.CalculateYear(months, parameters);

        Assert.Multiple(() =>
        {
            Assert.That(year[0].NetPay, Is.GreaterThan(year[11].NetPay));
            Assert.That(year[0].IncomeTax, Is.LessThan(year[11].IncomeTax));
        });
    }

    [Test]
    public void Kumulatif_matrah_aylar_arasinda_tasinir()
    {
        var parameters = Parameters();
        var year = PayrollCalculator.CalculateYear([50_000_00, 50_000_00], parameters);

        Assert.Multiple(() =>
        {
            Assert.That(year[0].TaxBaseBefore, Is.Zero);
            Assert.That(year[1].TaxBaseBefore, Is.EqualTo(year[0].TaxBaseAfter));
            Assert.That(year[1].TaxBaseAfter, Is.EqualTo(85_000_00));
        });
    }

    [Test]
    public void Yilin_toplam_vergisi_kumulatif_matrahin_vergisine_esittir()
    {
        // Ay ay hesaplanan verginin toplamı, yıl sonu matrahının vergisiyle aynı olmalı;
        // aksi hâlde bir yerde dilim iki kez ya da hiç uygulanmamış demektir.
        var parameters = Parameters(stampDuty: 0m);
        var year = PayrollCalculator.CalculateYear(
            Enumerable.Repeat(45_000_00L, 12).ToList(), parameters);

        var summed = year.Sum(r => r.IncomeTax);
        var direct = PayrollCalculator.TaxOn(year[^1].TaxBaseAfter, parameters.TaxBrackets);

        Assert.That(summed, Is.EqualTo(direct));
    }

    [Test]
    public void Damga_vergisi_brutten_alinir()
    {
        var result = PayrollCalculator.Calculate(50_000_00, 0, Parameters());

        Assert.That(result.StampDuty, Is.EqualTo(379_50), "50.000 × binde 7,59");
    }

    [Test]
    public void Net_ucret_brutten_tum_kesintiler_dusulerek_bulunur()
    {
        var result = PayrollCalculator.Calculate(50_000_00, 0, Parameters());

        Assert.That(result.NetPay, Is.EqualTo(result.Gross - result.TotalDeductions));
    }

    // ── Asgari ücret istisnası ──────────────────────────────────────────────────

    [Test]
    public void Istisna_kapaliyken_asgari_ucretli_de_vergi_oder()
    {
        var result = PayrollCalculator.Calculate(20_000_00, 0, Parameters(exemption: false));

        Assert.That(result.IncomeTax, Is.GreaterThan(0));
        Assert.That(result.IncomeTaxExemption, Is.Zero);
    }

    [Test]
    public void Asgari_ucretlide_istisna_vergiyi_sifirlar()
    {
        var result = PayrollCalculator.Calculate(20_000_00, 0, Parameters(exemption: true));

        Assert.Multiple(() =>
        {
            Assert.That(result.IncomeTax, Is.Zero);
            Assert.That(result.StampDuty, Is.Zero);
            Assert.That(result.NetPay,
                Is.EqualTo(20_000_00 - result.SgkEmployee - result.UnemploymentEmployee));
        });
    }

    [Test]
    public void Yuksek_ucrette_istisna_yalnizca_asgari_ucret_kadardir()
    {
        var withExemption = PayrollCalculator.Calculate(50_000_00, 0, Parameters(exemption: true));
        var without = PayrollCalculator.Calculate(50_000_00, 0, Parameters(exemption: false));

        Assert.Multiple(() =>
        {
            Assert.That(withExemption.IncomeTaxExemption, Is.GreaterThan(0));
            Assert.That(withExemption.IncomeTax, Is.LessThan(without.IncomeTax));
            Assert.That(withExemption.NetPay, Is.GreaterThan(without.NetPay));
        });
    }

    [Test]
    public void Istisna_odenen_vergiden_fazla_olamaz()
    {
        // Asgari ücretin altındaki kazançta istisna da küçülür; net eksiye düşmemeli.
        var result = PayrollCalculator.Calculate(8_000_00, 0, Parameters(exemption: true));

        Assert.Multiple(() =>
        {
            Assert.That(result.IncomeTax, Is.Zero);
            Assert.That(result.NetPay, Is.GreaterThan(0));
        });
    }

    // ── Sınır durumlar ──────────────────────────────────────────────────────────

    [Test]
    public void Sifir_brutte_kesinti_dogmaz()
    {
        var result = PayrollCalculator.Calculate(0, 0, Parameters());

        Assert.Multiple(() =>
        {
            Assert.That(result.NetPay, Is.Zero);
            Assert.That(result.TotalDeductions, Is.Zero);
            Assert.That(result.EmployerCost, Is.Zero);
        });
    }

    [Test]
    public void Eksi_brut_reddedilir()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PayrollCalculator.Calculate(-1, 0, Parameters()));
    }

    [Test]
    public void Dilimsiz_parametrede_vergi_hesaplanmaz()
    {
        var parameters = Parameters() with { TaxBrackets = [] };
        var result = PayrollCalculator.Calculate(50_000_00, 0, parameters);

        Assert.That(result.IncomeTax, Is.Zero);
    }

    [Test]
    public void Dilim_tablosu_dogrudan_sorgulanabilir()
    {
        var brackets = Parameters().TaxBrackets;

        Assert.Multiple(() =>
        {
            Assert.That(PayrollCalculator.TaxOn(0, brackets), Is.Zero);
            Assert.That(PayrollCalculator.TaxOn(100_000_00, brackets), Is.EqualTo(15_000_00));
            Assert.That(PayrollCalculator.TaxOn(200_000_00, brackets),
                Is.EqualTo(15_000_00 + 20_000_00));
            Assert.That(PayrollCalculator.TaxOn(300_000_00, brackets),
                Is.EqualTo(15_000_00 + 20_000_00 + 27_000_00));
        });
    }

    /// <summary>Verilen matraha karşılık gelen SGK kesintisi — test kurulumu için.</summary>
    private static long Sgk(long taxBase, PayrollParameters parameters)
    {
        var rate = parameters.SgkEmployeeRate + parameters.UnemploymentEmployeeRate;
        return (long)Math.Round(taxBase / (1 - rate) * rate, MidpointRounding.AwayFromZero);
    }
}
