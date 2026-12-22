using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// TCMB bülteninin ayrıştırılması. Bülten biçimi yıllardır sabit ama tek bir boş alan
/// tüm kur tablosunu düşürmemeli.
/// </summary>
[TestFixture]
public sealed class TcmbRateParserTests
{
    private const string Bulletin = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Tarih_Date Tarih="20.05.2026" Date="05/20/2026" Bulten_No="2026/95">
          <Currency CrossOrder="0" Kod="USD" CurrencyCode="USD">
            <Unit>1</Unit>
            <Isim>ABD DOLARI</Isim>
            <ForexBuying>34.1234</ForexBuying>
            <ForexSelling>34.1845</ForexSelling>
            <BanknoteBuying>34.0994</BanknoteBuying>
            <BanknoteSelling>34.2358</BanknoteSelling>
          </Currency>
          <Currency CrossOrder="9" Kod="JPY" CurrencyCode="JPY">
            <Unit>100</Unit>
            <Isim>JAPON YENI</Isim>
            <ForexBuying>22.5010</ForexBuying>
            <ForexSelling>22.6543</ForexSelling>
            <BanknoteBuying></BanknoteBuying>
            <BanknoteSelling></BanknoteSelling>
          </Currency>
          <Currency CrossOrder="21" Kod="XDR" CurrencyCode="XDR">
            <Unit>1</Unit>
            <Isim>SDR</Isim>
            <ForexBuying></ForexBuying>
            <ForexSelling></ForexSelling>
            <BanknoteBuying></BanknoteBuying>
            <BanknoteSelling></BanknoteSelling>
            <CrossRateUSD>1.3421</CrossRateUSD>
          </Currency>
        </Tarih_Date>
        """;

    [Test]
    public void Bulten_tarihi_ve_numarasi_okunur()
    {
        var bulletin = TcmbRateParser.Parse(Bulletin);

        Assert.That(bulletin, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(bulletin!.Date, Is.EqualTo(new DateOnly(2026, 5, 20)));
            Assert.That(bulletin.BulletinNo, Is.EqualTo("2026/95"));
        });
    }

    [Test]
    public void Dort_kur_da_okunur()
    {
        var usd = TcmbRateParser.Parse(Bulletin)!.Rates.Single(r => r.Currency == "USD");

        Assert.Multiple(() =>
        {
            Assert.That(usd.ForexBuying, Is.EqualTo(34.1234m));
            Assert.That(usd.ForexSelling, Is.EqualTo(34.1845m));
            Assert.That(usd.BanknoteBuying, Is.EqualTo(34.0994m));
            Assert.That(usd.BanknoteSelling, Is.EqualTo(34.2358m));
            Assert.That(usd.Unit, Is.EqualTo(1));
        });
    }

    [Test]
    public void Birim_bilgisi_korunur()
    {
        var jpy = TcmbRateParser.Parse(Bulletin)!.Rates.Single(r => r.Currency == "JPY");

        Assert.That(jpy.Unit, Is.EqualTo(100));
        Assert.That(jpy.BanknoteBuying, Is.Null, "efektif kur yayımlanmamış");
    }

    [Test]
    public void Hicbir_kuru_olmayan_para_birimi_atlanir()
    {
        // XDR yalnızca çapraz kurla yayımlanır; kur tablosuna boş satır girmemeli.
        var codes = TcmbRateParser.Parse(Bulletin)!.Rates.Select(r => r.Currency).ToList();

        Assert.That(codes, Does.Not.Contain("XDR"));
        Assert.That(codes, Has.Count.EqualTo(2));
    }

    [Test]
    public void Virgullu_ondalik_da_okunur()
    {
        const string xml = """
            <Tarih_Date Tarih="20.05.2026">
              <Currency CurrencyCode="EUR"><Unit>1</Unit><ForexBuying>37,1234</ForexBuying></Currency>
            </Tarih_Date>
            """;

        Assert.That(TcmbRateParser.Parse(xml)!.Rates[0].ForexBuying, Is.EqualTo(37.1234m));
    }

    [Test]
    public void Bozuk_xml_null_doner()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TcmbRateParser.Parse("<Tarih_Date"), Is.Null);
            Assert.That(TcmbRateParser.Parse(""), Is.Null);
            Assert.That(TcmbRateParser.Parse("<html><body>404</body></html>"), Is.Null);
        });
    }

    [Test]
    public void Tarihsiz_bulten_kabul_edilmez()
    {
        // Tarih olmadan kur hangi güne ait bilinmez; kaydetmek yanlış değerleme üretir.
        const string xml = """
            <Tarih_Date><Currency CurrencyCode="USD"><ForexBuying>34.1</ForexBuying></Currency></Tarih_Date>
            """;

        Assert.That(TcmbRateParser.Parse(xml), Is.Null);
    }

    [Test]
    public void Gercek_bultendeki_stil_yonergesi_ayristirmayi_bozmaz()
    {
        // TCMB bülteni kök öğeden önce bir xml-stylesheet yönergesi taşır ve boş
        // çapraz kur öğeleri içerir; ikisi de bültenin gerçek hâlinde vardır.
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <?xml-stylesheet type="text/xsl" href="isokur.xsl"?>
            <Tarih_Date Tarih="07.08.2026" Date="08/07/2026"  Bulten_No="2026/146" >
            	<Currency CrossOrder="0" Kod="USD" CurrencyCode="USD">
            			<Unit>1</Unit>
            			<Isim>ABD DOLARI</Isim>
            			<ForexBuying>47.5229</ForexBuying>
            			<ForexSelling>47.6085</ForexSelling>
            			<BanknoteBuying>47.4896</BanknoteBuying>
            			<BanknoteSelling>47.6799</BanknoteSelling>
            			<CrossRateUSD/>
            			<CrossRateOther/>
            	</Currency>
            </Tarih_Date>
            """;

        var bulletin = TcmbRateParser.Parse(xml);

        Assert.That(bulletin, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(bulletin!.Date, Is.EqualTo(new DateOnly(2026, 8, 7)));
            Assert.That(bulletin.BulletinNo, Is.EqualTo("2026/146"));
            Assert.That(bulletin.Rates.Single().ForexBuying, Is.EqualTo(47.5229m));
        });
    }

    [Test]
    public void Adres_tarihe_gore_kurulur()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TcmbRateParser.BuildUrl(new DateOnly(2026, 5, 20)),
                Is.EqualTo("https://www.tcmb.gov.tr/kurlar/202605/20052026.xml"));
            Assert.That(TcmbRateParser.BuildUrl(null),
                Is.EqualTo("https://www.tcmb.gov.tr/kurlar/today.xml"));
        });
    }
}
