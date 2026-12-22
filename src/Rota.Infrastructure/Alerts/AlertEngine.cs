using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Alerts;

/// <summary>Bir kuralın yakaladığı tek durum — henüz olay kaydına dönüşmemiş aday.</summary>
internal sealed record AlertCandidate(
    Guid? SubjectId, string SubjectType, string? SubjectLabel, string Message, int? OverdueMinutes);

/// <summary>
/// Uyarı motoru. Aktif kuralları sırayla değerlendirir; eşiği aşan her kayıt için olay
/// açar, koşulu geçen açık olayları kapatır.
///
/// <para><b>Bekleme süresi (cooldown) neden şart:</b> motor dakikada bir çalışır. Aynı
/// geciken sipariş her turda yeni uyarı üretseydi liste birkaç saatte yüzlerce satıra
/// çıkar ve operasyon ekibi bakmayı bırakırdı.</para>
/// </summary>
public sealed class AlertEngine(
    IApplicationDbContext db,
    INotificationService notifications,
    IWebhookPublisher webhooks,
    IDateTime dateTime,
    ILogger<AlertEngine> logger) : IAlertEngine
{
    public async Task<AlertEvaluationResult> EvaluateAllAsync(CancellationToken ct = default)
    {
        // Arka plan bağlamında kiracı filtresi devre dışı; şirketleri açıkça dolaşırız.
        var companyIds = await db.Companies.AsNoTracking().Select(c => c.Id).ToListAsync(ct);

        int rules = 0, created = 0, suppressed = 0, resolved = 0;
        var notes = new List<string>();

        foreach (var companyId in companyIds)
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                var result = await EvaluateCompanyAsync(companyId, ct);
                rules += result.RulesEvaluated;
                created += result.IncidentsCreated;
                suppressed += result.Suppressed;
                resolved += result.AutoResolved;
                notes.AddRange(result.Notes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Bir şirketin verisi bozuksa diğerlerinin uyarıları da durmamalı.
                logger.LogError(ex, "Uyarı değerlendirmesi başarısız ({CompanyId})", companyId);
                notes.Add($"{companyId}: {ex.Message}");
            }
        }

        return new AlertEvaluationResult(rules, created, suppressed, resolved, notes);
    }

    public async Task<AlertEvaluationResult> EvaluateCompanyAsync(
        Guid companyId, CancellationToken ct = default)
    {
        var now = dateTime.Now;

        var rules = await db.AlertRules
            .Where(r => r.CompanyId == companyId && r.IsActive)
            .ToListAsync(ct);

        if (rules.Count == 0) return AlertEvaluationResult.None;

        int created = 0, suppressed = 0, resolved = 0;
        var notes = new List<string>();

        foreach (var rule in rules)
        {
            if (ct.IsCancellationRequested) break;

            List<AlertCandidate> candidates;
            try
            {
                candidates = await DetectAsync(rule, companyId, now, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Kural değerlendirilemedi ({Rule})", rule.PublicId);
                notes.Add($"{rule.Name}: {ex.Message}");
                continue;
            }

            var open = await db.AlertIncidents
                .Where(i => i.CompanyId == companyId && i.RuleId == rule.Id
                            && i.Status != AlertIncidentStatus.Resolved)
                .ToListAsync(ct);

            // Son uyarı zamanı konu bazında: bekleme süresi kapalı olaylar için de geçerli,
            // yoksa kapatılan uyarı bir sonraki turda hemen geri gelir.
            var cooldownStart = now.AddMinutes(-rule.CooldownMinutes);
            var recentSubjects = await db.AlertIncidents
                .Where(i => i.CompanyId == companyId && i.RuleId == rule.Id
                            && i.TriggeredAt >= cooldownStart)
                .Select(i => i.SubjectId)
                .ToListAsync(ct);

            var recent = recentSubjects.Where(s => s is not null).Select(s => s!.Value).ToHashSet();

            foreach (var candidate in candidates)
            {
                if (candidate.SubjectId is { } subjectId && recent.Contains(subjectId))
                {
                    suppressed++;
                    continue;
                }

                var incident = AlertIncident.Create(
                    rule, candidate.Message, now, candidate.SubjectId, candidate.SubjectType,
                    candidate.SubjectLabel, candidate.OverdueMinutes);

                incident.CompanyId = companyId;
                db.AlertIncidents.Add(incident);
                created++;

                await AnnounceAsync(rule, incident, companyId, ct);
            }

            // Koşulu geçmiş açık olayları kapat: teslimat sonunda yapıldıysa uyarı listede
            // kalmamalı, yoksa liste eski sorunlarla dolar ve güvenilirliğini yitirir.
            var activeSubjects = candidates
                .Where(c => c.SubjectId is not null)
                .Select(c => c.SubjectId!.Value)
                .ToHashSet();

            foreach (var incident in open)
            {
                if (incident.SubjectId is { } id && !activeSubjects.Contains(id))
                {
                    incident.Resolve(now, "Koşul ortadan kalktı.");
                    resolved++;
                }
            }

            rule.MarkEvaluated(now);
        }

        await db.SaveChangesAsync(ct);
        return new AlertEvaluationResult(rules.Count, created, suppressed, resolved, notes);
    }

    public async Task<int> EnsureDefaultRulesAsync(Guid companyId, CancellationToken ct = default)
    {
        var existing = await db.AlertRules
            .Where(r => r.CompanyId == companyId)
            .Select(r => r.Type)
            .ToListAsync(ct);

        var added = 0;

        foreach (var type in Enum.GetValues<AlertType>())
        {
            if (existing.Contains(type)) continue;

            var (threshold, severity, cooldown) = AlertRule.Defaults(type);
            var rule = AlertRule.Create(
                type, AlertRule.DefaultName(type), threshold, severity, cooldown);

            rule.CompanyId = companyId;
            db.AlertRules.Add(rule);
            added++;
        }

        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }

    // ── Bildirim ve webhook ─────────────────────────────────────────────────────

    /// <summary>
    /// Uyarıyı duyurur. Duyurunun başarısızlığı olayın kaydını düşürmez: uyarı listede
    /// görünsün, e-posta gitmese bile.
    /// </summary>
    private async Task AnnounceAsync(
        AlertRule rule, AlertIncident incident, Guid companyId, CancellationToken ct)
    {
        if (rule.WebhookEnabled)
        {
            try
            {
                await webhooks.PublishAsync(companyId, WebhookEvents.AlertTriggered, new
                {
                    incident_id = incident.PublicId,
                    rule = rule.PublicId,
                    type = rule.Type.ToString(),
                    severity = rule.Severity.ToString(),
                    subject_id = incident.SubjectId,
                    subject_type = incident.SubjectType,
                    subject_label = incident.SubjectLabel,
                    message = incident.Message,
                    overdue_minutes = incident.OverdueMinutes,
                    triggered_at = incident.TriggeredAt,
                }, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Uyarı webhook'u gönderilemedi ({Incident})", incident.PublicId);
            }
        }

        if (!rule.NotifyEnabled) return;

        if (incident.SubjectType == "order" && incident.SubjectId is { } orderId
            && rule.Type == AlertType.OrderDelayed)
        {
            // Gecikme müşteriyi doğrudan ilgilendiren tek uyarı tipi; diğerleri iç
            // operasyona aittir ve müşteriye SMS atmak yanlış olur.
            try
            {
                await notifications.NotifyOrderAsync(orderId, NotificationEvent.DelayNotice, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Gecikme bildirimi gönderilemedi ({OrderId})", orderId);
            }
        }

        // İç operasyon uyarıları da bir yere düşmeli: uyarı listesine bakmayan operatör
        // gecikmeyi ancak müşteri aradığında öğreniyordu. Panelin çanı bu kayıtları sayar.
        // Bekleme süresi olayın kendisinde uygulandığı için burada ayrıca kısma gerekmiyor —
        // her olay en fazla bir kez duyurulur.
        try
        {
            var recipients = await AlertRecipientsAsync(companyId, ct);
            if (recipients.Count == 0) return;

            await notifications.NotifyUsersAsync(
                companyId, recipients, EventFor(rule.Type),
                incident.Message, rule.Name,
                incident.SubjectId, incident.SubjectType, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Uyarı bildirimi yazılamadı ({Incident})", incident.PublicId);
        }
    }

    /// <summary>
    /// Uyarıyı görmeye yetkili roldeki şirket kullanıcıları. Rol listesi elle sayılmıyor:
    /// bir role uyarı görme izni verildiğinde bildirimi de kendiliğinden almalı, yoksa iki
    /// yer birbirinden sessizce ayrı düşer.
    /// </summary>
    private async Task<IReadOnlyCollection<Guid>> AlertRecipientsAsync(
        Guid companyId, CancellationToken ct)
    {
        // CompanyUser kiracı süzgecine tabi değil; şirket koşulu elle yazılmak zorunda.
        return await db.CompanyUsers.AsNoTracking()
            .Where(cu => cu.CompanyId == companyId && RolesThatSeeAlerts.Contains(cu.Role))
            .Select(cu => cu.UserId)
            .ToListAsync(ct);
    }

    private static readonly string[] RolesThatSeeAlerts =
        SystemRoles.All
            .Where(r => PermissionMatcher.IsGranted(
                r.Permissions.ToHashSet(StringComparer.OrdinalIgnoreCase),
                Permissions.AlertsListAlert))
            .Select(r => r.Name)
            .ToArray();

    /// <summary>
    /// Uyarı tipinin bildirim olayı karşılığı. Tercih ekranı olay bazlı çalıştığı için
    /// karşılığı olan tipler kendi olayına bağlanıyor; kalanlar serbest bildirim sayılır.
    /// </summary>
    private static NotificationEvent EventFor(AlertType type) => type switch
    {
        AlertType.OrderDelayed => NotificationEvent.DelayNotice,
        AlertType.InvoiceOverdue => NotificationEvent.InvoiceOverdue,
        _ => NotificationEvent.Custom,
    };

    // ── Algılayıcılar ───────────────────────────────────────────────────────────

    private Task<List<AlertCandidate>> DetectAsync(
        AlertRule rule, Guid companyId, DateTime now, CancellationToken ct) => rule.Type switch
    {
        AlertType.OrderDelayed => DetectDelayedOrdersAsync(rule, companyId, now, ct),
        AlertType.OrderUnassigned => DetectUnassignedOrdersAsync(rule, companyId, now, ct),
        AlertType.DriverOffline => DetectOfflineDriversAsync(rule, companyId, now, ct),
        AlertType.GeofenceBreach => DetectGeofenceBreachesAsync(rule, companyId, now, ct),
        AlertType.MaintenanceDue => DetectDueMaintenanceAsync(companyId, now, ct),
        AlertType.InvoiceOverdue => DetectOverdueInvoicesAsync(rule, companyId, now, ct),
        _ => Task.FromResult(new List<AlertCandidate>()),
    };

    /// <summary>Randevu penceresi kapandığı hâlde varılmamış duraklar (Adım 4 verisi).</summary>
    private async Task<List<AlertCandidate>> DetectDelayedOrdersAsync(
        AlertRule rule, Guid companyId, DateTime now, CancellationToken ct)
    {
        var cutoff = now.AddMinutes(-rule.ThresholdMinutes);

        var rows = await (
            from w in db.Waypoints.AsNoTracking()
            join o in db.Orders.AsNoTracking() on w.PayloadId equals o.PayloadId
            where o.CompanyId == companyId
                  && w.ArrivedAt == null
                  && w.TimeWindowEnd != null && w.TimeWindowEnd < cutoff
                  && o.Status != "completed" && o.Status != "canceled"
            select new { o.Id, o.PublicId, w.Sequence, Deadline = w.TimeWindowEnd!.Value })
            .ToListAsync(ct);

        // Bir siparişin birden çok durağı gecikmiş olabilir; uyarı sipariş başına tektir,
        // en çok geciken durak temsil eder.
        return rows
            .GroupBy(r => r.Id)
            .Select(g =>
            {
                var worst = g.OrderBy(r => r.Deadline).First();
                var late = (int)(now - worst.Deadline).TotalMinutes;

                return new AlertCandidate(
                    worst.Id, "order", worst.PublicId,
                    $"{worst.PublicId} siparişinin {worst.Sequence}. durağı {FormatDuration(late)} gecikti.",
                    late);
            })
            .ToList();
    }

    /// <summary>Sürücüye atanmadan bekleyen siparişler.</summary>
    private async Task<List<AlertCandidate>> DetectUnassignedOrdersAsync(
        AlertRule rule, Guid companyId, DateTime now, CancellationToken ct)
    {
        var cutoff = now.AddMinutes(-rule.ThresholdMinutes);

        var rows = await db.Orders.AsNoTracking()
            .Where(o => o.CompanyId == companyId
                        && o.DriverAssignedId == null
                        && o.Status != "completed" && o.Status != "canceled"
                        && o.Created != null && o.Created < cutoff)
            .Select(o => new { o.Id, o.PublicId, Created = o.Created!.Value })
            .ToListAsync(ct);

        return rows.Select(o =>
        {
            var waiting = (int)(now - o.Created).TotalMinutes;
            return new AlertCandidate(
                o.Id, "order", o.PublicId,
                $"{o.PublicId} siparişi {FormatDuration(waiting)} sürücüye atanmadı.", waiting);
        }).ToList();
    }

    /// <summary>Görevdeyken konum göndermeyi kesen sürücüler.</summary>
    private async Task<List<AlertCandidate>> DetectOfflineDriversAsync(
        AlertRule rule, Guid companyId, DateTime now, CancellationToken ct)
    {
        var cutoff = now.AddMinutes(-rule.ThresholdMinutes);

        var rows = await db.Drivers.AsNoTracking()
            .Where(d => d.CompanyId == companyId
                        && d.CurrentJobId != null
                        && (d.LocationUpdatedAt == null || d.LocationUpdatedAt < cutoff))
            .Select(d => new { d.Id, d.PublicId, d.Name, d.LocationUpdatedAt })
            .ToListAsync(ct);

        return rows.Select(d =>
        {
            var silent = d.LocationUpdatedAt is { } last ? (int)(now - last).TotalMinutes : (int?)null;

            return new AlertCandidate(
                d.Id, "driver", d.Name,
                silent is { } minutes
                    ? $"{d.Name} görevdeyken {FormatDuration(minutes)} konum göndermedi."
                    : $"{d.Name} görevde ama hiç konum göndermedi.",
                silent);
        }).ToList();
    }

    /// <summary>
    /// Hizmet alanı ihlalleri. Coğrafi hesap konum akışında zaten yapılıp
    /// <see cref="GeofenceEventLog"/>'a yazıldığı için motor yalnızca yeni çıkış
    /// kayıtlarını okur — aynı hesabı ikinci kez yapmaz.
    /// </summary>
    private async Task<List<AlertCandidate>> DetectGeofenceBreachesAsync(
        AlertRule rule, Guid companyId, DateTime now, CancellationToken ct)
    {
        // Eşik 0 ise son bir saatlik pencere; kural eşiği verilmişse o kadar geriye bakılır.
        var window = now.AddMinutes(-(rule.ThresholdMinutes > 0 ? rule.ThresholdMinutes : 60));

        var rows = await db.GeofenceEventLogs.AsNoTracking()
            .Where(g => g.CompanyId == companyId
                        && g.EventType == "exited"
                        && g.OccurredAt >= window)
            .Select(g => new { g.Id, g.VehicleId, g.DriverId, g.GeofenceName, g.OccurredAt })
            .ToListAsync(ct);

        return rows.Select(g => new AlertCandidate(
            g.VehicleId ?? g.DriverId ?? g.Id,
            g.VehicleId is not null ? "vehicle" : "driver",
            g.GeofenceName,
            $"Araç {g.GeofenceName ?? "tanımlı"} bölgesinin dışına çıktı ({g.OccurredAt:dd.MM HH:mm}).",
            null)).ToList();
    }

    /// <summary>Planlanan tarihi gelmiş, hâlâ tamamlanmamış bakımlar.</summary>
    private async Task<List<AlertCandidate>> DetectDueMaintenanceAsync(
        Guid companyId, DateTime now, CancellationToken ct)
    {
        var rows = await db.Maintenances.AsNoTracking()
            .Where(m => m.CompanyId == companyId
                        && m.Status != "completed"
                        && m.ScheduledAt != null && m.ScheduledAt <= now)
            .Select(m => new { m.Id, m.PublicId, m.Title, Scheduled = m.ScheduledAt!.Value })
            .ToListAsync(ct);

        return rows.Select(m =>
        {
            var overdue = (int)(now - m.Scheduled).TotalMinutes;
            return new AlertCandidate(
                m.Id, "maintenance", m.Title,
                $"\"{m.Title}\" bakımının tarihi {m.Scheduled:dd.MM.yyyy} idi, hâlâ tamamlanmadı.",
                overdue);
        }).ToList();
    }

    /// <summary>Vadesi geçmiş ve bakiyesi kapanmamış faturalar.</summary>
    private async Task<List<AlertCandidate>> DetectOverdueInvoicesAsync(
        AlertRule rule, Guid companyId, DateTime now, CancellationToken ct)
    {
        // Eşik burada gün payı olarak okunur: vadeden sonra kaç dakika beklenecek.
        var cutoff = DateOnly.FromDateTime(now.AddMinutes(-rule.ThresholdMinutes));

        var rows = await db.LedgerInvoices.AsNoTracking()
            .Where(i => i.CompanyId == companyId
                        && i.Balance > 0
                        && i.Status != InvoiceStatus.Draft
                        && i.Status != InvoiceStatus.Paid
                        && i.Status != InvoiceStatus.Canceled
                        && i.Status != InvoiceStatus.Refunded
                        && i.DueDate != null && i.DueDate < cutoff)
            .Select(i => new { i.Id, i.Number, i.Balance, i.Currency, Due = i.DueDate!.Value })
            .ToListAsync(ct);

        return rows.Select(i =>
        {
            var days = DateOnly.FromDateTime(now).DayNumber - i.Due.DayNumber;
            return new AlertCandidate(
                i.Id, "invoice", i.Number,
                $"{i.Number} numaralı faturanın vadesi {days} gün geçti. Bakiye: "
                + $"{i.Balance / 100m:N2} {i.Currency}.",
                days * 24 * 60);
        }).ToList();
    }

    private static string FormatDuration(int minutes) =>
        minutes < 60 ? $"{minutes} dk"
        : minutes % 60 == 0 ? $"{minutes / 60} sa"
        : $"{minutes / 60} sa {minutes % 60} dk";
}
