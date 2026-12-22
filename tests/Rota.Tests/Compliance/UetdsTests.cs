using Rota.Domain.Common;
using Rota.Domain.Compliance;
using Rota.Domain.Entities;

namespace Rota.Tests.Compliance;

/// <summary>
/// U-ETDS bildirim kuralları. Bildirimin reddi çoğunlukla eksik veriden doğar ve reddi
/// servis çağrısından sonra öğrenmek geçtir — araç çoktan yola çıkmıştır. Bu yüzden
/// doğrulama gönderimden bağımsız çalışır ve testin ağırlığı buradadır.
/// </summary>
[TestFixture]
public sealed class UetdsKurallariTests
{
    private static readonly DateOnly Tarih = new(2026, 5, 20);
    private static readonly TimeOnly Saat = new(8, 30);

    /// <summary>Algoritmik olarak geçerli test TCKN'si — gerçek bir kimliğe ait değil.</summary>
    private const string GecerliTckn = "10000000146";

    private const string GecerliVkn = "1234567808";

    private static UetdsPersonel Sofor(string tckn = GecerliTckn) =>
        new(tckn, "Ahmet", "Yılmaz", 1, "05001234567");

    private static UetdsYuk Yuk(
        decimal agirlik = 12_000m, int yukleme = 34, int bosaltma = 35,
        string? gonderenVkn = GecerliVkn, string gonderen = "Anadolu Gıda A.Ş.") =>
        new(gonderen, gonderenVkn, yukleme, "Tuzla", "Ege Market Ltd.", null, bosaltma, "Bornova",
            "Kuru gıda", agirlik);

    private static UetdsSefer Sefer(
        string plaka = "34ABC123", IReadOnlyList<UetdsPersonel>? personel = null,
        IReadOnlyList<UetdsYuk>? yukler = null, string? dorse = "34TR456") =>
        new(plaka, Tarih, Saat, 34, 35, personel ?? [Sofor()], yukler ?? [Yuk()], dorse);

    [Test]
    public void Tam_bildirim_gecerli()
    {
        Assert.That(UetdsKurallari.Dogrula(Sefer()).Gecerli, Is.True);
    }

    [Test]
    public void Plakasiz_sefer_bildirilemez()
    {
        var sonuc = UetdsKurallari.Dogrula(Sefer(plaka: ""));

        Assert.That(sonuc.Eksikler, Has.Some.Contains("Araç plakası"));
    }

    [TestCase("34ABC123", true)]
    [TestCase("06 AB 1234", true, Description = "Boşluklu yazım kabul edilir, temizlenir")]
    [TestCase("34-ABC-123", true)]
    [TestCase("99ABC123", false, Description = "99 diye il yok")]
    [TestCase("00ABC12", false)]
    [TestCase("ABC123", false, Description = "İl koduyla başlamıyor")]
    [TestCase("34123456", false, Description = "Harf yok")]
    [TestCase("34ABCDEF", false, Description = "Rakam yok")]
    [TestCase("34AB", false, Description = "Çok kısa")]
    public void Plaka_dogrulamasi(string plaka, bool beklenen)
    {
        Assert.That(UetdsKurallari.PlakaGecerli(plaka), Is.EqualTo(beklenen));
    }

    [Test]
    public void Plaka_servis_bicimine_temizlenir()
    {
        Assert.That(UetdsKurallari.Temizle(" 34 abc-123 "), Is.EqualTo("34ABC123"));
    }

    [Test]
    public void Soforsuz_sefer_bildirilemez()
    {
        var sonuc = UetdsKurallari.Dogrula(Sefer(personel: []));

        Assert.That(sonuc.Eksikler, Has.Some.Contains("şoför"));
    }

    [Test]
    public void Gecersiz_tckn_reddedilir()
    {
        var sonuc = UetdsKurallari.Dogrula(Sefer(personel: [Sofor("12345678901")]));

        Assert.That(sonuc.Eksikler, Has.Some.Contains("TC kimlik"));
    }

    [Test]
    public void Yuksuz_sefer_bildirilemez()
    {
        var sonuc = UetdsKurallari.Dogrula(Sefer(yukler: []));

        Assert.That(sonuc.Eksikler, Has.Some.Contains("bildirilecek yük yok"));
    }

    [Test]
    public void Agirliksiz_yuk_reddedilir()
    {
        var sonuc = UetdsKurallari.Dogrula(Sefer(yukler: [Yuk(agirlik: 0)]));

        Assert.That(sonuc.Eksikler, Has.Some.Contains("ağırlık"));
    }

    [Test]
    public void Cozulemeyen_il_kodu_reddedilir()
    {
        // 0, adres kaydında il bilgisi olmadığında servisin döndürdüğü değer.
        var sonuc = UetdsKurallari.Dogrula(Sefer(yukler: [Yuk(yukleme: 0)]));

        Assert.That(sonuc.Eksikler, Has.Some.Contains("yükleme ili"));
    }

    [Test]
    public void Bos_vergi_no_kabul_edilir_hatali_olan_reddedilir()
    {
        // Bireysel gönderici kimliksiz olabilir; ama girilmiş yanlış numara bildirimin
        // tamamını reddettirir, o yüzden boş olmakla hatalı olmak aynı şey değil.
        Assert.Multiple(() =>
        {
            Assert.That(UetdsKurallari.Dogrula(Sefer(yukler: [Yuk(gonderenVkn: null)])).Gecerli, Is.True);
            Assert.That(UetdsKurallari.Dogrula(Sefer(yukler: [Yuk(gonderenVkn: "1111111111")])).Gecerli, Is.False);
        });
    }

    [Test]
    public void Gonderen_unvani_zorunlu()
    {
        var sonuc = UetdsKurallari.Dogrula(Sefer(yukler: [Yuk(gonderen: "")]));

        Assert.That(sonuc.Eksikler, Has.Some.Contains("gönderici unvanı"));
    }

    [Test]
    public void Eksikler_tek_listede_toplanir()
    {
        // Kullanıcı eksikleri tek tek keşfetmemeli; hepsi bir arada dönmeli.
        var sonuc = UetdsKurallari.Dogrula(
            Sefer(plaka: "", personel: [], yukler: [Yuk(agirlik: 0, yukleme: 0)]));

        Assert.That(sonuc.Eksikler, Has.Count.GreaterThanOrEqualTo(4));
    }

    [Test]
    public void Gecersiz_dorse_plakasi_reddedilir()
    {
        var sonuc = UetdsKurallari.Dogrula(Sefer(dorse: "XX"));

        Assert.That(sonuc.Eksikler, Has.Some.Contains("Dorse"));
    }

    [Test]
    public void Dorsesiz_sefer_gecerli()
    {
        Assert.That(UetdsKurallari.Dogrula(Sefer(dorse: null)).Gecerli, Is.True);
    }

    [TestCase("K1", true)]
    [TestCase("C2", true)]
    [TestCase("L2", true)]
    [TestCase("k1 ", true, Description = "Küçük harf ve boşluk normalleşir")]
    [TestCase("K2", false, Description = "Özel taşıma; ticari eşya bildirimi gerekmez")]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void Bildirim_yukumlulugu_belgeye_gore(string? belge, bool beklenen)
    {
        Assert.That(UetdsKurallari.BildirimGerekli(belge), Is.EqualTo(beklenen));
    }

    [Test]
    public void Toplam_agirlik_yuklerden_toplanir()
    {
        var sefer = Sefer(yukler: [Yuk(agirlik: 8_000m), Yuk(agirlik: 4_500m)]);

        Assert.That(sefer.ToplamAgirlikKg, Is.EqualTo(12_500m));
    }

    [Test]
    public void Hareketten_sonraki_bildirim_gecikmis()
    {
        var hareket = new DateTime(2026, 5, 20, 8, 0, 0, DateTimeKind.Utc);

        Assert.Multiple(() =>
        {
            Assert.That(UetdsKurallari.Gecikmis(hareket, hareket.AddMinutes(-30), hareket), Is.False);
            Assert.That(UetdsKurallari.Gecikmis(hareket, hareket.AddMinutes(30), hareket), Is.True);
            Assert.That(UetdsKurallari.Gecikmis(null, null, hareket), Is.False, "planlanmamış sefer ölçülemez");
        });
    }
}

/// <summary>İl kodu çevirisi — adres alanı serbest metin olduğu için asıl risk buradadır.</summary>
[TestFixture]
public sealed class TurkishProvincesTests
{
    [TestCase("İstanbul", 34)]
    [TestCase("istanbul", 34)]
    [TestCase("ISTANBUL", 34)]
    [TestCase("Istanbul", 34)]
    [TestCase("İZMİR", 35)]
    [TestCase("Şanlıurfa", 63)]
    [TestCase("sanliurfa", 63)]
    [TestCase("Urfa", 63)]
    [TestCase("Afyonkarahisar", 3)]
    [TestCase("Afyon", 3)]
    [TestCase("Mersin", 33)]
    [TestCase("İçel", 33)]
    [TestCase("Kahramanmaraş", 46)]
    [TestCase("Çanakkale", 17)]
    [TestCase("Ağrı", 4)]
    [TestCase("Muğla", 48)]
    public void Il_adindan_kod(string ad, int beklenen)
    {
        Assert.That(TurkishProvinces.CodeOf(ad), Is.EqualTo(beklenen));
    }

    [Test]
    public void Tanimsiz_il_null_doner()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TurkishProvinces.CodeOf("Berlin"), Is.Null);
            Assert.That(TurkishProvinces.CodeOf(""), Is.Null);
            Assert.That(TurkishProvinces.CodeOf(null), Is.Null);
        });
    }

    [Test]
    public void Seksen_bir_il_tanimli()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TurkishProvinces.List, Has.Count.EqualTo(81));
            Assert.That(TurkishProvinces.NameOf(1), Is.EqualTo("Adana"));
            Assert.That(TurkishProvinces.NameOf(81), Is.EqualTo("Düzce"));
            Assert.That(TurkishProvinces.NameOf(82), Is.Null);
        });
    }
}

/// <summary>Bildirim kaydının yaşam döngüsü ve yeniden deneme davranışı.</summary>
[TestFixture]
public sealed class UetdsNotificationTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 6, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Departure = new(2026, 5, 20, 8, 0, 0, DateTimeKind.Utc);

    private static UetdsNotification Hazir()
    {
        var notification = UetdsNotification.Create(Guid.CreateVersion7(), Departure);
        notification.Prepare("{}", "34ABC123", null, "Ahmet Yılmaz", 2, 12_000m, Departure, []);
        return notification;
    }

    [Test]
    public void Eksigi_olan_bildirim_kuyruga_alinmaz()
    {
        var notification = UetdsNotification.Create(Guid.CreateVersion7(), Departure);
        notification.Prepare("{}", null, null, null, 0, 0, Departure, ["Araç plakası eksik."]);

        Assert.Throws<InvalidOperationException>(() => notification.Queue(Now));
    }

    [Test]
    public void Kuyruga_alinan_bildirim_hemen_denenir()
    {
        var notification = Hazir();
        notification.Queue(Now);

        Assert.Multiple(() =>
        {
            Assert.That(notification.Status, Is.EqualTo(UetdsBildirimDurumu.Kuyrukta));
            Assert.That(notification.NextAttemptAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public void Gonderim_sonrasi_sonlandirma_bekler()
    {
        // Sefer açıldı ama bildirim sonlandırılmadı: resmen yapılmış sayılmaz, kuyrukta kalmalı.
        var notification = Hazir();
        notification.Queue(Now);
        notification.MarkSent(987654321, "TKP-1", Now);

        Assert.Multiple(() =>
        {
            Assert.That(notification.Status, Is.EqualTo(UetdsBildirimDurumu.Gonderildi));
            Assert.That(notification.SeferReferansNo, Is.EqualTo(987654321));
            Assert.That(notification.NextAttemptAt, Is.Not.Null);
            Assert.That(notification.ConfirmedAt, Is.Null);
        });
    }

    [Test]
    public void Sonlandirilan_bildirim_kuyruktan_cikar()
    {
        var notification = Hazir();
        notification.Queue(Now);
        notification.MarkSent(1, null, Now);
        notification.MarkConfirmed(Now.AddMinutes(1));

        Assert.Multiple(() =>
        {
            Assert.That(notification.Status, Is.EqualTo(UetdsBildirimDurumu.Onaylandi));
            Assert.That(notification.NextAttemptAt, Is.Null);
        });
    }

    [Test]
    public void Kalici_hatada_yeniden_denenmez()
    {
        var notification = Hazir();
        notification.Queue(Now);
        notification.MarkFailed("Yetkisiz kullanıcı.", Now, permanent: true);

        Assert.Multiple(() =>
        {
            Assert.That(notification.Status, Is.EqualTo(UetdsBildirimDurumu.Basarisiz));
            Assert.That(notification.NextAttemptAt, Is.Null);
        });
    }

    [Test]
    public void Gecici_hatada_gecikme_artar()
    {
        var notification = Hazir();
        notification.Queue(Now);

        notification.MarkFailed("Servise ulaşılamadı.", Now);
        var ilk = notification.NextAttemptAt;

        notification.MarkFailed("Servise ulaşılamadı.", Now);
        var ikinci = notification.NextAttemptAt;

        Assert.That(ikinci, Is.GreaterThan(ilk));
    }

    [Test]
    public void Deneme_hakki_bitince_basarisiz()
    {
        var notification = Hazir();
        notification.Queue(Now);

        for (var i = 0; i < UetdsNotification.MaxAttempts; i++)
            notification.MarkFailed("Geçici hata.", Now);

        Assert.That(notification.Status, Is.EqualTo(UetdsBildirimDurumu.Basarisiz));
    }

    [Test]
    public void Gonderilmis_bildirim_hatada_kuyrukta_kalir()
    {
        // Sefer açılmış ama sonlandırılmamış bildirim, hiç açılmamış bildirimden daha acil;
        // duruma "Kuyrukta" deyip referans numarasını unutmuş gibi davranmamalı.
        var notification = Hazir();
        notification.Queue(Now);
        notification.MarkSent(42, null, Now);
        notification.MarkFailed("Sonlandırma başarısız.", Now);

        Assert.Multiple(() =>
        {
            Assert.That(notification.Status, Is.EqualTo(UetdsBildirimDurumu.Gonderildi));
            Assert.That(notification.SeferReferansNo, Is.EqualTo(42));
            Assert.That(notification.NextAttemptAt, Is.Not.Null);
        });
    }

    [Test]
    public void Gonderilmis_bildirimin_icerigi_degistirilemez()
    {
        var notification = Hazir();
        notification.Queue(Now);
        notification.MarkSent(1, null, Now);

        Assert.Throws<InvalidOperationException>(() =>
            notification.Prepare("{}", "06XYZ99", null, "Başka Sürücü", 1, 5_000m, Departure, []));
    }

    [Test]
    public void Onaylanmis_bildirim_yeniden_gonderilemez()
    {
        var notification = Hazir();
        notification.Queue(Now);
        notification.MarkSent(1, null, Now);
        notification.MarkConfirmed(Now);

        Assert.Throws<InvalidOperationException>(() => notification.Requeue(Now));
    }

    [Test]
    public void Yeniden_deneme_referansi_korur()
    {
        var notification = Hazir();
        notification.Queue(Now);
        notification.MarkSent(77, null, Now);
        notification.MarkFailed("Kalıcı.", Now, permanent: true);

        notification.Requeue(Now.AddHours(1));

        Assert.Multiple(() =>
        {
            // Referans varsa yeniden sefer açılmamalı; kaldığı yerden sonlandırılmalı.
            Assert.That(notification.Status, Is.EqualTo(UetdsBildirimDurumu.Gonderildi));
            Assert.That(notification.SeferReferansNo, Is.EqualTo(77));
            Assert.That(notification.Attempts, Is.Zero);
        });
    }

    [Test]
    public void Hareketten_sonra_onaylanan_bildirim_gecikmis_sayilir()
    {
        var notification = Hazir();
        notification.Queue(Now);
        notification.MarkSent(1, null, Departure.AddMinutes(30));
        notification.MarkConfirmed(Departure.AddMinutes(31));

        Assert.That(notification.IsLate(Departure.AddHours(1)), Is.True);
    }

    [Test]
    public void Hareketten_once_onaylanan_bildirim_gecikmis_degil()
    {
        var notification = Hazir();
        notification.Queue(Now);
        notification.MarkSent(1, null, Now);
        notification.MarkConfirmed(Now.AddMinutes(1));

        Assert.That(notification.IsLate(Departure.AddHours(1)), Is.False);
    }

    [Test]
    public void Bildirilmemis_sefer_hareket_gecince_gecikmis_gorunur()
    {
        // Henüz gönderilmemiş bildirim: araç kalktıysa gecikme başlamıştır.
        var notification = Hazir();
        notification.Queue(Now);

        Assert.That(notification.IsLate(Departure.AddMinutes(1)), Is.True);
    }
}
