using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Reporting;

internal sealed class InvoiceRow
{
    public Guid InvoiceId { get; set; }
    public InvoiceStatus Status { get; set; }
    public string? CustomerName { get; set; }
    public string? Currency { get; set; }
    public string? Collection { get; set; }
    public Guid? CustomerId { get; set; }
    public decimal? Total { get; set; }
    public decimal? Subtotal { get; set; }
    public decimal? TaxTotal { get; set; }
    public decimal? Balance { get; set; }
    public decimal? AmountPaid { get; set; }
    public DateTime? IssueDate { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime? PaidAt { get; set; }
}

internal sealed class SettlementRow
{
    public Guid SettlementId { get; set; }
    public SettlementStatus Status { get; set; }
    public string? VendorName { get; set; }
    public string? Currency { get; set; }
    public Guid VendorId { get; set; }
    public decimal? Total { get; set; }
    public decimal? Deduction { get; set; }
    public decimal? AmountPaid { get; set; }
    public DateTime? IssueDate { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime? PeriodStart { get; set; }
}

internal sealed class TripExpenseRow
{
    public Guid ExpenseId { get; set; }
    public TripExpenseType Type { get; set; }
    public string? DriverName { get; set; }
    public string? VehiclePlate { get; set; }
    public string? Currency { get; set; }
    public string? Reimbursement { get; set; }
    public Guid? DriverId { get; set; }
    public Guid? VehicleId { get; set; }
    public decimal? Amount { get; set; }
    public DateTime? IncurredAt { get; set; }
}

internal sealed class QuotationRow
{
    public Guid QuotationId { get; set; }
    public QuotationStatus Status { get; set; }
    public QuotationLossReason LossReason { get; set; }
    public string? CustomerName { get; set; }
    public string? Currency { get; set; }
    public Guid CustomerId { get; set; }
    public decimal? Total { get; set; }
    public DateTime? IssueDate { get; set; }
    public DateTime? ValidUntil { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? RespondedAt { get; set; }
}

/// <summary>
/// Ticari ve mali veri kümeleri.
///
/// <para><b>Tutarlar kuruş:</b> ölçüler <see cref="ReportValueKind.Money"/> işaretli, gösterimde
/// 100'e bölünüyor. Süzgeçte tutar yazılacaksa kuruş cinsinden yazılmalı — 1.000 ₺ için 100000.</para>
/// </summary>
internal static class FinanceDatasets
{
    public static IEnumerable<ReportDatasetBase> All()
    {
        yield return Invoices();
        yield return Settlements();
        yield return TripExpenses();
        yield return Quotations();
    }

    private static ReportDatasetBase Invoices() => new ReportDataset<InvoiceRow>(
        key: "invoices",
        label: "Satış faturaları",
        description: "Müşteri faturaları; durum, müşteri, tutar, tahsil edilen ve kalan bakiye (kuruş), " +
                     "düzenleme ve vade tarihi. Ciro ve alacak soruları için.",
        requiredPermission: Permissions.LedgerListInvoice,
        source: db =>
            from i in db.LedgerInvoices.AsNoTracking()
            from contact in db.Contacts.Where(c => c.Id == i.CustomerId).DefaultIfEmpty()
            from vendor in db.Vendors.Where(v => v.Id == i.CustomerId).DefaultIfEmpty()
            select new InvoiceRow
            {
                InvoiceId = i.Id,
                Status = i.Status,
                CustomerName = contact.Name ?? vendor.Name,
                Currency = i.Currency,
                Collection = i.Balance <= 0 ? "Tahsil edildi" : i.AmountPaid > 0 ? "Kısmi tahsil" : "Tahsil edilmedi",
                CustomerId = i.CustomerId,
                Total = i.Total,
                Subtotal = i.Subtotal,
                TaxTotal = i.TaxTotal,
                Balance = i.Balance,
                AmountPaid = i.AmountPaid,
                IssueDate = i.IssueDate.ToDateTime(TimeOnly.MinValue),
                DueDate = i.DueDate.HasValue ? i.DueDate.Value.ToDateTime(TimeOnly.MinValue) : (DateTime?)null,
                PaidAt = i.PaidAt,
            },
        dimensions:
        [
            Dim.Enum<InvoiceRow, InvoiceStatus>("status", "Fatura durumu", r => r.Status, ReportLabels.Invoice),
            Dim.Text<InvoiceRow>("customerName", "Müşteri", r => r.CustomerName),
            Dim.Text<InvoiceRow>("currency", "Para birimi", r => r.Currency),
            Dim.Flag<InvoiceRow>("collection", "Tahsilat durumu", r => r.Collection,
                ["Tahsil edildi", "Kısmi tahsil", "Tahsil edilmedi"]),
            Dim.Date<InvoiceRow>("issueDate", "Düzenleme tarihi", r => r.IssueDate),
            Dim.Date<InvoiceRow>("dueDate", "Vade tarihi", r => r.DueDate),
            Dim.Date<InvoiceRow>("paidAt", "Tahsil tarihi", r => r.PaidAt),
        ],
        measures:
        [
            Measure.Sum<InvoiceRow>("revenue", "Toplam tutar", r => r.Total, ReportValueKind.Money),
            Measure.Sum<InvoiceRow>("outstanding", "Kalan bakiye", r => r.Balance, ReportValueKind.Money),
            Measure.Sum<InvoiceRow>("collected", "Tahsil edilen", r => r.AmountPaid, ReportValueKind.Money),
            Measure.Sum<InvoiceRow>("taxTotal", "KDV toplamı", r => r.TaxTotal, ReportValueKind.Money),
            Measure.Count("invoiceCount", "Fatura sayısı"),
            Measure.Avg<InvoiceRow>("averageInvoice", "Ortalama fatura", r => r.Total, ReportValueKind.Money),
            Measure.Distinct<InvoiceRow, Guid?>("customerCount", "Müşteri sayısı", r => r.CustomerId),
        ],
        defaultDateField: "issueDate",
        defaultMeasure: "revenue");

    private static ReportDatasetBase Settlements() => new ReportDataset<SettlementRow>(
        key: "settlements",
        label: "Taşıyıcı hakedişleri",
        description: "Taşıyıcı hakedişleri; taşıyıcı, dönem, tutar, kesinti ve ödenen (kuruş).",
        requiredPermission: Permissions.SettlementsListSettlement,
        source: db =>
            from s in db.CarrierSettlements.AsNoTracking()
            from vendor in db.Vendors.Where(v => v.Id == s.VendorId).DefaultIfEmpty()
            select new SettlementRow
            {
                SettlementId = s.Id,
                Status = s.Status,
                VendorName = vendor.Name,
                Currency = s.Currency,
                VendorId = s.VendorId,
                Total = s.Total,
                Deduction = s.DeductionTotal,
                AmountPaid = s.AmountPaid,
                IssueDate = s.IssueDate.ToDateTime(TimeOnly.MinValue),
                DueDate = s.DueDate.HasValue ? s.DueDate.Value.ToDateTime(TimeOnly.MinValue) : (DateTime?)null,
                PaidAt = s.PaidAt,
                PeriodStart = s.PeriodStart.ToDateTime(TimeOnly.MinValue),
            },
        dimensions:
        [
            Dim.Enum<SettlementRow, SettlementStatus>("status", "Hakediş durumu", r => r.Status, ReportLabels.Settlement),
            Dim.Text<SettlementRow>("vendorName", "Taşıyıcı", r => r.VendorName),
            Dim.Text<SettlementRow>("currency", "Para birimi", r => r.Currency),
            Dim.Date<SettlementRow>("issueDate", "Düzenleme tarihi", r => r.IssueDate),
            Dim.Date<SettlementRow>("periodStart", "Dönem başı", r => r.PeriodStart),
            Dim.Date<SettlementRow>("paidAt", "Ödeme tarihi", r => r.PaidAt),
        ],
        measures:
        [
            Measure.Sum<SettlementRow>("settlementTotal", "Hakediş tutarı", r => r.Total, ReportValueKind.Money),
            Measure.Sum<SettlementRow>("deductionTotal", "Kesinti", r => r.Deduction, ReportValueKind.Money),
            Measure.Sum<SettlementRow>("paidTotal", "Ödenen", r => r.AmountPaid, ReportValueKind.Money),
            Measure.Count("settlementCount", "Hakediş sayısı"),
            Measure.Distinct<SettlementRow, Guid>("vendorCount", "Taşıyıcı sayısı", r => r.VendorId),
        ],
        defaultDateField: "issueDate",
        defaultMeasure: "settlementTotal");

    private static ReportDatasetBase TripExpenses() => new ReportDataset<TripExpenseRow>(
        key: "tripExpenses",
        label: "Sefer masrafları",
        description: "Sefer masrafları; tür (harcırah, geçiş, otopark, ceza…), sürücü, araç ve tutar (kuruş).",
        requiredPermission: Permissions.ProfitListExpense,
        source: db =>
            from e in db.TripExpenses.AsNoTracking()
            from driver in db.Drivers.Where(d => d.Id == e.DriverId).DefaultIfEmpty()
            from vehicle in db.Vehicles.Where(v => v.Id == e.VehicleId).DefaultIfEmpty()
            select new TripExpenseRow
            {
                ExpenseId = e.Id,
                Type = e.Type,
                DriverName = driver.Name,
                VehiclePlate = vehicle.PlateNumber,
                Currency = e.Currency,
                Reimbursement = !e.IsReimbursable ? "Şirket masrafı"
                    : e.IsReimbursed ? "Sürücüye ödendi" : "Sürücüye ödenecek",
                DriverId = e.DriverId,
                VehicleId = e.VehicleId,
                Amount = e.Amount,
                IncurredAt = e.IncurredAt,
            },
        dimensions:
        [
            Dim.Enum<TripExpenseRow, TripExpenseType>("type", "Masraf türü", r => r.Type, ReportLabels.TripExpense),
            Dim.Text<TripExpenseRow>("driverName", "Sürücü", r => r.DriverName),
            Dim.Text<TripExpenseRow>("vehiclePlate", "Araç plakası", r => r.VehiclePlate),
            Dim.Text<TripExpenseRow>("currency", "Para birimi", r => r.Currency),
            Dim.Flag<TripExpenseRow>("reimbursement", "Ödeme durumu", r => r.Reimbursement,
                ["Şirket masrafı", "Sürücüye ödendi", "Sürücüye ödenecek"]),
            Dim.Date<TripExpenseRow>("incurredAt", "Masraf tarihi", r => r.IncurredAt),
        ],
        measures:
        [
            Measure.Sum<TripExpenseRow>("expenseTotal", "Toplam masraf", r => r.Amount, ReportValueKind.Money),
            Measure.Count("expenseCount", "Masraf sayısı"),
            Measure.Avg<TripExpenseRow>("expenseAvg", "Ortalama masraf", r => r.Amount, ReportValueKind.Money),
            Measure.Distinct<TripExpenseRow, Guid?>("driverCount", "Sürücü sayısı", r => r.DriverId),
        ],
        defaultDateField: "incurredAt",
        defaultMeasure: "expenseTotal");

    private static ReportDatasetBase Quotations() => new ReportDataset<QuotationRow>(
        key: "quotations",
        label: "Fiyat teklifleri",
        description: "Müşteri teklifleri; durum, kayıp nedeni, müşteri ve tutar (kuruş). " +
                     "Teklif dönüşüm oranı ve kaybedilen iş soruları için.",
        requiredPermission: Permissions.LedgerListInvoice,
        source: db => db.Quotations.AsNoTracking().Select(q => new QuotationRow
        {
            QuotationId = q.Id,
            Status = q.Status,
            LossReason = q.LossReason,
            CustomerName = q.CustomerName,
            Currency = q.Currency,
            CustomerId = q.CustomerId,
            Total = q.Total,
            IssueDate = q.IssueDate.ToDateTime(TimeOnly.MinValue),
            ValidUntil = q.ValidUntil.ToDateTime(TimeOnly.MinValue),
            SentAt = q.SentAt,
            RespondedAt = q.RespondedAt,
        }),
        dimensions:
        [
            Dim.Enum<QuotationRow, QuotationStatus>("status", "Teklif durumu", r => r.Status, ReportLabels.Quotation),
            Dim.Enum<QuotationRow, QuotationLossReason>("lossReason", "Kayıp nedeni", r => r.LossReason, ReportLabels.LossReason),
            Dim.Text<QuotationRow>("customerName", "Müşteri", r => r.CustomerName),
            Dim.Text<QuotationRow>("currency", "Para birimi", r => r.Currency),
            Dim.Date<QuotationRow>("issueDate", "Teklif tarihi", r => r.IssueDate),
            Dim.Date<QuotationRow>("validUntil", "Geçerlilik sonu", r => r.ValidUntil),
            Dim.Date<QuotationRow>("respondedAt", "Yanıt tarihi", r => r.RespondedAt),
        ],
        measures:
        [
            Measure.Count("quotationCount", "Teklif sayısı"),
            Measure.Sum<QuotationRow>("quotationTotal", "Teklif tutarı", r => r.Total, ReportValueKind.Money),
            Measure.Avg<QuotationRow>("quotationAvg", "Ortalama teklif", r => r.Total, ReportValueKind.Money),
            Measure.Distinct<QuotationRow, Guid>("customerCount", "Müşteri sayısı", r => r.CustomerId),
        ],
        defaultDateField: "issueDate",
        defaultMeasure: "quotationCount");
}
