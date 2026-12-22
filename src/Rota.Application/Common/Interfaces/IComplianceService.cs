using Rota.Domain.Entities;
using Rota.Domain.Compliance;

namespace Rota.Application.Common.Interfaces;

/// <summary>Süresi yaklaşan ya da dolmuş tek bir belge.</summary>
public sealed record ExpiringDocument(
    Guid DocumentId, DocumentHolderType HolderType, Guid HolderId, string HolderName,
    ComplianceDocumentType Type, string TypeLabel, DateOnly? ExpiresOn, int? DaysToExpiry,
    bool IsBlocking, bool IsExpired);

/// <summary>Sefer öncesi araç + sürücü değerlendirmesi.</summary>
/// <param name="Trailer">
/// Çekilen dorsenin belge durumu. Dorse ayrı plakaya, ayrı muayeneye ve ayrı sigortaya
/// tabidir; muayenesi geçmiş dorseyle yola çıkmak da cezalıdır. Tek parça araçta null.
/// </param>
public sealed record DispatchCheck(
    bool IsReady, ReadinessCheck? Vehicle, ReadinessCheck? Driver, IReadOnlyList<string> Reasons,
    ReadinessCheck? Trailer = null);

/// <summary>
/// Araç ve sürücü belgelerinin takibi.
///
/// <para><b>Neden servis:</b> "bu araç yola çıkabilir mi" sorusu tek bir tabloya bakarak
/// cevaplanamaz — araçla sürücünün belgeleri ayrı ayrı değerlendirilip birleştirilir.
/// Kontrolü çağrı yerine bırakmak, dispatch ekranıyla sefer başlatma ucunun farklı
/// cevaplar vermesine yol açardı.</para>
/// </summary>
public interface IComplianceService
{
    /// <summary>Bir aracın ya da sürücünün belgeleri.</summary>
    Task<IReadOnlyList<ComplianceDocument>> ListAsync(
        DocumentHolderType holderType, Guid holderId, bool includeArchived = false,
        CancellationToken ct = default);

    /// <summary>
    /// Belgeyi kaydeder. Aynı türden geçerli bir belge varsa arşivlenir — yenileme
    /// geçmişi silinmez ama değerlendirmede yalnızca sonuncusu kullanılır.
    /// </summary>
    Task<ComplianceDocument> UpsertAsync(
        DocumentHolderType holderType, Guid holderId, ComplianceDocumentType type,
        DateOnly issuedOn, DateOnly? expiresOn = null, string? documentNumber = null,
        string? issuingAuthority = null, Guid? fileId = null, string? notes = null,
        CancellationToken ct = default);

    /// <summary>Belgeyi arşivler; kayıt silinmez.</summary>
    Task<bool> ArchiveAsync(Guid documentId, CancellationToken ct = default);

    /// <summary>Bir aracın ya da sürücünün yola çıkabilirlik değerlendirmesi.</summary>
    Task<ReadinessCheck?> EvaluateAsync(
        DocumentHolderType holderType, Guid holderId, DateOnly? onDate = null,
        CancellationToken ct = default);

    /// <summary>Araç ve sürücüyü birlikte değerlendirir — sefer başlatmanın kapısı.</summary>
    Task<DispatchCheck> CheckDispatchAsync(
        Guid? vehicleId, Guid? driverId, DateOnly? onDate = null, CancellationToken ct = default,
        Guid? trailerId = null);

    /// <summary>
    /// Süresi dolmuş ya da yaklaşan belgeler — filo panosunun uyarı listesi.
    /// </summary>
    Task<IReadOnlyList<ExpiringDocument>> ExpiringAsync(
        int withinDays = DispatchReadiness.DefaultWarningDays, CancellationToken ct = default);
}
