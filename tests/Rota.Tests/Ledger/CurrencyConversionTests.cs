using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Çevrim ve kur farkının yönü. Yön yanlışsa kambiyo zararı kâr olarak yazılır ve
/// beyanname yanlış çıkar; bu yüzden dört hâlin de ayrı testi var.
/// </summary>
[TestFixture]
public sealed class CurrencyConversionTests
{
    [Test]
    public void Doviz_tutari_yerel_paraya_cevrilir()
    {
        // 1.000,00 USD × 34,1234 = 34.123,40 TL
        Assert.That(CurrencyConversion.ToBase(100_000, 34.1234m), Is.EqualTo(3_412_340));
    }

    [Test]
    public void Yuvarlama_yarim_kurusu_yukari_atar()
    {
        // 1,00 USD × 34,125 = 34,125 TL → 3.413 kuruş (bankacılık yuvarlaması değil)
        Assert.That(CurrencyConversion.ToBase(100, 34.125m), Is.EqualTo(3_413));
    }

    [Test]
    public void Geri_cevrim_tutari_dovize_dondurur()
    {
        Assert.That(CurrencyConversion.FromBase(3_412_340, 34.1234m), Is.EqualTo(100_000));
    }

    [Test]
    public void Sifir_veya_eksi_kur_reddedilir()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CurrencyConversion.ToBase(100, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CurrencyConversion.ToBase(100, -1m));
    }

    [Test]
    public void Alacakta_kur_yukselirse_kambiyo_kari()
    {
        var difference = CurrencyConversion.Compute(100_000, 34m, 35m, ExposureKind.Receivable);

        Assert.Multiple(() =>
        {
            Assert.That(difference.IsGain, Is.True);
            Assert.That(difference.AmountBase, Is.EqualTo(100_000));
            Assert.That(difference.Accounts.Debit, Is.EqualTo(ChartOfAccounts.AccountsReceivable));
            Assert.That(difference.Accounts.Credit, Is.EqualTo(ChartOfAccounts.ForeignExchangeGains));
        });
    }

    [Test]
    public void Alacakta_kur_duserse_kambiyo_zarari()
    {
        var difference = CurrencyConversion.Compute(100_000, 35m, 34m, ExposureKind.Receivable);

        Assert.Multiple(() =>
        {
            Assert.That(difference.IsGain, Is.False);
            Assert.That(difference.AmountBase, Is.EqualTo(100_000), "tutar daima pozitif");
            Assert.That(difference.Accounts.Debit, Is.EqualTo(ChartOfAccounts.ForeignExchangeLosses));
            Assert.That(difference.Accounts.Credit, Is.EqualTo(ChartOfAccounts.AccountsReceivable));
        });
    }

    [Test]
    public void Borcta_kur_yukselirse_kambiyo_zarari()
    {
        // Borçta yön terstir: kur yükselince ödeyeceğimiz TL artar.
        var difference = CurrencyConversion.Compute(100_000, 34m, 35m, ExposureKind.Payable);

        Assert.Multiple(() =>
        {
            Assert.That(difference.IsGain, Is.False);
            Assert.That(difference.Accounts.Debit, Is.EqualTo(ChartOfAccounts.ForeignExchangeLosses));
            Assert.That(difference.Accounts.Credit, Is.EqualTo(ChartOfAccounts.AccountsPayable));
        });
    }

    [Test]
    public void Borcta_kur_duserse_kambiyo_kari()
    {
        var difference = CurrencyConversion.Compute(100_000, 35m, 34m, ExposureKind.Payable);

        Assert.Multiple(() =>
        {
            Assert.That(difference.IsGain, Is.True);
            Assert.That(difference.Accounts.Debit, Is.EqualTo(ChartOfAccounts.AccountsPayable));
            Assert.That(difference.Accounts.Credit, Is.EqualTo(ChartOfAccounts.ForeignExchangeGains));
        });
    }

    [Test]
    public void Kur_degismediyse_fark_sifirdir()
    {
        var difference = CurrencyConversion.Compute(100_000, 34.1234m, 34.1234m, ExposureKind.Receivable);

        Assert.That(difference.IsZero, Is.True);
    }

    [Test]
    public void Fark_iki_cevrimin_farkidir_kurun_cevrimi_degil()
    {
        // Kur farkını tek başına çevirmek yuvarlamada bir kuruş sapabilir; deftere yazılan
        // iki tutarın farkı ne ise fark odur.
        const long amount = 33_333;
        const decimal booked = 34.1111m;
        const decimal current = 34.2222m;

        var expected = CurrencyConversion.ToBase(amount, current) - CurrencyConversion.ToBase(amount, booked);
        var difference = CurrencyConversion.Compute(amount, booked, current, ExposureKind.Receivable);

        Assert.That(difference.AmountBase, Is.EqualTo(expected));
    }

    [Test]
    public void Yerel_para_icin_kur_aranmaz()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CurrencyConversion.ResolveRate("TRY", null), Is.EqualTo(1m));
            Assert.That(CurrencyConversion.ResolveRate(null, null), Is.EqualTo(1m));
            Assert.That(CurrencyConversion.ResolveRate("USD", null), Is.Null);
            Assert.That(CurrencyConversion.ResolveRate("USD", 34m), Is.EqualTo(34m));
        });
    }

    // ── Kur kaydı ───────────────────────────────────────────────────────────────

    [Test]
    public void Yuz_birimlik_kur_tek_birime_bolunur()
    {
        // TCMB japon yenini 100 birim üzerinden yayımlar.
        var rate = ExchangeRate.Create("JPY", new DateOnly(2026, 5, 20), 22.5m, unit: 100);

        Assert.That(rate.PerUnit(), Is.EqualTo(0.225m));
    }

    [Test]
    public void Efektif_kur_yoksa_doviz_kuruna_dusulur()
    {
        // TCMB kimi para birimi için efektif kur yayımlamaz; işlem durmamalı.
        var rate = ExchangeRate.Create("XDR", new DateOnly(2026, 5, 20), 45m, 45.5m);

        Assert.That(rate.PerUnit(RateKind.BanknoteBuying), Is.EqualTo(45m));
    }

    [Test]
    public void Yerel_paranin_kuru_tutulmaz()
    {
        Assert.Throws<ArgumentException>(() =>
            ExchangeRate.Create("TRY", new DateOnly(2026, 5, 20), 1m));
    }

    [Test]
    public void Hicbir_kuru_olmayan_kayit_reddedilir()
    {
        Assert.Throws<ArgumentException>(() =>
            ExchangeRate.Create("USD", new DateOnly(2026, 5, 20), null));
    }

    [Test]
    public void Para_birimi_buyuk_harfe_cevrilir()
    {
        Assert.That(ExchangeRate.Create("usd", new DateOnly(2026, 5, 20), 34m).Currency, Is.EqualTo("USD"));
    }
}
