using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Issues;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Arıza düzenleme ve silme.
///
/// <para>Arızaya hiçbir kayıt referans vermiyor, dolayısıyla silmede geçmiş koruması
/// gerekmiyor — yanlış bildirilen arızayı temizlemek sık bir ihtiyaç.</para>
///
/// <para>Düzenlemede korunan şey <b>durum</b>: çözülmüş bir arızanın başlığını düzeltmek
/// onu yeniden açmamalı. Durumu ayrı bir uç yürütüyor, testler ikisinin karışmadığını
/// gösteriyor.</para>
/// </summary>
[TestFixture]
public sealed class IssueEditingTests : DatabaseTestBase
{
    private async Task<Issue> SeedResolvedIssueAsync()
    {
        await using var db = NewContext();

        var issue = Issue.Create("Ön fren balatası aşınmış", "vehicle", "mechanical", "high");
        issue.Resolve(new DateTime(2026, 4, 10, 9, 0, 0, DateTimeKind.Utc));

        db.Issues.Add(issue);
        await db.SaveChangesAsync();
        return issue;
    }

    [Test]
    public async Task Duzenleme_cozulmus_arizayi_yeniden_acmiyor()
    {
        var issue = await SeedResolvedIssueAsync();

        await using (var db = NewContext())
        {
            var ok = await new UpdateIssueHandler(db).Handle(
                new UpdateIssueCommand(
                    issue.Id, "Ön fren balatası aşınmış (sağ ön)", "vehicle", "mechanical",
                    "critical", "Servis raporu eklendi.", null, null),
                default);

            Assert.That(ok, Is.True);
        }

        await using var check = NewContext();
        var after = await check.Issues.SingleAsync(i => i.Id == issue.Id);

        Assert.Multiple(() =>
        {
            Assert.That(after.Title, Is.EqualTo("Ön fren balatası aşınmış (sağ ön)"));
            Assert.That(after.Priority, Is.EqualTo("critical"));
            Assert.That(after.Report, Is.EqualTo("Servis raporu eklendi."));

            // Asıl mesele: kapanmış arıza kapalı kalmalı.
            Assert.That(after.Status, Is.EqualTo("resolved"));
            Assert.That(after.ResolvedAt, Is.Not.Null);
        });
    }

    [Test]
    public async Task Oncelik_bos_gelirse_mevcut_deger_korunur()
    {
        var issue = await SeedResolvedIssueAsync();

        await using (var db = NewContext())
        {
            // Form önceliği göndermezse eskisi kalmalı; "medium"a düşmek sessiz bir
            // önem kaybı olurdu.
            await new UpdateIssueHandler(db).Handle(
                new UpdateIssueCommand(issue.Id, "Yeni başlık", null, null, null, null, null, null), default);
        }

        await using var check = NewContext();
        Assert.That((await check.Issues.SingleAsync(i => i.Id == issue.Id)).Priority, Is.EqualTo("high"));
    }

    [Test]
    public async Task Ariza_silinebiliyor()
    {
        var issue = await SeedResolvedIssueAsync();

        await using var db = NewContext();
        var ok = await new DeleteIssueHandler(db).Handle(new DeleteIssueCommand(issue.Id), default);

        Assert.That(ok, Is.True);

        await using var check = NewContext();
        Assert.That(await check.Issues.AnyAsync(i => i.Id == issue.Id), Is.False);
    }

    [Test]
    public async Task Cozme_durumu_ve_zamani_yaziyor()
    {
        Guid issueId;
        await using (var seed = NewContext())
        {
            var issue = Issue.Create("Lastik patladı", "vehicle", "tyre", "critical");
            seed.Issues.Add(issue);
            await seed.SaveChangesAsync();
            issueId = issue.Id;
        }

        await using (var db = NewContext())
        {
            await new UpdateIssueStatusHandler(db, new FixedClock()).Handle(
                new UpdateIssueStatusCommand(issueId, "resolved"), default);
        }

        await using var check = NewContext();
        var after = await check.Issues.SingleAsync(i => i.Id == issueId);

        Assert.Multiple(() =>
        {
            Assert.That(after.Status, Is.EqualTo("resolved"));
            Assert.That(after.ResolvedAt, Is.Not.Null);
        });
    }

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => new(2026, 4, 12, 8, 0, 0, DateTimeKind.Utc);
    }
}
