using System.Globalization;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Application.Features.Credit;
using Rota.Domain.Credit;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Reports;

/// <summary>Dışa aktarılabilir lojistik raporları.</summary>
public enum LogisticsReport
{
    /// <summary>Sefer kâr/zarar tablosu (güzergâh bazında).</summary>
    TripProfitability = 0,

    /// <summary>Taşıyıcı hakedişleri ve ödeme durumu.</summary>
    CarrierSettlements = 1,

    /// <summary>Randevu gecikmeleri ve kusur dağılımı.</summary>
    DelayPerformance = 2,

    /// <summary>Cari risk tablosu — limit, açık bakiye, vadesi geçen.</summary>
    CreditRisk = 3,

    /// <summary>Sevkiyat istisnaları ve tazminat durumu.</summary>
    ShipmentExceptions = 4,

    /// <summary>Sipariş listesi.</summary>
    Orders = 5,
}

public enum ReportFormat
{
    Excel = 0,
    Pdf = 1,
}

/// <summary>Üretilen dosya — indirilmeye hazır.</summary>
public sealed record ReportFile(byte[] Content, string FileName, string ContentType)
{
    public const string ExcelContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public const string PdfContentType = "application/pdf";
}

/// <summary>
/// Rapor içeriğinin biçimden bağımsız hâli. Her rapor bir kez burada tanımlanır; Excel ve
/// PDF aynı veriden üretilir, yoksa iki çıktı zamanla birbirinden ayrı düşer.
/// </summary>
/// <param name="Numeric">Sayı sütunları — Excel'de tip korunur, PDF'te sağa yaslanır.</param>
internal sealed record ReportDataset(
    string Title, string SheetName,
    IReadOnlyList<string> Columns,
    IReadOnlyList<object?[]> Rows,
    IReadOnlySet<int> Numeric);

/// <summary>
/// Raporu Excel ya da PDF olarak üretir.
///
/// <para><b>Neden gerekli:</b> muhasebe ve müşteri raporlaması Excel'de dönüyor. Ekranda
/// görünen tabloyu elle kopyalamak hem hata üretir hem de kimsenin yapmak istemediği bir
/// iştir; rapor sistemden çıkmazsa kullanılmaz.</para>
/// </summary>
public sealed record ExportReportQuery(
    LogisticsReport Report, ReportFormat Format = ReportFormat.Excel,
    DateTime? From = null, DateTime? To = null) : IRequest<ReportFile?>;

internal sealed class ExportReportHandler(
    IApplicationDbContext db, IExcelService excel, IPdfReportService pdf,
    IProfitabilityService profitability, IDateTime dateTime, ICompanyClock clock)
    : IRequestHandler<ExportReportQuery, ReportFile?>
{
    public async ValueTask<ReportFile?> Handle(
        ExportReportQuery request, CancellationToken cancellationToken)
    {
        // Tarih verilmezse son 30 gün: "indir" diyen kullanıcı aralık seçmek zorunda kalmasın.
        var to = request.To ?? dateTime.Now;
        var from = request.From ?? to.AddDays(-30);

        var dataset = request.Report switch
        {
            LogisticsReport.TripProfitability => await ProfitabilityAsync(from, to, cancellationToken),
            LogisticsReport.CarrierSettlements => await SettlementsAsync(from, to, cancellationToken),
            LogisticsReport.DelayPerformance => await DelaysAsync(from, to, cancellationToken),
            LogisticsReport.CreditRisk => await CreditAsync(cancellationToken),
            LogisticsReport.ShipmentExceptions => await ExceptionsAsync(from, to, cancellationToken),
            LogisticsReport.Orders => await OrdersAsync(from, to, cancellationToken),
            _ => null,
        };

        if (dataset is null) return null;

        var stem = $"{FileNameFor(request.Report)}_{from:yyyyMMdd}_{to:yyyyMMdd}";
        var period = $"{from:dd.MM.yyyy} – {to:dd.MM.yyyy} · {dataset.Rows.Count} kayıt";

        return request.Format == ReportFormat.Pdf
            ? new ReportFile(RenderPdf(dataset, period), $"{stem}.pdf", ReportFile.PdfContentType)
            : new ReportFile(await RenderExcelAsync(dataset), $"{stem}.xlsx", ReportFile.ExcelContentType);
    }

    // ── Biçimlendiriciler ───────────────────────────────────────────────────────

    private Task<byte[]> RenderExcelAsync(ReportDataset dataset)
    {
        // Hücreler ham değerle gider: Excel'de sayı sayı, tarih tarih kalsın diye
        // metne çevrilmez.
        var mappers = dataset.Columns
            .Select((column, index) => (column, index))
            .ToDictionary(x => x.column, x => new Func<object?[], object?>(row => row[x.index]));

        return excel.ExportAsync(dataset.Rows, mappers, dataset.SheetName);
    }

    private byte[] RenderPdf(ReportDataset dataset, string period)
    {
        var rows = dataset.Rows
            .Select(row => (IReadOnlyList<string?>)row.Select(Format).ToList())
            .ToList();

        var alignments = Enumerable.Range(0, dataset.Columns.Count)
            .Select(dataset.Numeric.Contains)
            .ToList();

        return pdf.Render(new PdfTable(dataset.Title, period, dataset.Columns, rows, alignments));
    }

    /// <summary>
    /// PDF metne basar; para ve tarih Türkçe biçimde okunmalı.
    ///
    /// <para><c>DateTime</c> bir andır ve veritabanında UTC duruyor; şirketin saatine
    /// çevriliyor. <c>DateOnly</c> takvim tarihidir, saat dilimi taşımaz ve
    /// çevrilmiyor — çevirmek onu bir gün kaydırabilirdi.</para>
    ///
    /// <para>Statik değil: şirketin saat dilimini bilmesi gerekiyor.</para>
    /// </summary>
    private string? Format(object? value) => value switch
    {
        null => null,
        decimal d => d.ToString("N2", Turkish),
        double d => d.ToString("N2", Turkish),
        DateTime dt => clock.Format(dt, "dd.MM.yyyy HH:mm"),
        DateOnly date => date.ToString("dd.MM.yyyy", Turkish),
        bool b => b ? "Evet" : "Hayır",
        _ => value.ToString(),
    };

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    // ── Sefer kârlılığı ─────────────────────────────────────────────────────────
    private async Task<ReportDataset> ProfitabilityAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var summary = await profitability.GetSummaryAsync(from, to, ct);

        var rows = summary.ByRoute
            .Select(r => new object?[]
            {
                r.Route, r.TripCount, Money(r.Revenue), Money(r.Cost), Money(r.Profit), r.MarginPercent,
            })
            .ToList();

        return new ReportDataset(
            "Sefer Kârlılığı", "Sefer Karliligi",
            ["Güzergâh", "Sefer", "Gelir (TL)", "Gider (TL)", "Kâr (TL)", "Marj (%)"],
            rows, new HashSet<int> { 1, 2, 3, 4, 5 });
    }

    // ── Taşıyıcı hakedişleri ────────────────────────────────────────────────────
    private async Task<ReportDataset> SettlementsAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var settlements = await db.CarrierSettlements.AsNoTracking()
            .Where(s => s.Created >= from && s.Created <= to)
            .OrderByDescending(s => s.Created)
            .ToListAsync(ct);

        var vendorIds = settlements.Select(s => s.VendorId).Distinct().ToList();
        var vendors = await db.Vendors.AsNoTracking()
            .Where(v => vendorIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.Name, ct);

        var rows = settlements
            .Select(s => new object?[]
            {
                s.Number, vendors.GetValueOrDefault(s.VendorId, "—"), s.Status.ToString(),
                s.PeriodStart, s.PeriodEnd, Money(s.Subtotal), Money(s.DeductionTotal),
                Money(s.Total), Money(s.AmountPaid), s.DueDate,
            })
            .ToList();

        return new ReportDataset(
            "Taşıyıcı Hakedişleri", "Hakedisler",
            ["Hakediş No", "Taşıyıcı", "Durum", "Dönem Başı", "Dönem Sonu",
             "Brüt (TL)", "Kesinti (TL)", "Net (TL)", "Ödenen (TL)", "Vade"],
            rows, new HashSet<int> { 5, 6, 7, 8 });
    }

    // ── Gecikme performansı ─────────────────────────────────────────────────────
    private async Task<ReportDataset> DelaysAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var delays = await db.WaypointDelays.AsNoTracking()
            .Where(d => d.DeterminedAt >= from && d.DeterminedAt <= to)
            .OrderByDescending(d => d.MinutesLate)
            .ToListAsync(ct);

        var orderIds = delays.Where(d => d.OrderId != null)
            .Select(d => d.OrderId!.Value).Distinct().ToList();

        var orders = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.PublicId, ct);

        var rows = delays
            .Select(d => new object?[]
            {
                d.OrderId is { } id ? orders.GetValueOrDefault(id, "—") : "—",
                d.PlannedAt, d.ActualAt, d.MinutesLate,
                d.Reason.ToString(), d.FaultParty.ToString(), d.IsFaultConfirmed, d.IsDisputed,
            })
            .ToList();

        return new ReportDataset(
            "Gecikme Performansı", "Gecikmeler",
            ["Sipariş", "Planlanan", "Fiili", "Gecikme (dk)",
             "Sebep", "Sorumlu", "Onaylandı", "İtirazlı"],
            rows, new HashSet<int> { 3 });
    }

    // ── Cari risk ───────────────────────────────────────────────────────────────
    private async Task<ReportDataset> CreditAsync(CancellationToken ct)
    {
        var contacts = await db.Contacts.AsNoTracking()
            .Where(c => c.CreditLimit != null || c.BillingStatus != BillingStatus.Current)
            .ToListAsync(ct);

        var exposures = await CreditExposureCalculator.ForCustomersAsync(
            db, contacts.Select(c => c.Id).ToList(), dateTime.Now, ct);

        var rows = contacts
            .Select(c =>
            {
                var exposure = exposures.GetValueOrDefault(c.Id, CreditExposure.None);
                var result = CreditPolicy.Evaluate(c.CreditLimit, c.BillingStatus, exposure);
                return (Contact: c, Exposure: exposure, Result: result);
            })
            // En ağır karar üstte: rapor da ekranla aynı önceliği göstermeli.
            .OrderByDescending(r => r.Result.Decision)
            .ThenByDescending(r => r.Exposure.OverdueBalance)
            .Select(r => new object?[]
            {
                r.Contact.Name, r.Contact.BillingStatus.ToString(), r.Result.Decision.ToString(),
                r.Contact.CreditLimit is { } limit ? Money(limit) : null,
                Money(r.Exposure.OpenBalance), Money(r.Exposure.OverdueBalance),
                r.Exposure.OverdueInvoiceCount, r.Exposure.OldestOverdueDays,
                r.Result.UtilizationPercent, r.Contact.PaymentTermDays, r.Result.Reason,
            })
            .ToList();

        return new ReportDataset(
            "Cari Risk", "Cari Risk",
            ["Müşteri", "Durum", "Karar", "Limit (TL)", "Açık Bakiye (TL)", "Vadesi Geçen (TL)",
             "Geciken Fatura", "En Eski Gecikme (gün)", "Doluluk (%)", "Vade (gün)", "Gerekçe"],
            rows, new HashSet<int> { 3, 4, 5, 6, 7, 8, 9 });
    }

    // ── Sevkiyat istisnaları ────────────────────────────────────────────────────
    private async Task<ReportDataset> ExceptionsAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var exceptions = await db.ShipmentExceptions.AsNoTracking()
            .Where(e => e.OccurredAt >= from && e.OccurredAt <= to)
            .OrderByDescending(e => e.OccurredAt)
            .ToListAsync(ct);

        var orderIds = exceptions.Select(e => e.OrderId).Distinct().ToList();
        var orders = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.PublicId, ct);

        var rows = exceptions
            .Select(e => new object?[]
            {
                e.PublicId, orders.GetValueOrDefault(e.OrderId, "—"),
                ShipmentException.Label(e.Type), e.Status.ToString(), e.FaultParty.ToString(),
                e.OccurredAt, e.AffectedQuantity,
                e.ClaimAmount is { } claim ? Money(claim) : null,
                e.SettledAmount is { } settled ? Money(settled) : null,
                Money(e.UnrecoveredAmount), e.Description,
            })
            .ToList();

        return new ReportDataset(
            "Sevkiyat İstisnaları", "Istisnalar",
            ["Kayıt No", "Sipariş", "Tip", "Durum", "Sorumlu", "Tarih", "Adet",
             "Talep (TL)", "Tahsil (TL)", "Zarar (TL)", "Açıklama"],
            rows, new HashSet<int> { 6, 7, 8, 9 });
    }

    // ── Siparişler ──────────────────────────────────────────────────────────────
    private async Task<ReportDataset> OrdersAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.Created >= from && o.Created <= to)
            .OrderByDescending(o => o.Created)
            .Select(o => new
            {
                o.Id, o.PublicId, o.InternalId, o.Type, o.Status, o.Dispatched,
                o.ScheduledAt, o.Created, o.CustomerId,
            })
            .ToListAsync(ct);

        var customerIds = orders.Where(o => o.CustomerId != null)
            .Select(o => o.CustomerId!.Value).Distinct().ToList();

        var customers = await db.Contacts.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        // Harici referanslar aynı satırda görünsün: müşteri kendi numarasıyla eşleştirsin.
        var orderIds = orders.Select(o => o.Id).ToList();
        var references = await db.OrderReferences.AsNoTracking()
            .Where(r => orderIds.Contains(r.OrderId))
            .Select(r => new { r.OrderId, r.Value })
            .ToListAsync(ct);

        var referenceMap = references
            .GroupBy(r => r.OrderId)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(r => r.Value)));

        var rows = orders
            .Select(o => new object?[]
            {
                o.PublicId, o.InternalId, referenceMap.GetValueOrDefault(o.Id),
                o.CustomerId is { } id ? customers.GetValueOrDefault(id, "—") : "—",
                o.Type, o.Status, o.Dispatched, o.ScheduledAt, o.Created,
            })
            .ToList();

        return new ReportDataset(
            "Siparişler", "Siparisler",
            ["Sipariş No", "İç No", "Harici Referans", "Müşteri", "Tip", "Durum",
             "Sevk Edildi", "Planlanan", "Oluşturma"],
            rows, new HashSet<int>());
    }

    /// <summary>Kuruşu TL'ye çevirir — Excel'de sayı olarak kalsın diye decimal döner.</summary>
    private static decimal Money(long kurus) => kurus / 100m;

    private static string FileNameFor(LogisticsReport report) => report switch
    {
        LogisticsReport.TripProfitability => "sefer-karliligi",
        LogisticsReport.CarrierSettlements => "tasiyici-hakedisleri",
        LogisticsReport.DelayPerformance => "gecikme-performansi",
        LogisticsReport.CreditRisk => "cari-risk",
        LogisticsReport.ShipmentExceptions => "sevkiyat-istisnalari",
        LogisticsReport.Orders => "siparisler",
        _ => "rapor",
    };
}

/// <summary>Panelin rapor listesini doldurur.</summary>
public sealed record ReportDefinitionDto(LogisticsReport Report, string Name, string Description);

public sealed record GetReportCatalogQuery : IRequest<IReadOnlyList<ReportDefinitionDto>>;

internal sealed class GetReportCatalogHandler
    : IRequestHandler<GetReportCatalogQuery, IReadOnlyList<ReportDefinitionDto>>
{
    public ValueTask<IReadOnlyList<ReportDefinitionDto>> Handle(
        GetReportCatalogQuery request, CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<ReportDefinitionDto>>(
        [
            new(LogisticsReport.TripProfitability, "Sefer kârlılığı",
                "Güzergâh bazında gelir, gider, kâr ve marj"),
            new(LogisticsReport.CarrierSettlements, "Taşıyıcı hakedişleri",
                "Dönem, brüt/net tutar, kesinti ve ödeme durumu"),
            new(LogisticsReport.DelayPerformance, "Gecikme performansı",
                "Randevu gecikmeleri, sebep ve kusur dağılımı"),
            new(LogisticsReport.CreditRisk, "Cari risk",
                "Kredi limiti, açık bakiye, vadesi geçen borç ve karar"),
            new(LogisticsReport.ShipmentExceptions, "Sevkiyat istisnaları",
                "Hasar, eksik teslim, tazminat talebi ve tahsilat"),
            new(LogisticsReport.Orders, "Siparişler",
                "Sipariş listesi, müşteri ve harici referans numaraları"),
        ]);
}
