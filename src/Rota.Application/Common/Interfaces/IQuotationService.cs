using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

public sealed record QuotationResult(bool Success, string? Error = null, Guid? QuotationId = null)
{
    public static QuotationResult Ok(Guid id) => new(true, QuotationId: id);
    public static QuotationResult Fail(string error) => new(false, error);
}

/// <summary>Teklif satırı girdisi — tutarlar kuruş, miktar binde.</summary>
public sealed record QuotationLineInput(
    string Description, long Quantity, long UnitPrice, decimal TaxRate = VatRates.Standard,
    string? OriginCity = null, string? DestinationCity = null, string? Unit = null);

/// <summary>
/// Teklif performansı — "kaçta kaçını kazanıyoruz, kaybettiklerimizi neden kaybettik".
/// </summary>
/// <param name="WinRate">Cevaplanan tekliflerde kabul oranı (0–1).</param>
public sealed record QuotationStats(
    int Total, int Open, int Accepted, int Rejected, int Expired,
    long AcceptedValue, long OpenValue, decimal WinRate,
    IReadOnlyList<QuotationLossTally> LossReasons);

/// <summary>
/// Kayıp nedeni dökümü. Demet değil kayıt: <c>ValueTuple</c> alanlarını açığa vurur,
/// System.Text.Json alanları serileştirmez — uçtan boş nesne olarak çıkardı.
/// </summary>
public sealed record QuotationLossTally(string Reason, int Count);

/// <summary>
/// Kurumsal fiyat teklifi.
///
/// <para><b>Neden gerekli:</b> kurumsal satışın zinciri talep → teklif → pazarlık →
/// kabul → sipariş; ortası sistem dışındaydı, teklif Excel'de yaşıyordu. Ölçülemeyen iki
/// soru vardı: kazanma oranı ve kayıp nedeni.</para>
/// </summary>
public interface IQuotationService
{
    Task<Quotation> CreateAsync(
        Guid customerId, string title, IReadOnlyList<QuotationLineInput> lines,
        DateOnly? validUntil = null, Guid? freightTariffId = null,
        string? terms = null, string? notes = null, CancellationToken ct = default);

    Task<QuotationResult> SendAsync(Guid quotationId, CancellationToken ct = default);

    Task<QuotationResult> AcceptAsync(Guid quotationId, CancellationToken ct = default);

    /// <summary>Kayıp nedeni zorunlu; nedensiz ret kazanma oranı analizini anlamsız kılar.</summary>
    Task<QuotationResult> RejectAsync(
        Guid quotationId, QuotationLossReason reason, string? note = null,
        CancellationToken ct = default);

    Task<QuotationResult> WithdrawAsync(
        Guid quotationId, string? reason = null, CancellationToken ct = default);

    /// <summary>
    /// Pazarlıkta yeni sürüm çıkarır; eski sürüm <c>Superseded</c> olur ve silinmez.
    /// Üzerine yazmak, hangi fiyattan başlanıp nereye inildiğini silerdi.
    /// </summary>
    Task<QuotationResult> ReviseAsync(
        Guid quotationId, IReadOnlyList<QuotationLineInput> lines,
        DateOnly? validUntil = null, CancellationToken ct = default);

    /// <summary>Geçerliliği cevapsız dolan teklifleri işaretler (gece turu).</summary>
    Task<int> ExpireOverdueAsync(CancellationToken ct = default);

    Task<(Quotation? Quotation, IReadOnlyList<QuotationLine> Lines)> GetAsync(
        Guid quotationId, CancellationToken ct = default);

    Task<IReadOnlyList<Quotation>> ListAsync(
        QuotationStatus? status = null, Guid? customerId = null, CancellationToken ct = default);

    Task<QuotationStats> StatsAsync(DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default);
}
