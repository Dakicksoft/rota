using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Pricing;

namespace Rota.Tests.ClientApp;

/// <summary>
/// Tarife oluşturma diyaloğunun ürettiği değerler.
///
/// <para>Diyalog lira alıp kuruş gönderiyor ve mesafe ücretini <b>kilometre</b> biriminde
/// yazıyor. Metre seçilseydi kuruş/metre tam sayıya yuvarlanır, 15,00 TRY/km sessizce
/// 20,00 TRY/km olurdu: kullanıcı girdiği fiyatı görmez, müşteriye fazla fatura edilirdi.
/// Motor "km" birimini zaten tanıdığı için kayıp vermeye gerek yok.</para>
///
/// <para>Testler diyalogdaki dönüşümün aynısını uygulayıp sonucu motora sokuyor: kullanıcı
/// ne girdiyse fatura o çıkmalı.</para>
/// </summary>
[TestFixture]
public sealed class ServiceRateCreationTests
{
    /// <summary>ServiceRateDialog.Submit ile aynı dönüşüm.</summary>
    private static ServiceRate FromDialog(string method, decimal baseLira, decimal perUnitLira)
    {
        var baseKurus = (long)Math.Round(baseLira * 100);

        var (perUnitKurus, perUnitType) = method switch
        {
            "PerMeter" => ((long?)Math.Round(perUnitLira * 100), "km"),
            "PerDrop" => ((long?)Math.Round(perUnitLira * 100), (string?)null),
            _ => (null, null),
        };

        return ServiceRate.Create(
            "Test", Enum.Parse<RateCalculationMethod>(method), baseKurus, perUnitKurus, perUnitType);
    }

    [TestCase(10.00, 20, 230_00)]
    [TestCase(15.00, 20, 330_00)]   // metre biriminde 20,00 TRY/km'ye yuvarlanırdı
    [TestCase(7.50, 40, 330_00)]
    public void Kilometre_ucreti_yuvarlanmadan_faturalaniyor(
        decimal peKm, double km, long expectedKurus)
    {
        var rate = FromDialog("PerMeter", baseLira: 30.00m, perUnitLira: peKm);

        var quote = PricingEngine.Calculate(
            rate, new QuoteInput(DistanceMeters: km * 1000, DropCount: 1));

        Assert.That(quote.Total, Is.EqualTo(expectedKurus));
    }

    [Test]
    public void Sabit_ucret_oldugu_gibi_faturalaniyor()
    {
        var rate = FromDialog("FixedRate", baseLira: 250.00m, perUnitLira: 0);

        var quote = PricingEngine.Calculate(
            rate, new QuoteInput(DistanceMeters: 99_000, DropCount: 5));

        Assert.That(quote.Total, Is.EqualTo(250_00), "sabit ücret mesafeden etkilenmemeli");
    }

    [Test]
    public void Durak_ucreti_durak_sayisiyla_carpiliyor()
    {
        var rate = FromDialog("PerDrop", baseLira: 30.00m, perUnitLira: 15.00m);

        var quote = PricingEngine.Calculate(
            rate, new QuoteInput(DistanceMeters: 10_000, DropCount: 3));

        Assert.That(quote.Total, Is.EqualTo(75_00), "30 TL taban + 3 × 15 TL");
    }

    [Test]
    public void Diyalogdaki_onizleme_faturayla_ayni()
    {
        // Diyalog "20 km'lik teslimat: 230,00 TRY" yazıyor; motor da öyle demeli.
        const decimal baseLira = 30.00m;
        const decimal perKm = 10.00m;

        var onizleme = baseLira + perKm * 20;

        var quote = PricingEngine.Calculate(
            FromDialog("PerMeter", baseLira, perKm),
            new QuoteInput(DistanceMeters: 20_000, DropCount: 1));

        Assert.That(quote.Total / 100m, Is.EqualTo(onizleme));
    }
}
