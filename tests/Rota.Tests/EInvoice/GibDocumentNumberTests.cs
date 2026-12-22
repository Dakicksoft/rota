using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Tests.EInvoice;

/// <summary>
/// GİB e-belge numarası biçimi.
///
/// <para>Kural bir tercih değil, şema kuralı: 3 seri + 4 yıl + 9 sıra = <b>16 karakter</b>.
/// Üretilen numara 13 karakterdi; bu numarayla gönderilen belge GİB doğrulamasından
/// döner ve hata ancak entegratör yanıtında görülür — yani fatura kesildikten sonra.</para>
/// </summary>
[TestFixture]
public sealed class GibDocumentNumberTests
{
    [Test]
    public void Numara_on_alti_karakter()
    {
        var number = GibDocumentNumber.Build("RTA", 2026, 1);

        Assert.Multiple(() =>
        {
            Assert.That(number, Is.EqualTo("RTA2026000000001"));
            Assert.That(number, Has.Length.EqualTo(GibDocumentNumber.Length));
        });
    }

    [Test]
    public void En_buyuk_sira_numarasi_tasmaz()
    {
        var number = GibDocumentNumber.Build("RTA", 2026, GibDocumentNumber.MaxSequence);

        Assert.Multiple(() =>
        {
            Assert.That(number, Is.EqualTo("RTA2026999999999"));
            Assert.That(number, Has.Length.EqualTo(16));
        });
    }

    [Test]
    public void Seri_normallestirilir()
    {
        // Yapılandırmadan boşluklu ya da küçük harfli gelen seri belgeyi bozmamalı.
        Assert.That(GibDocumentNumber.Build(" rta ", 2026, 5), Is.EqualTo("RTA2026000000005"));
    }

    [TestCase("RT", Description = "İki karakter")]
    [TestCase("RTAB", Description = "Dört karakter")]
    [TestCase("R-A", Description = "Geçersiz karakter")]
    [TestCase("")]
    [TestCase(null)]
    public void Gecersiz_seri_reddedilir(string? series)
    {
        Assert.Throws<ArgumentException>(() => GibDocumentNumber.Build(series!, 2026, 1));
    }

    [TestCase(0L)]
    [TestCase(-1L)]
    [TestCase(1_000_000_000L, Description = "Dokuz haneyi aşıyor")]
    public void Gecersiz_sira_reddedilir(long sequence)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => GibDocumentNumber.Build("RTA", 2026, sequence));
    }

    [Test]
    public void Gecersiz_yil_reddedilir()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GibDocumentNumber.Build("RTA", 26, 1));
    }

    [TestCase("RTA2026000000001", true)]
    [TestCase("RTI2026000000042", true)]
    [TestCase("RTA2026000001", false, Description = "13 karakter — eski biçim")]
    [TestCase("RTA20260000000001", false, Description = "17 karakter")]
    [TestCase("RT@2026000000001", false, Description = "Seride geçersiz karakter")]
    [TestCase("RTA202600000000A", false, Description = "Sırada harf")]
    [TestCase("RTA1899000000001", false, Description = "Makul olmayan yıl")]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void Dogrulama(string? number, bool expected)
    {
        Assert.That(GibDocumentNumber.IsValid(number), Is.EqualTo(expected));
    }

    [Test]
    public void Numaranin_parcalari_ayiklanir()
    {
        const string number = "RTA2026000000317";

        Assert.Multiple(() =>
        {
            Assert.That(GibDocumentNumber.SeriesOf(number), Is.EqualTo("RTA"));
            Assert.That(GibDocumentNumber.YearOf(number), Is.EqualTo(2026));
            Assert.That(GibDocumentNumber.SequenceOf(number), Is.EqualTo(317));
        });
    }

    [Test]
    public void Bozuk_numaradan_parca_ayiklanmaz()
    {
        Assert.Multiple(() =>
        {
            Assert.That(GibDocumentNumber.SeriesOf("RTA2026000001"), Is.Null);
            Assert.That(GibDocumentNumber.YearOf("RTA2026000001"), Is.Null);
            Assert.That(GibDocumentNumber.SequenceOf("RTA2026000001"), Is.Null);
        });
    }

    // ── Belge üreticileri ────────────────────────────────────────────────────

    [Test]
    public void Fatura_ve_irsaliye_ayni_bicimde()
    {
        Assert.Multiple(() =>
        {
            Assert.That(GibDocumentNumber.IsValid(DocumentNumbers.Invoice(2026, 1)), Is.True);
            Assert.That(GibDocumentNumber.IsValid(DespatchAdvice.BuildNumber(2026, 1)), Is.True);
        });
    }

    [Test]
    public void Seri_yapilandirmadan_gelir()
    {
        // Seri mükellefe özeldir; sabit kodlanmış bir seri başka bir mükellefte reddedilir.
        Assert.Multiple(() =>
        {
            Assert.That(DocumentNumbers.Invoice(2026, 1, "ABC"), Does.StartWith("ABC"));
            Assert.That(DespatchAdvice.BuildNumber(2026, 1, "XYZ"), Does.StartWith("XYZ"));
        });
    }

    [Test]
    public void Seri_verilmezse_varsayilan_kullanilir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DocumentNumbers.Invoice(2026, 1), Does.StartWith("RTA"));
            Assert.That(DespatchAdvice.BuildNumber(2026, 1), Does.StartWith("RTI"));
        });
    }
}
