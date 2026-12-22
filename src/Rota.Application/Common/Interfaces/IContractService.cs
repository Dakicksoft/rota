using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>İşlemin sonucu; başarısızsa gerekçesi.</summary>
public sealed record ContractResult(bool Success, string? Error = null)
{
    public static ContractResult Ok { get; } = new(true);
    public static ContractResult Fail(string error) => new(false, error);
}

/// <summary>Dikkat isteyen sözleşme.</summary>
/// <param name="NoticeDeadline">Fesih bildirimi için son gün; uzamayan sözleşmede null.</param>
public sealed record ContractAlert(
    Guid ContractId, string Number, string Title, string PartyName, ContractKind Kind,
    DateOnly? EndsOn, int? DaysToExpiry, bool AutoRenews, DateOnly? NoticeDeadline,
    bool NoticeDeadlinePassed);

/// <summary>
/// Sözleşme yönetimi.
///
/// <para><b>Neden servis:</b> "bu müşteriye hangi fiyat uygulanır" sorusu tarifeye değil
/// sözleşmeye bakarak cevaplanır — süresi dolmuş sözleşmenin tarifesi geçerli değildir.
/// Kendiliğinden uzama ve fesih bildirim süresi de tek yerde hesaplanmalı.</para>
/// </summary>
public interface IContractService
{
    Task<Contract> CreateAsync(
        string title, ContractKind kind, Guid partyId, DateOnly startsOn,
        DateOnly? endsOn = null, bool autoRenews = false, int renewalMonths = 12,
        Guid? freightTariffId = null, IReadOnlyDictionary<ContractTermType, long>? terms = null,
        string? notes = null, CancellationToken ct = default);

    Task<ContractResult> ActivateAsync(Guid contractId, CancellationToken ct = default);

    Task<ContractResult> TerminateAsync(
        Guid contractId, string reason, CancellationToken ct = default);

    /// <summary>Kendiliğinden uzatır; şartı olmayan sözleşmede reddeder.</summary>
    Task<ContractResult> RenewAsync(Guid contractId, CancellationToken ct = default);

    /// <summary>Şartı ekler ya da değerini günceller.</summary>
    Task<ContractResult> SetTermAsync(
        Guid contractId, ContractTermType type, long value, CancellationToken ct = default);

    /// <summary>Bir carinin verilen gündeki yürürlükteki sözleşmesi; yoksa null.</summary>
    Task<Contract?> EffectiveForAsync(
        Guid partyId, ContractKind kind, DateOnly? onDate = null, CancellationToken ct = default);

    /// <summary>
    /// Sözleşmenin bir şartının değeri; şart tanımlı değilse null. Ücretsiz bekleme
    /// süresi gibi operasyonu bağlayan değerler buradan okunur.
    /// </summary>
    Task<long?> TermValueAsync(
        Guid contractId, ContractTermType type, CancellationToken ct = default);

    /// <summary>
    /// Süresi yaklaşan sözleşmeler ve fesih bildirim tarihi geçenler.
    /// </summary>
    Task<IReadOnlyList<ContractAlert>> ExpiringAsync(
        int withinDays = 60, CancellationToken ct = default);

    /// <summary>Süresi geçmiş yürürlükteki sözleşmeleri kapatır; uzayanları uzatır.</summary>
    Task<(int Expired, int Renewed)> ProcessExpiriesAsync(CancellationToken ct = default);
}
