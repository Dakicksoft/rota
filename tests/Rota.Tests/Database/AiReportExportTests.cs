using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;
using Rota.Application.Features.Reporting;
using Rota.Application.Features.Reports;
using Rota.Domain.Entities;
using Rota.Infrastructure.Persistence;
using Rota.Infrastructure.Reporting;
using Rota.Infrastructure.Reports;
using Rota.Infrastructure.Services;

namespace Rota.Tests.Database;

/// <summary>
/// Raporun dosyaya dönüşmesi — tariften Excel ve PDF'e kadar.
///
/// <para><b>Neden uçtan uca:</b> dosya, ekrandaki satırların istemciden geri gönderilmesiyle
/// değil tarifin sunucuda yeniden çalıştırılmasıyla üretiliyor. Zincirde sorgu, ölçek dönüşümü
/// (kuruş → TL) ve biçimlendirici var; parçaları ayrı ayrı sınamak, PDF'in sayısal sütunda
/// düştüğü hatayı kaçırmıştı.</para>
/// </summary>
[TestFixture]
public sealed class AiReportExportTests : DatabaseTestBase
{
    private sealed class TestUser : ICurrentUserAccessor
    {
        public ClaimsPrincipal? User { get; } =
            new(new ClaimsIdentity([new Claim(Permissions.ClaimType, Permissions.All)], "test"));

        public Guid? UserId => Guid.Empty;
        public Guid? CompanyId => null;
        public string? UserName => "test";
    }

    private sealed class IstanbulClock : ICompanyClock
    {
        public TimeZoneInfo TimeZone { get; } =
            TimeZoneInfo.CreateCustomTimeZone("Test/TR", TimeSpan.FromHours(3), "Türkiye", "+03");

        public DateTime ToCompanyTime(DateTime utc) =>
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZone);

        public string? Format(DateTime? utc, string format) =>
            utc is { } value ? ToCompanyTime(value).ToString(format) : null;
    }

    /// <summary>Müşteri kırılımlı ciro raporu: para sütunu sağa yaslanır, PDF hatası burada çıkmıştı.</summary>
    private static readonly string Spec = ReportSpecJson.Serialize(new ReportSpec(
        Dataset: "invoices",
        DateField: "issueDate",
        Range: ReportRanges.Last30Days,
        GroupBy: ["customerName"],
        Measures: ["revenue", "invoiceCount"],
        SortBy: "revenue",
        Chart: ReportCharts.Bar));

    [OneTimeSetUp]
    public void EnsureLicense() =>
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

    private async Task SeedAsync()
    {
        await using var db = NewContext();

        var customer = Contact.Create("Zeynep Kaya");
        db.Contacts.Add(customer);
        await db.SaveChangesAsync();

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var invoice = LedgerInvoice.Create(
            number: "FT-2026-0001", issueDate: today.AddDays(-3),
            customerId: customer.Id, customerType: "contact", dueDate: today.AddDays(27));

        db.LedgerInvoices.Add(invoice);
        await db.SaveChangesAsync();

        // Toplamlar kalemlerden hesaplanıyor; tutar 44.500 ₺ (kuruş cinsinden saklanır).
        var item = LedgerInvoiceItem.Create(invoice.Id, "Taşıma bedeli", unitPrice: 4_450_000);
        db.LedgerInvoiceItems.Add(item);
        invoice.Recalculate([item]);

        await db.SaveChangesAsync();
    }

    private ExportAiReportHandler HandlerFor(ApplicationDbContext db)
    {
        var clock = new IstanbulClock();
        var time = new UtcDateTime();

        var engine = new ReportEngine(
            db, new ReportCatalog(), new TestUser(), clock, time, NullLogger<ReportEngine>.Instance);

        return new ExportAiReportHandler(engine, new ExcelService(), new QuestPdfReportService(time, clock), clock, time);
    }

    [Test]
    public async Task Pdf_uretiliyor()
    {
        await SeedAsync();
        await using var db = NewContext();

        var file = await HandlerFor(db).Handle(new ExportAiReportQuery(Spec, ReportFormat.Pdf), default);

        Assert.That(file, Is.Not.Null, "PDF üretilemedi");
        Assert.Multiple(() =>
        {
            Assert.That(Encoding.ASCII.GetString(file!.Content, 0, 4), Is.EqualTo("%PDF"));
            Assert.That(file.FileName, Does.EndWith(".pdf"));
            Assert.That(file.ContentType, Is.EqualTo(ReportFile.PdfContentType));
        });
    }

    [Test]
    public async Task Excel_uretiliyor()
    {
        await SeedAsync();
        await using var db = NewContext();

        var file = await HandlerFor(db).Handle(new ExportAiReportQuery(Spec, ReportFormat.Excel), default);

        Assert.That(file, Is.Not.Null, "Excel üretilemedi");
        Assert.Multiple(() =>
        {
            // xlsx bir zip kabıdır; imzası "PK".
            Assert.That(Encoding.ASCII.GetString(file!.Content, 0, 2), Is.EqualTo("PK"));
            Assert.That(file.FileName, Does.EndWith(".xlsx"));
        });
    }

    [Test]
    public async Task Bozuk_tarif_dosya_uretmez()
    {
        await using var db = NewContext();

        var file = await HandlerFor(db).Handle(new ExportAiReportQuery("{ json değil", ReportFormat.Pdf), default);

        Assert.That(file, Is.Null);
    }
}
