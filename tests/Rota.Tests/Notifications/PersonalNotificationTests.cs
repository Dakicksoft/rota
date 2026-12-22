using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Application.Features.Notifications;
using Rota.Domain.Entities;

namespace Rota.Tests.Notifications;

/// <summary>
/// Rozetin kişiselleşmesi. Bildirim merkezi bir <b>denetim kaydıdır</b> — "müşteriye haber
/// verdik mi" sorusu oradan yanıtlanır, o yüzden şirketin tamamını gösterir. Çandaki rozet
/// ise kişiseldir: bir operatörün bildirimi diğerinin çanında görünmemeli, diğeri tarafından
/// okundu da işaretlenememeli.
/// </summary>
[TestFixture]
public sealed class PersonalNotificationTests
{
    private static readonly Guid Company = Guid.CreateVersion7();
    private static readonly Guid Ayse = Guid.CreateVersion7();
    private static readonly Guid Mehmet = Guid.CreateVersion7();

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => new(2026, 8, 16, 9, 0, 0, DateTimeKind.Utc);
    }

    private sealed class SignedInAs(Guid? userId) : ICurrentUserAccessor
    {
        public ClaimsPrincipal? User => null;
        public Guid? UserId { get; } = userId;
        public Guid? CompanyId => Company;
    }

    private static TestApplicationDbContext NewDb()
    {
        var db = new TestApplicationDbContext(
            new DbContextOptionsBuilder<TestApplicationDbContext>()
                .UseInMemoryDatabase($"notif-{Guid.CreateVersion7()}").Options);

        // İki panel kullanıcısına birer kişisel bildirim, bir de müşteriye giden kayıt.
        Add(db, "Ayşe'ye görev atandı", userId: Ayse);
        Add(db, "Mehmet'e görev atandı", userId: Mehmet);
        Add(db, "Müşteriye fatura vadesi bildirimi", contactId: Guid.CreateVersion7());

        db.SaveChanges();
        return db;
    }

    private static Notification Add(
        TestApplicationDbContext db, string body, Guid? userId = null, Guid? contactId = null)
    {
        var notification = Notification.Create(
            NotificationEvent.Custom, NotificationChannel.InApp,
            (userId ?? contactId)!.Value.ToString(), body, userId: userId, contactId: contactId);

        notification.CompanyId = Company;
        db.Notifications.Add(notification);
        return notification;
    }

    private static Task<Rota.Application.Common.Models.PaginatedResult<NotificationDto>> ListAsync(
        TestApplicationDbContext db, Guid? signedInAs, bool mine) =>
        new GetNotificationsHandler(db, new SignedInAs(signedInAs))
            .Handle(new GetNotificationsQuery(Mine: mine), default).AsTask();

    // ── Listeleme ────────────────────────────────────────────────────────────

    [Test]
    public async Task Mine_ReturnsOnlyTheSignedInUsersNotifications()
    {
        await using var db = NewDb();

        var result = await ListAsync(db, Ayse, mine: true);

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalItems, Is.EqualTo(1));
            Assert.That(result.Items.Single().Body, Does.Contain("Ayşe"));
        });
    }

    [Test]
    public async Task Mine_HidesOtherOperatorsNotifications()
    {
        await using var db = NewDb();

        var result = await ListAsync(db, Mehmet, mine: true);

        Assert.That(result.Items.Select(i => i.Body), Has.None.Contains("Ayşe"));
    }

    [Test]
    public async Task Mine_ExcludesCustomerNotifications()
    {
        // Müşteriye giden kayıtların operatörün rozetinde işi yok; sayacı şişiren buydu.
        await using var db = NewDb();

        var result = await ListAsync(db, Ayse, mine: true);

        Assert.That(result.Items.Select(i => i.Body), Has.None.Contains("Müşteriye"));
    }

    [Test]
    public async Task WithoutMine_TheCentreStillShowsTheWholeCompany()
    {
        await using var db = NewDb();

        var result = await ListAsync(db, Ayse, mine: false);

        Assert.That(result.TotalItems, Is.EqualTo(3), "merkez denetim kaydı olarak kalmalı");
    }

    [Test]
    public async Task Mine_ReturnsNothingWhenTheUserCannotBeResolved()
    {
        // Kimlik çözülemediğinde "hepsi" dönmek, kişisel süzgeci sessizce şirket geneline
        // çevirirdi — kapalı tarafa düşülmeli.
        await using var db = NewDb();

        var result = await ListAsync(db, signedInAs: null, mine: true);

        Assert.That(result.TotalItems, Is.Zero);
    }

    // ── Okundu işaretleme ────────────────────────────────────────────────────

    [Test]
    public async Task MarkRead_LetsTheOwnerMarkTheirOwn()
    {
        await using var db = NewDb();
        var mine = await db.Notifications.FirstAsync(n => n.UserId == Ayse);

        var ok = await MarkAsync(db, mine.Id, Ayse);

        Assert.That(ok, Is.True);
        Assert.That((await db.Notifications.FindAsync(mine.Id))!.ReadAt, Is.Not.Null);
    }

    [Test]
    public async Task MarkRead_RefusesSomeoneElsesNotification()
    {
        // Aksi hâlde bir operatör diğerinin çanını sessize alabilirdi.
        await using var db = NewDb();
        var hers = await db.Notifications.FirstAsync(n => n.UserId == Ayse);

        var ok = await MarkAsync(db, hers.Id, Mehmet);

        Assert.That(ok, Is.False);
        Assert.That((await db.Notifications.FindAsync(hers.Id))!.ReadAt, Is.Null);
    }

    [Test]
    public async Task MarkRead_StillAllowsAnyoneToClearCustomerRecords()
    {
        // Sahibi olmayan kayıt denetim kaydıdır; onu kapatmak kişisel bir hak değil.
        await using var db = NewDb();
        var customerRecord = await db.Notifications.FirstAsync(n => n.ContactId != null);

        var ok = await MarkAsync(db, customerRecord.Id, Mehmet);

        Assert.That(ok, Is.True);
    }

    private static Task<bool> MarkAsync(TestApplicationDbContext db, Guid id, Guid? signedInAs) =>
        new MarkNotificationReadHandler(db, new FixedClock(), new SignedInAs(signedInAs))
            .Handle(new MarkNotificationReadCommand(id), default).AsTask();
}
