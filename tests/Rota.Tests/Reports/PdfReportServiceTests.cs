using System.Text;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Infrastructure.Reports;

namespace Rota.Tests.Reports;

/// <summary>
/// PDF üretiminin gerçekten çalıştığını doğrular. İçeriği ayrıştırmak yerine geçerli bir
/// PDF çıktığı ve boş/geniş/uzun tabloların çökmediği kontrol edilir — biçim testleri
/// kırılgan olur, üretimin kendisi olmaz.
/// </summary>
[TestFixture]
public sealed class PdfReportServiceTests
{
    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => new(2026, 8, 1, 12, 0, 0, DateTimeKind.Utc);
    }

    private QuestPdfReportService _service = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        // Uygulamada DI kurulumunda ayarlanıyor; testte de açıkça belirtilmeli.
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
    }

    [SetUp]
    public void SetUp() => _service = new QuestPdfReportService(new FixedClock(), new Rota.Tests.TestData.FixedCompanyClock());

    private static PdfTable Table(int rowCount, int columnCount = 4)
    {
        var columns = Enumerable.Range(1, columnCount).Select(i => $"Sütun {i}").ToList();

        var rows = Enumerable.Range(1, rowCount)
            .Select(r => (IReadOnlyList<string?>)Enumerable.Range(1, columnCount)
                .Select(string? (c) => $"Değer {r}-{c}").ToList())
            .ToList();

        return new PdfTable("Sefer Kârlılığı", "01.08.2026 – 31.08.2026", columns, rows);
    }

    private static bool IsPdf(byte[] bytes) =>
        bytes.Length > 4 && Encoding.ASCII.GetString(bytes, 0, 4) == "%PDF";

    /// <summary>
    /// Sağa yaslı sütunlu tablo.
    ///
    /// <para><b>Bulunan hata:</b> başlık hücresine önce metin, sonra hizalama atanıyordu.
    /// QuestPDF tek çocuklu bir kaba ikinci çocuk atanmasını reddediyor ve <b>sayısal sütunu
    /// olan her PDF</b> 500 ile düşüyordu. Gövde satırları doğru sırayla kuruluyordu, bu yüzden
    /// hata yalnız başlıktaydı ve hiçbir test hizalama geçmediği için görünmüyordu.</para>
    /// </summary>
    [Test]
    public void Saga_yasli_sutun_pdfi_bozmuyor()
    {
        var table = Table(5);
        var aligned = new PdfTable(
            table.Title, table.Subtitle, table.Columns, table.Rows,
            // Son iki sütun sayısal: rapor dışa aktarımlarının hepsi bu biçimde çağırıyor.
            Alignments: [false, false, true, true]);

        var bytes = _service.Render(aligned);

        Assert.That(IsPdf(bytes), Is.True, "sağa yaslı sütunla PDF üretilemedi");
    }

    [Test]
    public void Renders_A_Valid_Pdf()
    {
        var bytes = _service.Render(Table(10));

        Assert.Multiple(() =>
        {
            Assert.That(IsPdf(bytes), Is.True, "çıktı PDF imzasıyla başlamıyor");
            Assert.That(bytes, Has.Length.GreaterThan(1000));
        });
    }

    [Test]
    public void Empty_Report_Still_Produces_A_Document()
    {
        // Boş rapor hata değildir: kullanıcı aralıkta kayıt olmadığını görmeli.
        var bytes = _service.Render(Table(0));

        Assert.That(IsPdf(bytes), Is.True);
    }

    [Test]
    public void Wide_Table_Is_Rendered_Without_Throwing()
    {
        // Altı sütunu aşan tablo yatay sayfaya geçer.
        Assert.That(IsPdf(_service.Render(Table(5, columnCount: 11))), Is.True);
    }

    [Test]
    public void Long_Report_Spans_Pages()
    {
        var single = _service.Render(Table(5));
        var many = _service.Render(Table(400));

        Assert.Multiple(() =>
        {
            Assert.That(IsPdf(many), Is.True);
            Assert.That(many, Has.Length.GreaterThan(single.Length), "çok satırlı rapor daha büyük olmalı");
        });
    }

    [Test]
    public void Missing_Cells_Do_Not_Break_The_Row()
    {
        // Eksik hücreli satır gelirse tablo çökmemeli, boş gösterilmeli.
        var table = new PdfTable(
            "Test", null, ["A", "B", "C"],
            [new List<string?> { "1" }, new List<string?> { "1", null, "3" }]);

        Assert.That(IsPdf(_service.Render(table)), Is.True);
    }

    [Test]
    public void Turkish_Characters_Survive_Rendering()
    {
        var table = new PdfTable(
            "Şanlıurfa Güzergâhı", "Ğüçöşı İĞÜÇÖŞI",
            ["Açıklama"], [new List<string?> { "Soğuk zincir ihlali — 3 koli" }]);

        Assert.That(IsPdf(_service.Render(table)), Is.True);
    }

    [Test]
    public void Alignment_Flags_Shorter_Than_Columns_Are_Tolerated()
    {
        var table = new PdfTable(
            "Test", null, ["A", "B", "C"],
            [new List<string?> { "1", "2", "3" }],
            Alignments: [false]);

        Assert.That(IsPdf(_service.Render(table)), Is.True);
    }
}
