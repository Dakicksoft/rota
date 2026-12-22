using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Pricing;

namespace Rota.Tests.Pricing;

/// <summary>
/// Tarife güncelleme.
///
/// <para><b>Bulunan eksik:</b> uçlar arasında güncelleme yoktu; bir fiyatı değiştirmenin tek
/// yolu silip yeniden yaratmaktı. O da tarifeyi yeni bir kimlikle döndürüyor ve ona bağlı
/// kayıtların izini koparıyordu.</para>
///
/// <para><b>Neden sürümleme değil yerinde güncelleme:</b> <see cref="ServiceQuote"/> hesapladığı
/// tutarı kendi içinde saklıyor — "fiyatlı anlık görüntü". Verilmiş teklif, tarife sonradan
/// değişse de tutarını koruyor; geçmişi korumak için ayrı sürüm kaydı tutmaya gerek yok.
/// Aşağıdaki test bu dayanağı sabitliyor: yanlış çıkarsa sürümleme kararı yeniden
/// düşünülmeli.</para>
/// </summary>
[TestFixture]
public sealed class ServiceRateUpdateTests
{
    private static ServiceRate PerKm(long baseKurus, long perKmKurus) =>
        ServiceRate.Create("Şehir İçi", RateCalculationMethod.PerMeter,
            baseFee: baseKurus, perUnitFee: perKmKurus, perUnitType: "km");

    [Test]
    public void Verilmis_teklif_tarife_degisince_etkilenmiyor()
    {
        var rate = PerKm(30_00, 10_00);

        var quote = ServiceQuote.Create(
            PricingEngine.Calculate(rate, new QuoteInput(20_000, 1)).Total, "TRY", rate.Id);

        // Zam: km başına 10 TL → 25 TL.
        rate.Update("Şehir İçi", RateCalculationMethod.PerMeter, 30_00, 25_00, "km");

        var yeniTeklif = PricingEngine.Calculate(rate, new QuoteInput(20_000, 1)).Total;

        Assert.Multiple(() =>
        {
            Assert.That(quote.Amount, Is.EqualTo(230_00), "verilmiş teklif tutarını korumalı");
            Assert.That(yeniTeklif, Is.EqualTo(530_00), "yeni teklif zamlı fiyattan");
            Assert.That(quote.ServiceRateId, Is.EqualTo(rate.Id), "bağ kopmamalı");
        });
    }

    [Test]
    public void Guncelleme_kimligi_ve_kodu_korur()
    {
        // Silip yeniden yaratmanın kopardığı şey buydu: kimlik ve genel kod değişiyordu.
        var rate = PerKm(30_00, 10_00);
        var id = rate.Id;
        var publicId = rate.PublicId;

        rate.Update("Yeni Ad", RateCalculationMethod.FixedRate, 100_00, null, null);

        Assert.Multiple(() =>
        {
            Assert.That(rate.Id, Is.EqualTo(id));
            Assert.That(rate.PublicId, Is.EqualTo(publicId));
            Assert.That(rate.ServiceName, Is.EqualTo("Yeni Ad"));
            Assert.That(rate.RateCalculationMethod, Is.EqualTo(RateCalculationMethod.FixedRate));
        });
    }

    [Test]
    public void Yontem_degisince_yeni_yontemle_fiyatlaniyor()
    {
        var rate = PerKm(30_00, 10_00);

        rate.Update("Şehir İçi", RateCalculationMethod.FixedRate, 150_00, null, null);

        var quote = PricingEngine.Calculate(rate, new QuoteInput(50_000, 1));

        Assert.That(quote.Total, Is.EqualTo(150_00), "sabit ücret mesafeden etkilenmemeli");
    }

    [Test]
    public void Bos_ad_reddediliyor()
    {
        var rate = PerKm(30_00, 10_00);

        Assert.Throws<ArgumentException>(() =>
            rate.Update("  ", RateCalculationMethod.FixedRate, 100_00, null, null));
    }

    [Test]
    public void Birim_verilmezse_kilometreye_dusuluyor()
    {
        // Motorun UnitFactor'ü de bilinmeyen birimde km'ye düşüyor; ikisi aynı olmalı.
        var rate = PerKm(30_00, 10_00);

        rate.Update("Şehir İçi", RateCalculationMethod.PerMeter, 30_00, 10_00, null);

        Assert.That(rate.PerUnitType, Is.EqualTo("km"));
        Assert.That(PricingEngine.Calculate(rate, new QuoteInput(20_000, 1)).Total,
            Is.EqualTo(230_00));
    }
}
