using Rota.Domain.Packing;
using System.Text;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Infrastructure.Reports;

namespace Rota.Tests.Reports;

/// <summary>
/// Belge PDF'leri.
///
/// <para>Testler PDF'in <i>içeriğini</i> okumuyor — QuestPDF'in çıktısını ayrıştırmak
/// testi biçim değişikliğine kırılgan kılardı. Sınanan şey, üçünün de gerçekten bir PDF
/// üretmesi ve alan eksikliğinde patlamaması: bu belgeler kullanıcının eline geçen
/// evraklar, boş dönmeleri sessiz bir hata olurdu.</para>
/// </summary>
[TestFixture]
public sealed class DocumentPdfTests
{
    private readonly QuestPdfDocumentService _service = new(new FixedClock(), new Rota.Tests.TestData.FixedCompanyClock());

    /// <summary>Lisans üretimde <c>AddInfrastructure</c> içinde kuruluyor; test onu çağırmıyor.</summary>
    [OneTimeSetUp]
    public void ConfigureLicense() =>
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

    private static readonly DocumentIssuer Issuer =
        new("Rota Lojistik A.Ş.", "1234567808", "Kadıköy", "Fenerbahçe Mah. İstanbul");

    [Test]
    public void Bordro_zarfi_pdf_uretir()
    {
        var document = new PayslipDocument(
            Issuer, "Yıldız Sürücü", "PER-1111", "11111111110", 2026, 4,
            Earnings: [new PayslipLine("Brüt ücret", 5_000_000)],
            Deductions:
            [
                new PayslipLine("SGK işçi payı", 700_000, IsDeduction: true),
                new PayslipLine("Gelir vergisi", 637_500, IsDeduction: true),
            ],
            NetPay: 3_574_550, EmployerCost: 6_137_500);

        AssertPdf(_service.RenderPayslip(document));
    }

    [Test]
    public void Bordro_zarfi_eksik_personel_bilgisiyle_de_basilir()
    {
        // Çıkışı yapılmış personelin sicil no'su ya da kimliği eksik olabilir; zarf yine
        // de basılmalı — eksik alan yüzünden evrak üretilememesi kullanıcıyı kilitler.
        var document = new PayslipDocument(
            Issuer, "—", null, null, 2026, 4, [], [], NetPay: 0, EmployerCost: 0);

        AssertPdf(_service.RenderPayslip(document));
    }

    [Test]
    public void Sozlesme_pdf_uretir()
    {
        var document = new ContractDocument(
            Issuer, "SZL-2026-0001", "Yıllık taşıma çerçeve sözleşmesi", "Müşteri",
            "Yıldız Lojistik", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), "TRY",
            Summary: [new DocumentField("Durum", "Yürürlükte")],
            Terms:
            [
                new DocumentField("Ödeme vadesi", "45 gün"),
                new DocumentField("Azami hasar sorumluluğu", "50.000,00 TRY"),
            ],
            Notes: "Yakıt farkı aylık TÜİK endeksine göre güncellenir.");

        AssertPdf(_service.RenderContract(document));
    }

    [Test]
    public void Mutabakat_mektubu_pdf_uretir()
    {
        var letter = new ReconciliationLetter(
            Issuer, "MUT-2026-0007", "Demir Nakliyat", "Cari hesap", 2026, 3,
            OurAmount: 12_500_000, "TRY", new DateOnly(2026, 4, 5), ResponseUrl: null);

        AssertPdf(_service.RenderReconciliationLetter(letter));
    }

    [Test]
    public void Mutabakat_mektubunda_jeton_bulunmaz()
    {
        var letter = new ReconciliationLetter(
            Issuer, "MUT-2026-0007", "Demir Nakliyat", "Cari hesap", 2026, 3,
            12_500_000, "TRY", new DateOnly(2026, 4, 5), ResponseUrl: null);

        var pdf = _service.RenderReconciliationLetter(letter);
        var text = Encoding.Latin1.GetString(pdf);

        // Mektup e-postayla dolaşıyor; jeton karşı tarafın kimliği yerine geçtiği için
        // belgeye gömülmemeli.
        Assert.That(text, Does.Not.Contain("token"));
    }

    // ── Yükleme planı ───────────────────────────────────────────────────────

    /// <summary>
    /// Gerçek bir PNG: 2×2 piksel. QuestPDF görüntüyü çözerek gömüyor, bu yüzden
    /// uydurma bayt dizisi kabul edilmiyor — testin de geçerli bir resim vermesi gerek.
    /// </summary>
    private static byte[] TinyPng() => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAF0lEQVQIHWP8z8Dwn4GJgYGBiYGB"
        + "AQBpAgMAg6gVXQAAAABJRU5ErkJggg==");

    private static LoadPlanDocument LoadPlan(
        IReadOnlyList<LoadPlanView>? views = null, IReadOnlyList<LoadPlanRow>? rows = null,
        bool axleValid = true, int unplaced = 0) =>
        new(Issuer, "Sefer 2026-04-12", "loadplan_m6t0", "34 ABC 123 · Mercedes Actros",
            "Sefer planı", new DateTime(2026, 4, 12, 8, 0, 0, DateTimeKind.Utc),
            13600, 2480, 2700, 24000,
            78.4, 65.2, 15_650,
            axleValid, 6_800, 8_850, 3.2, 48.6,
            unplaced, unplaced > 0 ? "[{\"Label\":\"Palet D\",\"Reason\":\"Kasaya sığmadı\"}]" : null,
            views ?? [new LoadPlanView("3B görünüm", TinyPng())],
            rows ?? [new LoadPlanRow(1, "Palet A", "PLT-A", "order_123", 1200, 800, 1400, 420, true)]);

    [Test]
    public void Yukleme_plani_pdf_uretir()
    {
        AssertPdf(_service.RenderLoadPlan(LoadPlan()));
    }

    [Test]
    public void Dort_aci_da_belgeye_giriyor()
    {
        // Kâğıt döndürülemez; tek açı yükleyiciye kutunun kasanın neresine geldiğini
        // göstermez.
        var views = new[] { "3B", "Üst", "Ön", "Yan" }
            .Select(label => new LoadPlanView(label + " görünüm", TinyPng())).ToList();

        var pdf = _service.RenderLoadPlan(LoadPlan(views));

        AssertPdf(pdf);

        // Dört ayrı görüntü gömülmüş olmalı; tek resim nesnesi, açıların birbirinin
        // üzerine yazıldığı anlamına gelirdi.
        var images = System.Text.RegularExpressions.Regex.Matches(
            System.Text.Encoding.Latin1.GetString(pdf), "/Subtype\\s*/Image").Count;

        Assert.That(images, Is.GreaterThanOrEqualTo(4));
    }

    [Test]
    public void Load_plan_prints_work_order_fields_and_step_pages()
    {
        var workOrder = new LoadPlanWorkOrder(
            "IE-2026-118", "MSCU 123456-7", "TR 0049981", new DateOnly(2026, 12, 18),
            "6 spanzet, 2 hava yastığı", "Ayşe Yılmaz", "Can Demir", "Kapı tarafı forklift ile.",
            "34 ABC 01", "34 DRS 02", "Ali Kaya", "Gebze Depo", "Münih", "Türkiye", "Almanya");

        // 13 adım: ikişerli satırlarda tek kalan da basılmalı; biri görüntüsüz (sınırı aşan adım).
        var steps = Enumerable.Range(1, 13)
            .Select(n => new LoadPlanStepPage(
                new Rota.Application.Common.Packing.LoadingStep(
                    n, n * 2 - 1, n * 2, "Palet", 2, n % 3 == 0 ? 2 : null, "burun tarafı · tam genişlik · zemin"),
                n == 13 ? null : TinyPng()))
            .ToList();

        var pdf = _service.RenderLoadPlan(LoadPlan() with { WorkOrder = workOrder, Steps = steps });

        AssertPdf(pdf);

        var images = System.Text.RegularExpressions.Regex.Matches(
            System.Text.Encoding.Latin1.GetString(pdf), "/Subtype\\s*/Image").Count;
        Assert.That(images, Is.GreaterThanOrEqualTo(2), "açı görüntüsü ve adım görüntüleri");
    }

    [Test]
    public void Load_plan_prints_a_sheet_and_a_label_for_every_pallet()
    {
        var type = Rota.Domain.Packing.PalletStandards.Find("EUR1")!;
        var pallets = Enumerable.Range(1, 5).Select(n => new LoadPlanPalletSheet(
            new Rota.Domain.Packing.PalletLoad(
                n, type, 1_200, 800, 744, 160, 185, 100, n != 2, null, n,
                Enumerable.Range(0, 16).Select(i => new Rota.Domain.Packing.PalletItem(
                    "Koli & <özel>", "SKU-1", null, null, n,
                    i % 4 * 300, i / 4 % 2 * 400, 144 + i / 8 * 300, 300, 400, 300, 10)).ToList()),
            n == 5 ? null : n, n == 1 ? "order_1" : null)).ToList();

        var without = PageCount(_service.RenderLoadPlan(LoadPlan()));
        var pdf = _service.RenderLoadPlan(LoadPlan() with { Pallets = pallets });

        AssertPdf(pdf);
        // 5 föy tek sayfaya sığar; etiketler sayfada ikişer: 3 sayfa.
        Assert.That(PageCount(pdf) - without, Is.GreaterThanOrEqualTo(4));

        static int PageCount(byte[] bytes) => System.Text.RegularExpressions.Regex.Matches(
            System.Text.Encoding.Latin1.GetString(bytes), "/Type\\s*/Page[^s]").Count;
    }

    [Test]
    public void Empty_work_order_is_reported_as_empty()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new LoadPlanWorkOrder().IsEmpty, Is.True);
            Assert.That(new LoadPlanWorkOrder(SealNumber: "TR 1").IsEmpty, Is.False);
        });
    }

    [Test]
    public void Gorselsiz_plan_da_basilabilir()
    {
        // WebGL yoksa görüntü alınamaz; yükleme listesi yine de basılabilmeli.
        AssertPdf(_service.RenderLoadPlan(LoadPlan(views: [])));
    }

    [Test]
    public void Sigmayan_kalem_listede_kalir()
    {
        var rows = new List<LoadPlanRow>
        {
            new(1, "Palet A", "PLT-A", "order_123", 1200, 800, 1400, 420, Placed: true),
            new(2, "Palet D", null, "Kasaya sığmadı", 0, 0, 0, 0, Placed: false),
        };

        // Sığmayan kalem kâğıtta hiç görünmezse depo onu gönderilecek yük sanmaz —
        // aranır, bulunamaz ve sevkiyat eksik çıkar.
        AssertPdf(_service.RenderLoadPlan(LoadPlan(rows: rows, unplaced: 1)));
    }

    [Test]
    public void Aks_limiti_asildiginda_da_basilir()
    {
        AssertPdf(_service.RenderLoadPlan(LoadPlan(axleValid: false)));
    }

    /// <summary>PDF imzası: dosya <c>%PDF-</c> ile başlar.</summary>
    private static void AssertPdf(byte[] bytes)
    {
        Assert.That(bytes, Is.Not.Empty);
        Assert.That(Encoding.ASCII.GetString(bytes, 0, 5), Is.EqualTo("%PDF-"));
    }

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => new(2026, 4, 10, 9, 0, 0, DateTimeKind.Utc);
    }
}

/// <summary>Yükleme türü izin listesi.</summary>
[TestFixture]
public sealed class UploadContentTypeTests
{
    [TestCase("irsaliye.pdf", "application/pdf")]
    [TestCase("POD.JPG", "image/jpeg")]
    [TestCase("ekstre.csv", "text/csv")]
    public void Uzantidan_tur_cozulur(string fileName, string expected) =>
        Assert.That(UploadContentTypes.Resolve(fileName), Is.EqualTo(expected));

    [TestCase("kabuk.sh")]
    [TestCase("sayfa.html")]
    [TestCase("betik.js")]
    [TestCase("uzantisiz")]
    public void Liste_disindaki_uzanti_reddedilir(string fileName) =>
        // html/js kritik: yüklenen dosya uygulamanın alan adı üzerinden sunulursa
        // script çalıştırma yolu açılır.
        Assert.That(UploadContentTypes.Resolve(fileName), Is.Null);

    [Test]
    public void Istemcinin_bildirdigi_tur_dikkate_alinmaz()
    {
        // Dosya adı .pdf ise tür application/pdf'tir; istemci "text/html" dese de.
        Assert.That(UploadContentTypes.Resolve("rapor.pdf"), Is.EqualTo("application/pdf"));
    }
}
