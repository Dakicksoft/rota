using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;

namespace Rota.Infrastructure.Reporting;

/// <summary>
/// Rapor motoru.
///
/// <para><b>Üç şeyi kod tarafında garanti eder:</b> kümenin izni yoksa sorgu hiç kurulmaz;
/// kiracı ayrımı EF global query filter'dan gelir (motor ham SQL kullanmadığı için atlanamaz);
/// tarih aralığı şirketin saat diliminde çözülür, sunucununkinde değil.</para>
/// </summary>
internal sealed class ReportEngine(
    IApplicationDbContext db,
    ReportCatalog catalog,
    ICurrentUserAccessor currentUser,
    ICompanyClock clock,
    IDateTime dateTime,
    ILogger<ReportEngine> logger) : IReportEngine
{
    /// <summary>Tarif sınır belirtmediğinde dönecek satır sayısı.</summary>
    private const int DefaultLimit = 100;

    public async Task<ReportResult> RunAsync(ReportSpec spec, CancellationToken cancellationToken = default)
    {
        var dataset = catalog.Resolve(spec.Dataset);
        if (dataset is null)
            return ReportResult.Failure($"Bilinmeyen veri kümesi: {spec.Dataset}");

        var permissions = currentUser.User?
            .FindAll(Permissions.ClaimType)
            .Select(c => c.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];

        if (!PermissionMatcher.IsGranted(permissions, dataset.RequiredPermission))
            return ReportResult.Failure($"Bu rapor için yetkiniz yok ({dataset.RequiredPermission}).");

        var (from, to, rangeLabel) = ResolveRange(spec);
        var context = new ReportRunContext(db, from, to, clock.TimeZone.GetUtcOffset(dateTime.Now), DefaultLimit);

        try
        {
            var result = await dataset.RunAsync(spec, context, cancellationToken);
            return result with { RangeLabel = rangeLabel };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Rapor çalıştırılamadı: küme={Dataset}", spec.Dataset);
            return ReportResult.Failure("Rapor çalıştırılamadı. Soruyu sadeleştirip tekrar deneyin.");
        }
    }

    /// <summary>
    /// Göreli aralığı şirket takviminde çözer ve UTC sınırlarına çevirir.
    ///
    /// <para><b>Neden şirket takvimi:</b> "bugün" İstanbul'da gece yarısı başlar. UTC gününe
    /// göre hesaplamak, saat 02:00'de yapılan teslimi bir önceki güne yazardı — gece çalışan
    /// bir filoda bu her gün olurdu.</para>
    ///
    /// <para>Üst sınır hariç: gün sonunu <c>23:59:59.999</c> ile yakalamaya çalışmak,
    /// milisaniyenin altındaki kayıtları kaçırır.</para>
    /// </summary>
    private (DateTime? From, DateTime? To, string Label) ResolveRange(ReportSpec spec)
    {
        var timeZone = clock.TimeZone;
        var today = DateOnly.FromDateTime(clock.ToCompanyTime(dateTime.Now));

        var range = spec.Range;
        if (string.IsNullOrWhiteSpace(range))
            range = spec.From is not null || spec.To is not null ? ReportRanges.Custom : ReportRanges.AllTime;

        DateOnly? start = null, endExclusive = null;

        switch (range)
        {
            case ReportRanges.Today:
                start = today; endExclusive = today.AddDays(1); break;

            case ReportRanges.Yesterday:
                start = today.AddDays(-1); endExclusive = today; break;

            case ReportRanges.ThisWeek:
                start = StartOfWeek(today); endExclusive = StartOfWeek(today).AddDays(7); break;

            case ReportRanges.LastWeek:
                start = StartOfWeek(today).AddDays(-7); endExclusive = StartOfWeek(today); break;

            case ReportRanges.ThisMonth:
                start = new DateOnly(today.Year, today.Month, 1);
                endExclusive = start.Value.AddMonths(1); break;

            case ReportRanges.LastMonth:
                start = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
                endExclusive = start.Value.AddMonths(1); break;

            case ReportRanges.ThisQuarter:
                start = new DateOnly(today.Year, ((today.Month - 1) / 3 * 3) + 1, 1);
                endExclusive = start.Value.AddMonths(3); break;

            case ReportRanges.ThisYear:
                start = new DateOnly(today.Year, 1, 1);
                endExclusive = start.Value.AddYears(1); break;

            case ReportRanges.LastYear:
                start = new DateOnly(today.Year - 1, 1, 1);
                endExclusive = start.Value.AddYears(1); break;

            case ReportRanges.Last7Days:
                start = today.AddDays(-6); endExclusive = today.AddDays(1); break;

            case ReportRanges.Last30Days:
                start = today.AddDays(-29); endExclusive = today.AddDays(1); break;

            case ReportRanges.Last90Days:
                start = today.AddDays(-89); endExclusive = today.AddDays(1); break;

            case ReportRanges.Last12Months:
                start = new DateOnly(today.Year, today.Month, 1).AddMonths(-11);
                endExclusive = new DateOnly(today.Year, today.Month, 1).AddMonths(1); break;

            case ReportRanges.Custom:
                start = spec.From;
                // Kullanıcı bitiş gününü dahil kastediyor; sorgu sınırı bir gün ileri alınır.
                endExclusive = spec.To?.AddDays(1);
                break;
        }

        var label = range == ReportRanges.Custom && start is not null && endExclusive is not null
            ? $"{start:dd.MM.yyyy} – {endExclusive.Value.AddDays(-1):dd.MM.yyyy}"
            : ReportRanges.Label(range);

        return (ToUtc(start, timeZone), ToUtc(endExclusive, timeZone), label);
    }

    /// <summary>Pazartesi başlangıçlı hafta — Türkiye'de iş haftası pazartesi başlar.</summary>
    private static DateOnly StartOfWeek(DateOnly day) =>
        day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private static DateTime? ToUtc(DateOnly? day, TimeZoneInfo timeZone) =>
        day is null
            ? null
            : TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(day.Value.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified),
                timeZone);
}
