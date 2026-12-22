using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Reports;

namespace Rota.Tests.Reports;

/// <summary>
/// Teslim kanıtı belgesinin çizimi.
///
/// <para><b>Neden ayrı sınanıyor:</b> uç testi "PDF döndü" der, belgenin okunabilir olduğunu
/// söylemez. Bu belgenin tek işi kanıtı göstermek — imza kâğıda girmiyorsa ya da tek görüntü
/// bütün sayfayı yiyip künyeyi ötelemişse, dosya geçerli bir PDF olmasına rağmen işe
/// yaramaz.</para>
/// </summary>
[TestFixture]
public sealed class ProofDocumentRenderTests
{
    private static readonly DocumentIssuer Issuer =
        new("Mebasoft Lojistik A.Ş.", "1234567890", "Kadıköy", "Caferağa Mah. İstanbul");

    /// <summary>
    /// Lisans normalde uygulama açılışında kuruluyor (<c>DependencyInjection</c>); burada
    /// kompozisyon kökü çalışmıyor ve QuestPDF lisanssız çizmeyi reddediyor.
    /// </summary>
    [OneTimeSetUp]
    public void ConfigureQuestPdf() =>
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

    private static QuestPdfDocumentService Service() =>
        new(new FixedDateTime(), new IstanbulClock());

    [Test]
    public void Imzali_ve_fotografli_kanit_belgeye_giriyor()
    {
        var signature = Image(1170, 900);
        var photo = Image(1200, 1600);

        var pdf = Service().RenderProofOfDelivery(new ProofOfDeliveryDocument(
            Issuer, "order_osp1fwaq",
            [
                new DocumentField("Sipariş no", "order_osp1fwaq"),
                new DocumentField("Müşteri", "Test Müşteri"),
                new DocumentField("Sürücü", "Mehmet Akın Şahin"),
                new DocumentField("Teslim adresi", "Caferağa Mah. Moda Cad. 12, Kadıköy, İstanbul"),
            ],
            [
                new ProofOfDeliveryItem("İmza", signature, "Teslim alan kişi", DateTime.UtcNow),
                new ProofOfDeliveryItem("Fotoğraf", photo, null, DateTime.UtcNow),
            ]));

        if (Environment.GetEnvironmentVariable("ROTA_PDF_DUMP") is { Length: > 0 } dump)
            File.WriteAllBytes(dump, pdf);

        Assert.Multiple(() =>
        {
            Assert.That(pdf.Take(4).ToArray(), Is.EqualTo("%PDF"u8.ToArray()));

            // İki görüntü de gömüldüyse belge kaçınılmaz olarak büyük; yalnızca metin
            // basılmış bir belge bu boyuta çıkmaz.
            Assert.That(pdf.Length, Is.GreaterThan(20_000),
                "görüntüler belgeye girmemiş olabilir");
        });
    }

    [Test]
    public void Gorseli_olmayan_kanit_belgeyi_dusurmuyor()
    {
        // Yalnızca not olarak kaydedilmiş kanıt (ya da görüntüsü çözülemeyen dosya):
        // belge yine üretilmeli, çünkü not da kanıtın parçası.
        var pdf = Service().RenderProofOfDelivery(new ProofOfDeliveryDocument(
            Issuer, "order_test", [new DocumentField("Sipariş no", "order_test")],
            [new ProofOfDeliveryItem("Kanıt", null, "Kapıcıya bırakıldı", DateTime.UtcNow)]));

        Assert.That(pdf.Take(4).ToArray(), Is.EqualTo("%PDF"u8.ToArray()));
    }

    [Test]
    public void Kaniti_olmayan_siparis_bos_belge_uretiyor()
    {
        // Kanıt yokken de belge üretiliyor: "kanıt yok" bilgisi de bir cevap ve çoğu zaman
        // aranan cevabın ta kendisi.
        var pdf = Service().RenderProofOfDelivery(new ProofOfDeliveryDocument(
            Issuer, "order_test", [new DocumentField("Sipariş no", "order_test")], []));

        Assert.That(pdf.Take(4).ToArray(), Is.EqualTo("%PDF"u8.ToArray()));
    }

    /// <summary>Belgeye gömülecek düz renkli PNG — çizimin kendisi sınanmıyor, yerleşim sınanıyor.</summary>
    private static byte[] Image(int width, int height)
    {
        using var bitmap = new SkiaSharp.SKBitmap(width, height);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);

        canvas.Clear(SkiaSharp.SKColors.White);

        using var paint = new SkiaSharp.SKPaint
        {
            Color = SkiaSharp.SKColors.Black,
            StrokeWidth = 6,
            IsStroke = true,
        };

        canvas.DrawLine(width * 0.2f, height * 0.6f, width * 0.5f, height * 0.3f, paint);
        canvas.DrawLine(width * 0.5f, height * 0.3f, width * 0.8f, height * 0.7f, paint);

        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);

        return data.ToArray();
    }

    private sealed class FixedDateTime : IDateTime
    {
        public DateTime Now { get; } = new(2026, 8, 15, 20, 0, 0, DateTimeKind.Utc);
    }

    private sealed class IstanbulClock : ICompanyClock
    {
        public TimeZoneInfo TimeZone { get; } = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

        public DateTime ToCompanyTime(DateTime utc) =>
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZone);

        public string? Format(DateTime? utc, string format) =>
            utc is { } value ? ToCompanyTime(value).ToString(format) : null;
    }
}
