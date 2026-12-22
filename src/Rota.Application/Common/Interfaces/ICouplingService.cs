using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

public sealed record CouplingResult(bool Success, string? Error = null, Guid? CouplingId = null)
{
    public static CouplingResult Ok(Guid id) => new(true, CouplingId: id);
    public static CouplingResult Fail(string error) => new(false, error);
}

/// <summary>Dorsenin o andaki durumu — envanter ekranının satırı.</summary>
/// <param name="TractorPlate">Bağlı olduğu çekicinin plakası; boştaysa null.</param>
/// <param name="SinceHours">Mevcut durumda kaç saattir bulunduğu.</param>
public sealed record TrailerStatus(
    Guid TrailerId, string TrailerPlate, string Name, string? Equipment,
    bool IsAttached, Guid? TractorId, string? TractorPlate,
    DateTime? Since, double SinceHours, int ExpiringDocuments);

/// <summary>
/// Çekici–dorse eşleşmesi ve dorse envanteri.
///
/// <para><b>Neden gerekli:</b> araç tek varlıktı; dorse ayrı plakaya, ayrı muayeneye ve
/// ayrı sigortaya tabi olmasına rağmen sistemde yoktu. Türkiye'de FTL operasyonunun
/// standardı çekici–dorse ayrımıdır: bir çekici gün içinde iki üç dorse çeker, dorse
/// müşteride bırakılır. Dorse envanteri olmayan bir sistemde "hangi dorse nerede",
/// "hangi dorsenin muayenesi doldu" ve "bu sefer hangi dorseyle yapıldı" sorularının
/// cevabı yoktur.</para>
/// </summary>
public interface ICouplingService
{
    /// <summary>
    /// Çekiciye dorse bağlar. Bir çekici aynı anda tek dorse çeker, bir dorse aynı anda
    /// tek çekiciye bağlanır — ikisi de fizik kuralı, ihlali veri hatasıdır.
    /// </summary>
    Task<CouplingResult> AttachAsync(
        Guid tractorId, Guid trailerId, Guid? manifestId = null, string? notes = null,
        CancellationToken ct = default);

    /// <summary>Çekicinin bağlı dorsesini ayırır (drop).</summary>
    Task<CouplingResult> DetachAsync(Guid tractorId, string? notes = null, CancellationToken ct = default);

    /// <summary>Çekicinin o an bağlı olduğu dorse.</summary>
    Task<Vehicle?> CurrentTrailerAsync(Guid tractorId, CancellationToken ct = default);

    /// <summary>Dorse envanteri — boştaki ve bağlı dorseler, belge durumuyla.</summary>
    Task<IReadOnlyList<TrailerStatus>> TrailersAsync(
        bool availableOnly = false, CancellationToken ct = default);

    /// <summary>Bir çekicinin eşleşme geçmişi — denetimde "o gün hangi dorse" sorusu.</summary>
    Task<IReadOnlyList<VehicleCoupling>> HistoryAsync(
        Guid vehicleId, int take = 50, CancellationToken ct = default);
}
