using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Hakediş işleminin sonucu.</summary>
public sealed record SettlementResult(
    bool Succeeded, string? Error = null, Guid? SettlementId = null, long Total = 0)
{
    public static SettlementResult Fail(string error) => new(false, error);
}

/// <summary>
/// Taşıyıcı hakedişi — taşerona dönem sonunda ödenecek tutarın hesaplanması ve muhasebeleşmesi.
///
/// <para>Muhasebe altyapısı (320 Satıcılar) hazırdı ama belge ve akış yoktu. Bu servis üç şeyi
/// bağlar: dönemdeki seferler, taşıyıcıya ait ek hizmet kalemleri ve kesintiler.</para>
/// </summary>
public interface ICarrierSettlementService
{
    /// <summary>
    /// Dönem için hakediş taslağı üretir: taşıyıcının sürücülerinin yaptığı seferlerin navlunu
    /// ve <see cref="ChargeParty.Carrier"/> işaretli ücret kalemleri satır olur.
    /// Aynı dönem için açık taslak varsa yenisi üretilmez.
    /// </summary>
    Task<SettlementResult> BuildDraftAsync(
        Guid vendorId, DateOnly periodStart, DateOnly periodEnd, CancellationToken ct = default);

    /// <summary>Elle satır ekler — kesinti, avans mahsubu ya da anlaşmalı ek tutar.</summary>
    Task<Guid?> AddLineAsync(
        Guid settlementId, SettlementLineType type, string description, long amount,
        decimal quantity = 1, string? notes = null, CancellationToken ct = default);

    Task<bool> RemoveLineAsync(Guid lineId, CancellationToken ct = default);

    /// <summary>
    /// Onaylar ve gideri tahakkuk ettirir: borç 740 Hizmet Üretim Maliyeti /
    /// alacak 320 Satıcılar. Satırlar bu andan sonra kilitlenir.
    /// </summary>
    Task<SettlementResult> ApproveAsync(Guid settlementId, CancellationToken ct = default);

    /// <summary>
    /// Ödeme işler: borç 320 Satıcılar / alacak 100 Kasa (ya da 102 Bankalar).
    /// </summary>
    Task<SettlementResult> RecordPaymentAsync(
        Guid settlementId, long amount, bool fromBank = true, string? reference = null,
        CancellationToken ct = default);

    Task<SettlementResult> CancelAsync(Guid settlementId, CancellationToken ct = default);
}
