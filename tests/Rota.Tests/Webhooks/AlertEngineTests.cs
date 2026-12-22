using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Infrastructure.Alerts;

namespace Rota.Tests.Webhooks;

/// <summary>
/// Uyarı motorunun uçtan uca davranışı: algılama, bekleme süresi (cooldown), koşul
/// geçince kendiliğinden kapanma ve tetiklenince webhook yayınlama.
/// </summary>
[TestFixture]
public sealed class AlertEngineTests
{
    private static readonly Guid CompanyId = Guid.CreateVersion7();

    private sealed class MutableClock : IDateTime
    {
        public DateTime Now { get; set; } = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    }

    private sealed class RecordingWebhookPublisher : IWebhookPublisher
    {
        public List<(Guid CompanyId, string Event)> Published { get; } = new();

        public Task<WebhookPublishResult> PublishAsync(
            Guid companyId, string eventName, object payload, CancellationToken ct = default)
        {
            Published.Add((companyId, eventName));
            return Task.FromResult(new WebhookPublishResult(1, 1, 0));
        }

        public Task<WebhookPublishResult> RetryDueAsync(int limit = 100, CancellationToken ct = default) =>
            Task.FromResult(WebhookPublishResult.None);

        public Task<WebhookPublishResult> PingAsync(Guid endpointId, CancellationToken ct = default) =>
            Task.FromResult(WebhookPublishResult.None);
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public List<(Guid OrderId, NotificationEvent Event)> Sent { get; } = new();

        /// <summary>Panel kullanıcılarına yazılan uygulama içi bildirimler.</summary>
        public List<(Guid CompanyId, Guid[] UserIds, NotificationEvent Event, string Body)> ToUsers { get; } = new();

        public Task<int> NotifyUsersAsync(
            Guid companyId, IReadOnlyCollection<Guid> userIds, NotificationEvent notificationEvent,
            string body, string? subject = null, Guid? sourceId = null, string? sourceType = null,
            CancellationToken ct = default)
        {
            ToUsers.Add((companyId, userIds.ToArray(), notificationEvent, body));
            return Task.FromResult(userIds.Count);
        }

        public Task<NotificationResult> NotifyAsync(
            NotificationEvent notificationEvent, NotificationRecipient recipient,
            IReadOnlyDictionary<string, string?> values, Guid? sourceId = null,
            string? sourceType = null, CancellationToken ct = default) =>
            Task.FromResult(new NotificationResult(0, 0, 0, []));

        public Task<NotificationResult> NotifyOrderAsync(
            Guid orderId, NotificationEvent notificationEvent, CancellationToken ct = default)
        {
            Sent.Add((orderId, notificationEvent));
            return Task.FromResult(new NotificationResult(1, 0, 0, []));
        }

        public Task<NotificationResult> RetryPendingAsync(int limit = 50, CancellationToken ct = default) =>
            Task.FromResult(new NotificationResult(0, 0, 0, []));
    }

    private TestApplicationDbContext _db = null!;
    private MutableClock _clock = null!;
    private RecordingWebhookPublisher _webhooks = null!;
    private RecordingNotificationService _notifications = null!;
    private AlertEngine _engine = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _clock = new MutableClock();
        _webhooks = new RecordingWebhookPublisher();
        _notifications = new RecordingNotificationService();
        _engine = new AlertEngine(
            _db, _notifications, _webhooks, _clock, NullLogger<AlertEngine>.Instance);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<AlertRule> AddRuleAsync(
        AlertType type, int thresholdMinutes = 30, int cooldownMinutes = 60,
        bool notify = true, bool webhook = true)
    {
        var rule = AlertRule.Create(
            type, AlertRule.DefaultName(type), thresholdMinutes,
            AlertSeverity.Warning, cooldownMinutes, notify, webhook);

        rule.CompanyId = CompanyId;
        _db.AlertRules.Add(rule);
        await _db.SaveChangesAsync();
        return rule;
    }

    /// <summary>Randevusu geçmiş, varılmamış durağı olan bir sipariş kurar.</summary>
    private async Task<Order> AddLateOrderAsync(int minutesLate)
    {
        var payloadId = Guid.CreateVersion7();

        var order = Order.Create(payloadId);
        order.CompanyId = CompanyId;

        var waypoint = Waypoint.Create(
            payloadId, Guid.CreateVersion7(), 1, "dropoff",
            timeWindowEnd: _clock.Now.AddMinutes(-minutesLate));
        waypoint.CompanyId = CompanyId;

        _db.Orders.Add(order);
        _db.Waypoints.Add(waypoint);
        await _db.SaveChangesAsync();
        return order;
    }

    /// <summary>Şirkete belirtilen rolde bir kullanıcı ekler; kimliğini döner.</summary>
    private async Task<Guid> AddUserAsync(string role)
    {
        var userId = Guid.CreateVersion7();
        _db.CompanyUsers.Add(CompanyUser.Create(userId, CompanyId, role));
        await _db.SaveChangesAsync();
        return userId;
    }

    // ── Operasyona bildirim ─────────────────────────────────────────────────────

    [Test]
    public async Task Incident_NotifiesUsersWhoCanSeeAlerts()
    {
        // Uyarı listesine bakmayan operatör gecikmeyi müşteri arayınca öğreniyordu; olay
        // artık panelin çanına da düşmeli.
        var dispatcher = await AddUserAsync(SystemRoles.Dispatcher);
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30);
        await AddLateOrderAsync(minutesLate: 90);

        await _engine.EvaluateCompanyAsync(CompanyId);

        var announced = _notifications.ToUsers.Single();
        Assert.Multiple(() =>
        {
            Assert.That(announced.CompanyId, Is.EqualTo(CompanyId));
            Assert.That(announced.UserIds, Does.Contain(dispatcher));
            Assert.That(announced.Event, Is.EqualTo(NotificationEvent.DelayNotice));
        });
    }

    [Test]
    public async Task Incident_SkipsUsersWithoutAlertAccess()
    {
        // Sürücünün panelde uyarı görme izni yok; rozetine iç operasyon uyarısı düşmemeli.
        var driver = await AddUserAsync(SystemRoles.Driver);
        var dispatcher = await AddUserAsync(SystemRoles.Dispatcher);
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30);
        await AddLateOrderAsync(minutesLate: 90);

        await _engine.EvaluateCompanyAsync(CompanyId);

        var recipients = _notifications.ToUsers.Single().UserIds;
        Assert.That(recipients, Does.Contain(dispatcher).And.Not.Contains(driver));
    }

    [Test]
    public async Task Incident_IsAnnouncedOncePerCooldown()
    {
        // Motor 5 dakikada bir çalışıyor; aynı gecikme her turda çana düşseydi rozet
        // dakikalar içinde anlamsızlaşırdı. Bekleme süresi olayda uygulanıyor.
        await AddUserAsync(SystemRoles.Dispatcher);
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30, cooldownMinutes: 60);
        await AddLateOrderAsync(minutesLate: 90);

        await _engine.EvaluateCompanyAsync(CompanyId);
        _clock.Now = _clock.Now.AddMinutes(5);
        await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.That(_notifications.ToUsers, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Incident_IsNotAnnouncedWhenTheRuleHasNotificationsOff()
    {
        await AddUserAsync(SystemRoles.Dispatcher);
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30, notify: false);
        await AddLateOrderAsync(minutesLate: 90);

        await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.That(_notifications.ToUsers, Is.Empty);
    }

    // ── Geciken teslimat ────────────────────────────────────────────────────────

    [Test]
    public async Task Late_Delivery_Opens_An_Incident()
    {
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30);
        var order = await AddLateOrderAsync(minutesLate: 90);

        var result = await _engine.EvaluateCompanyAsync(CompanyId);
        var incident = await _db.AlertIncidents.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.IncidentsCreated, Is.EqualTo(1));
            Assert.That(incident.SubjectId, Is.EqualTo(order.Id));
            Assert.That(incident.SubjectType, Is.EqualTo("order"));
            Assert.That(incident.OverdueMinutes, Is.EqualTo(90));
            Assert.That(incident.Status, Is.EqualTo(AlertIncidentStatus.Open));
            Assert.That(incident.CompanyId, Is.EqualTo(CompanyId));
        });
    }

    [Test]
    public async Task Delay_Within_Threshold_Is_Not_An_Incident()
    {
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30);
        await AddLateOrderAsync(minutesLate: 10);

        var result = await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.That(result.IncidentsCreated, Is.Zero);
    }

    [Test]
    public async Task Completed_Order_Is_Never_Late()
    {
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30);
        var order = await AddLateOrderAsync(minutesLate: 300);

        order.Complete();
        await _db.SaveChangesAsync();

        var result = await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.That(result.IncidentsCreated, Is.Zero);
    }

    [Test]
    public async Task Arrived_Waypoint_Does_Not_Trigger()
    {
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30);
        await AddLateOrderAsync(minutesLate: 300);

        var waypoint = await _db.Waypoints.SingleAsync();
        waypoint.MarkArrived(_clock.Now.AddMinutes(-200));
        await _db.SaveChangesAsync();

        var result = await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.That(result.IncidentsCreated, Is.Zero);
    }

    // ── Bekleme süresi ve kendiliğinden kapanma ────────────────────────────────

    [Test]
    public async Task Second_Pass_Within_Cooldown_Is_Suppressed()
    {
        // Motor dakikalar arayla çalışır; aynı gecikme her turda yeni uyarı üretirse
        // liste okunamaz hâle gelir.
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30, cooldownMinutes: 120);
        await AddLateOrderAsync(minutesLate: 90);

        await _engine.EvaluateCompanyAsync(CompanyId);
        _clock.Now = _clock.Now.AddMinutes(10);
        var second = await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.Multiple(() =>
        {
            Assert.That(second.IncidentsCreated, Is.Zero);
            Assert.That(second.Suppressed, Is.EqualTo(1));
            Assert.That(_db.AlertIncidents.Count(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Cooldown_Expiry_Allows_A_New_Incident()
    {
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30, cooldownMinutes: 60);
        await AddLateOrderAsync(minutesLate: 90);

        await _engine.EvaluateCompanyAsync(CompanyId);
        _clock.Now = _clock.Now.AddMinutes(90);
        var second = await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.That(second.IncidentsCreated, Is.EqualTo(1));
    }

    [Test]
    public async Task Incident_Closes_When_The_Condition_Goes_Away()
    {
        // Teslimat sonunda yapıldıysa uyarı listede kalmamalı; yoksa liste eski
        // sorunlarla dolar ve güvenilirliğini yitirir.
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30);
        var order = await AddLateOrderAsync(minutesLate: 90);

        await _engine.EvaluateCompanyAsync(CompanyId);

        order.Complete();
        await _db.SaveChangesAsync();
        _clock.Now = _clock.Now.AddMinutes(5);

        var second = await _engine.EvaluateCompanyAsync(CompanyId);
        var incident = await _db.AlertIncidents.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(second.AutoResolved, Is.EqualTo(1));
            Assert.That(incident.Status, Is.EqualTo(AlertIncidentStatus.Resolved));
            Assert.That(incident.ResolvedAt, Is.EqualTo(_clock.Now));
        });
    }

    [Test]
    public async Task Inactive_Rule_Is_Skipped()
    {
        var rule = await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30);
        rule.SetActive(false);
        await _db.SaveChangesAsync();

        await AddLateOrderAsync(minutesLate: 300);
        var result = await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.That(result.IncidentsCreated, Is.Zero);
    }

    [Test]
    public async Task Other_Companies_Are_Not_Evaluated()
    {
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30);

        var otherPayload = Guid.CreateVersion7();
        var otherOrder = Order.Create(otherPayload);
        otherOrder.CompanyId = Guid.CreateVersion7();

        var otherWaypoint = Waypoint.Create(
            otherPayload, Guid.CreateVersion7(), 1, "dropoff",
            timeWindowEnd: _clock.Now.AddHours(-5));
        otherWaypoint.CompanyId = otherOrder.CompanyId;

        _db.Orders.Add(otherOrder);
        _db.Waypoints.Add(otherWaypoint);
        await _db.SaveChangesAsync();

        var result = await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.That(result.IncidentsCreated, Is.Zero, "başka kiracının siparişi uyarı üretti");
    }

    // ── Duyuru ──────────────────────────────────────────────────────────────────

    [Test]
    public async Task Triggering_Publishes_A_Webhook_And_Notifies_The_Customer()
    {
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30);
        var order = await AddLateOrderAsync(minutesLate: 90);

        await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.Multiple(() =>
        {
            Assert.That(_webhooks.Published, Has.Count.EqualTo(1));
            Assert.That(_webhooks.Published[0].Event, Is.EqualTo(WebhookEvents.AlertTriggered));
            Assert.That(_webhooks.Published[0].CompanyId, Is.EqualTo(CompanyId));
            Assert.That(_notifications.Sent, Has.Count.EqualTo(1));
            Assert.That(_notifications.Sent[0], Is.EqualTo((order.Id, NotificationEvent.DelayNotice)));
        });
    }

    [Test]
    public async Task Disabled_Channels_Are_Honoured()
    {
        await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 30, notify: false, webhook: false);
        await AddLateOrderAsync(minutesLate: 90);

        var result = await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.Multiple(() =>
        {
            Assert.That(result.IncidentsCreated, Is.EqualTo(1), "kayıt yine oluşmalı");
            Assert.That(_webhooks.Published, Is.Empty);
            Assert.That(_notifications.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task Internal_Alerts_Do_Not_Message_The_Customer()
    {
        // Bakım hatırlatması iç operasyona aittir; müşteriye SMS atmak yanlış olur.
        await AddRuleAsync(AlertType.MaintenanceDue, thresholdMinutes: 0);

        var maintenance = Maintenance.Create(
            Guid.CreateVersion7(), "Fren balatası", scheduledAt: _clock.Now.AddDays(-2));
        maintenance.CompanyId = CompanyId;
        _db.Maintenances.Add(maintenance);
        await _db.SaveChangesAsync();

        var result = await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.Multiple(() =>
        {
            Assert.That(result.IncidentsCreated, Is.EqualTo(1));
            Assert.That(_notifications.Sent, Is.Empty);
            Assert.That(_webhooks.Published, Has.Count.EqualTo(1));
        });
    }

    // ── Diğer algılayıcılar ─────────────────────────────────────────────────────

    [Test]
    public async Task Unassigned_Order_Triggers_After_Threshold()
    {
        await AddRuleAsync(AlertType.OrderUnassigned, thresholdMinutes: 120);

        var order = Order.Create(Guid.CreateVersion7());
        order.CompanyId = CompanyId;
        order.Created = _clock.Now.AddHours(-3);
        _db.Orders.Add(order);
        await _db.SaveChangesAsync();

        var result = await _engine.EvaluateCompanyAsync(CompanyId);
        var incident = await _db.AlertIncidents.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.IncidentsCreated, Is.EqualTo(1));
            Assert.That(incident.Message, Does.Contain("atanmadı"));
        });
    }

    [Test]
    public async Task Assigned_Order_Does_Not_Trigger_Unassigned_Rule()
    {
        await AddRuleAsync(AlertType.OrderUnassigned, thresholdMinutes: 120);

        var order = Order.Create(Guid.CreateVersion7());
        order.CompanyId = CompanyId;
        order.Created = _clock.Now.AddHours(-3);
        order.Assign(Guid.CreateVersion7(), null);
        _db.Orders.Add(order);
        await _db.SaveChangesAsync();

        var result = await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.That(result.IncidentsCreated, Is.Zero);
    }

    [Test]
    public async Task Driver_On_Duty_Without_Position_Triggers()
    {
        await AddRuleAsync(AlertType.DriverOffline, thresholdMinutes: 30);

        var driver = Driver.Create("Mehmet Kaya");
        driver.CompanyId = CompanyId;
        driver.AssignToJob(Guid.CreateVersion7());
        driver.UpdateLocation(29.0, 41.0, _clock.Now.AddHours(-2));
        _db.Drivers.Add(driver);

        // Görevde olmayan sürücü sessiz kalabilir — uyarı üretmemeli.
        var idle = Driver.Create("Boşta Sürücü");
        idle.CompanyId = CompanyId;
        idle.UpdateLocation(29.0, 41.0, _clock.Now.AddDays(-3));
        _db.Drivers.Add(idle);

        await _db.SaveChangesAsync();

        var result = await _engine.EvaluateCompanyAsync(CompanyId);
        var incident = await _db.AlertIncidents.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.IncidentsCreated, Is.EqualTo(1));
            Assert.That(incident.SubjectId, Is.EqualTo(driver.Id));
            Assert.That(incident.SubjectType, Is.EqualTo("driver"));
        });
    }

    [Test]
    public async Task Overdue_Invoice_Triggers_With_Balance()
    {
        await AddRuleAsync(AlertType.InvoiceOverdue, thresholdMinutes: 0);

        var invoice = LedgerInvoice.Create(
            "FTR-2026-001", DateOnly.FromDateTime(_clock.Now.AddDays(-40)),
            dueDate: DateOnly.FromDateTime(_clock.Now.AddDays(-10)));
        invoice.CompanyId = CompanyId;
        invoice.Recalculate([LedgerInvoiceItem.Create(invoice.Id, "Nakliye", 100_00)]);
        invoice.MarkSent(_clock.Now.AddDays(-39));

        _db.LedgerInvoices.Add(invoice);
        await _db.SaveChangesAsync();

        var result = await _engine.EvaluateCompanyAsync(CompanyId);
        var incident = await _db.AlertIncidents.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.IncidentsCreated, Is.EqualTo(1));
            Assert.That(incident.SubjectLabel, Is.EqualTo("FTR-2026-001"));
            Assert.That(incident.Message, Does.Contain("10 gün"));
        });
    }

    [Test]
    public async Task Cancelled_Invoice_Is_Not_Overdue()
    {
        await AddRuleAsync(AlertType.InvoiceOverdue, thresholdMinutes: 0);

        var invoice = LedgerInvoice.Create(
            "FTR-2026-002", DateOnly.FromDateTime(_clock.Now.AddDays(-40)),
            dueDate: DateOnly.FromDateTime(_clock.Now.AddDays(-10)));
        invoice.CompanyId = CompanyId;
        invoice.Recalculate([LedgerInvoiceItem.Create(invoice.Id, "Nakliye", 100_00)]);
        invoice.Cancel();

        _db.LedgerInvoices.Add(invoice);
        await _db.SaveChangesAsync();

        var result = await _engine.EvaluateCompanyAsync(CompanyId);

        Assert.That(result.IncidentsCreated, Is.Zero);
    }

    // ── Varsayılan kurallar ─────────────────────────────────────────────────────

    [Test]
    public async Task Default_Rules_Cover_Every_Type_And_Are_Idempotent()
    {
        var added = await _engine.EnsureDefaultRulesAsync(CompanyId);
        var again = await _engine.EnsureDefaultRulesAsync(CompanyId);

        var types = await _db.AlertRules.Select(r => r.Type).ToListAsync();

        Assert.Multiple(() =>
        {
            Assert.That(added, Is.EqualTo(Enum.GetValues<AlertType>().Length));
            Assert.That(again, Is.Zero, "ikinci çağrı kural çoğaltmamalı");
            Assert.That(types, Is.EquivalentTo(Enum.GetValues<AlertType>()));
        });
    }

    [Test]
    public async Task Existing_Rule_Is_Not_Overwritten_By_Defaults()
    {
        var rule = await AddRuleAsync(AlertType.OrderDelayed, thresholdMinutes: 5);
        await _engine.EnsureDefaultRulesAsync(CompanyId);

        var reloaded = await _db.AlertRules.SingleAsync(r => r.Id == rule.Id);

        Assert.That(reloaded.ThresholdMinutes, Is.EqualTo(5), "elle girilen eşik ezildi");
    }
}

[TestFixture]
public sealed class AlertRuleAndIncidentTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Every_Alert_Type_Has_A_Default_Name()
    {
        foreach (var type in Enum.GetValues<AlertType>())
            Assert.That(AlertRule.DefaultName(type), Is.Not.EqualTo(type.ToString()),
                $"{type} için Türkçe ad tanımlanmamış");
    }

    [Test]
    public void Driver_Offline_Defaults_To_Critical()
    {
        // Görevdeki sürücüden ses kesilmesi, bakım hatırlatmasıyla aynı aciliyette değildir.
        var (_, severity, _) = AlertRule.Defaults(AlertType.DriverOffline);
        var (_, maintenanceSeverity, _) = AlertRule.Defaults(AlertType.MaintenanceDue);

        Assert.Multiple(() =>
        {
            Assert.That(severity, Is.EqualTo(AlertSeverity.Critical));
            Assert.That(maintenanceSeverity, Is.EqualTo(AlertSeverity.Info));
        });
    }

    [Test]
    public void Daily_Reminders_Use_A_Long_Cooldown()
    {
        foreach (var type in new[] { AlertType.MaintenanceDue, AlertType.InvoiceOverdue })
        {
            var (_, _, cooldown) = AlertRule.Defaults(type);
            Assert.That(cooldown, Is.EqualTo(1440), $"{type} günde birden sık hatırlatıyor");
        }
    }

    [Test]
    public void Create_Rejects_Negative_Threshold()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AlertRule.Create(AlertType.OrderDelayed, "Test", -1));
    }

    [Test]
    public void Acknowledge_Then_Resolve_Follows_The_Lifecycle()
    {
        var rule = AlertRule.Create(AlertType.OrderDelayed, "Gecikme", 30);
        var incident = AlertIncident.Create(rule, "Sipariş gecikti", Now);
        var userId = Guid.CreateVersion7();

        incident.Acknowledge(Now.AddMinutes(5), userId);
        incident.Resolve(Now.AddMinutes(20), "Teslim edildi");

        Assert.Multiple(() =>
        {
            Assert.That(incident.Status, Is.EqualTo(AlertIncidentStatus.Resolved));
            Assert.That(incident.AcknowledgedBy, Is.EqualTo(userId));
            Assert.That(incident.ResolutionNote, Is.EqualTo("Teslim edildi"));
            Assert.That(incident.IsOpen, Is.False);
        });
    }

    [Test]
    public void Acknowledging_A_Resolved_Incident_Does_Nothing()
    {
        var rule = AlertRule.Create(AlertType.OrderDelayed, "Gecikme", 30);
        var incident = AlertIncident.Create(rule, "Sipariş gecikti", Now);

        incident.Resolve(Now.AddMinutes(10));
        incident.Acknowledge(Now.AddMinutes(20), Guid.CreateVersion7());

        Assert.Multiple(() =>
        {
            Assert.That(incident.Status, Is.EqualTo(AlertIncidentStatus.Resolved));
            Assert.That(incident.AcknowledgedAt, Is.Null);
        });
    }

    [Test]
    public void Incident_Inherits_Type_And_Severity_From_Its_Rule()
    {
        var rule = AlertRule.Create(
            AlertType.DriverOffline, "Sürücü sessiz", 30, AlertSeverity.Critical);

        var incident = AlertIncident.Create(rule, "Sürücü konum göndermedi", Now);

        Assert.Multiple(() =>
        {
            Assert.That(incident.Type, Is.EqualTo(AlertType.DriverOffline));
            Assert.That(incident.Severity, Is.EqualTo(AlertSeverity.Critical));
            Assert.That(incident.RuleId, Is.EqualTo(rule.Id));
            Assert.That(incident.PublicId, Does.StartWith("ainc"));
        });
    }
}
