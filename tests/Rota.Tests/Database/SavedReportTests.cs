using System.Security.Claims;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;
using Rota.Application.Features.Reporting;
using Rota.Infrastructure.Persistence;
using Rota.Infrastructure.Reporting;
using Rota.Infrastructure.Services;

namespace Rota.Tests.Database;

/// <summary>
/// Kaydedilen raporların yaşam döngüsü.
///
/// <para><b>Sınanan asıl şey:</b> kaydedilen şey soru değil <b>tarif</b>. Rapor yeniden
/// çalıştığında model çağrılmamalı ve aynı tarif aynı sorguyu üretmeli — aksi hâlde panele
/// sabitlenen bir kart her açılışta para harcar ve her seferinde başka bir sayı gösterebilir.</para>
/// </summary>
[TestFixture]
public sealed class SavedReportTests : DatabaseTestBase
{
    private sealed class TestUser(Guid userId, params string[] permissions) : ICurrentUserAccessor
    {
        public ClaimsPrincipal? User { get; } = new(new ClaimsIdentity(
            permissions.Select(p => new Claim(Permissions.ClaimType, p)), "test"));

        public Guid? UserId => userId;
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

    private static readonly Guid Manager = Guid.CreateVersion7();
    private static readonly Guid Colleague = Guid.CreateVersion7();

    private static readonly string SpecJson = ReportSpecJson.Serialize(new ReportSpec(
        Dataset: "stops",
        DateField: "arrivedAt",
        Range: ReportRanges.ThisWeek,
        GroupBy: ["country"],
        Measures: ["stopCount"],
        Chart: ReportCharts.Bar));

    private static ReportEngine EngineFor(ApplicationDbContext db, ICurrentUserAccessor user) =>
        new(db, new ReportCatalog(), user, new IstanbulClock(), new UtcDateTime(),
            NullLogger<ReportEngine>.Instance);

    [Test]
    public async Task Kaydedilen_rapor_tarifiyle_yeniden_calisir()
    {
        var user = new TestUser(Manager, Permissions.All);

        await using (var db = NewContext())
        {
            var saved = await new SaveReportHandler(db, new ReportCatalog(), user).Handle(
                new SaveReportCommand("Haftalık ülke dağılımı", SpecJson, "Bu hafta nereye gittik?"), default);

            Assert.That(saved, Is.Not.Null, "rapor kaydedilemedi");
            Assert.That(saved!.Dataset, Is.EqualTo("stops"));
            Assert.That(saved.Chart, Is.EqualTo("bar"), "grafik türü tarifle birlikte saklanmalı");
        }

        await using (var db = NewContext())
        {
            var reports = await new GetSavedReportsHandler(db, user).Handle(new GetSavedReportsQuery(), default);
            Assert.That(reports, Has.Count.EqualTo(1));

            var result = await new RunSavedReportHandler(db, EngineFor(db, user), user, new UtcDateTime())
                .Handle(new RunSavedReportQuery(reports[0].Id), default);

            Assert.Multiple(() =>
            {
                Assert.That(result.Success, Is.True, result.ErrorMessage);
                Assert.That(result.Title, Is.EqualTo("Haftalık ülke dağılımı"),
                    "sonuç kullanıcının verdiği adı taşımalı");
                Assert.That(result.SafeColumns.Any(c => c.IsMeasure), Is.True);
            });
        }
    }

    [Test]
    public async Task Yetkisi_olmayan_kume_kaydedilemez()
    {
        await using var db = NewContext();

        // Kullanıcının fatura izni yok: rapor listede durup her açılışta hata vermesin diye
        // kaydetme anında reddedilir.
        var user = new TestUser(Manager, Permissions.FleetOpsListOrder);
        var spec = ReportSpecJson.Serialize(new ReportSpec("invoices", Measures: ["revenue"]));

        var saved = await new SaveReportHandler(db, new ReportCatalog(), user).Handle(
            new SaveReportCommand("Ciro", spec), default);

        Assert.That(saved, Is.Null);
    }

    [Test]
    public async Task Bozuk_tarif_kaydedilemez()
    {
        await using var db = NewContext();

        var saved = await new SaveReportHandler(db, new ReportCatalog(), new TestUser(Manager, Permissions.All))
            .Handle(new SaveReportCommand("Bozuk", "{ bu json değil"), default);

        Assert.That(saved, Is.Null);
    }

    [Test]
    public async Task Sabitlenen_rapor_panel_listesinde_gorunur()
    {
        var user = new TestUser(Manager, Permissions.All);
        Guid reportId;

        await using (var db = NewContext())
        {
            reportId = (await new SaveReportHandler(db, new ReportCatalog(), user)
                .Handle(new SaveReportCommand("Sabit rapor", SpecJson), default))!.Id;
        }

        await using (var db = NewContext())
        {
            Assert.That(
                await new PinSavedReportHandler(db, user).Handle(new PinSavedReportCommand(reportId, true), default),
                Is.True);
        }

        await using (var db = NewContext())
        {
            var pinned = await new GetSavedReportsHandler(db, user)
                .Handle(new GetSavedReportsQuery(PinnedOnly: true), default);

            Assert.That(pinned, Has.Count.EqualTo(1));
            Assert.That(pinned[0].IsPinned, Is.True);
        }
    }

    [Test]
    public async Task Paylasilmayan_rapor_baskasina_gorunmez()
    {
        var owner = new TestUser(Manager, Permissions.All);
        var other = new TestUser(Colleague, Permissions.All);

        await using (var db = NewContext())
        {
            var handler = new SaveReportHandler(db, new ReportCatalog(), owner);
            await handler.Handle(new SaveReportCommand("Kişisel", SpecJson), default);
            await handler.Handle(new SaveReportCommand("Paylaşılan", SpecJson, IsShared: true), default);
        }

        await using (var db = NewContext())
        {
            var visible = await new GetSavedReportsHandler(db, other).Handle(new GetSavedReportsQuery(), default);

            Assert.Multiple(() =>
            {
                Assert.That(visible.Select(r => r.Title), Is.EquivalentTo(new[] { "Paylaşılan" }));
                Assert.That(visible[0].IsOwner, Is.False, "başkasının raporu düzenlenebilir görünmemeli");
            });
        }
    }

    [Test]
    public async Task Baskasinin_raporu_silinemez()
    {
        var owner = new TestUser(Manager, Permissions.All);
        var other = new TestUser(Colleague, Permissions.All);
        Guid reportId;

        await using (var db = NewContext())
        {
            reportId = (await new SaveReportHandler(db, new ReportCatalog(), owner)
                .Handle(new SaveReportCommand("Paylaşılan", SpecJson, IsShared: true), default))!.Id;
        }

        await using (var db = NewContext())
        {
            // Paylaşmak okuma hakkı verir, değiştirme hakkı değil: aksi hâlde bir başkası
            // paylaşanın panelindeki kartı habersiz kaldırabilirdi.
            Assert.That(
                await new DeleteSavedReportHandler(db, other).Handle(new DeleteSavedReportCommand(reportId), default),
                Is.False);
        }
    }

    [Test]
    public void Tarif_gidip_geldiginde_bozulmaz()
    {
        var spec = ReportSpecJson.Deserialize(SpecJson);

        Assert.That(spec, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(spec!.Dataset, Is.EqualTo("stops"));
            Assert.That(spec.Range, Is.EqualTo(ReportRanges.ThisWeek));
            Assert.That(spec.GroupBy, Is.EquivalentTo(new[] { "country" }));
            Assert.That(spec.Measures, Is.EquivalentTo(new[] { "stopCount" }));
        });
    }
}
