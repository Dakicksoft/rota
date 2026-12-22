using Rota.Domain.Compliance;
using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Bir sürücünün özet çalışma durumu — filo listesi için.</summary>
/// <param name="CurrentActivity">
/// Süren faaliyet; açık kayıt yoksa null. Yalnızca "açık kaydı var mı" bilgisi yetmiyordu:
/// molada olan sürücü de açık kayıt taşır ve ekranda "görevde" görünürdü.
/// </param>
public sealed record DriverHoursSummary(
    Guid DriverId, string DriverName, DrivingHoursStatus Status, DutyActivity? CurrentActivity)
{
    public bool HasOpenRecord => CurrentActivity is not null;

    /// <summary>Fiilen çalışıyor mu — mola ve hazır bulunma görev değildir.</summary>
    public bool OnDuty =>
        CurrentActivity is DutyActivity.Driving or DutyActivity.OtherWork;
}

/// <summary>
/// Sürücü çalışma-dinlenme takibi.
///
/// <para><b>Neden servis:</b> kural motoru saf ama beslenmesi gerekiyor. Açık kayıt
/// (devam eden sürüş) değerlendirme anına kadar sürüyor sayılmalı, yoksa devam eden
/// ihlal görünmez.</para>
/// </summary>
public interface IDrivingHoursService
{
    /// <summary>Sürücünün verilen andaki durumu; sürücü yoksa null.</summary>
    Task<DrivingHoursStatus?> EvaluateAsync(
        Guid driverId, DateTime? asOf = null, CancellationToken ct = default);

    /// <summary>Tüm sürücülerin özeti — mola gerekenler önce.</summary>
    Task<IReadOnlyList<DriverHoursSummary>> FleetAsync(
        DateTime? asOf = null, CancellationToken ct = default);

    /// <summary>
    /// Faaliyet başlatır. Sürücünün açık kaydı varsa önce kapatılır — iki faaliyet aynı
    /// anda süremez. Süren faaliyet zaten aynıysa kayıt bölünmez, mevcut kayıt döner.
    /// </summary>
    Task<DutyRecord> StartActivityAsync(
        Guid driverId, DutyActivity activity, DateTime? at = null,
        DutySource source = DutySource.Driver, Guid? vehicleId = null,
        Guid? manifestId = null, CancellationToken ct = default);

    /// <summary>Açık faaliyeti kapatır.</summary>
    /// <param name="manifestId">Verilirse yalnızca o sefere bağlı kayıt kapanır.</param>
    Task<bool> CloseActivityAsync(
        Guid driverId, DateTime? at = null, Guid? manifestId = null,
        CancellationToken ct = default);

    /// <summary>Geçmişe dönük kayıt girer ya da düzeltir.</summary>
    Task<DutyRecord> RecordAsync(
        Guid driverId, DutyActivity activity, DateTime startedAt, DateTime endedAt,
        DutySource source = DutySource.Manual, string? notes = null,
        CancellationToken ct = default);

    /// <summary>Sürücünün kayıtları — çalışma çizelgesi ekranı için.</summary>
    Task<IReadOnlyList<DutyRecord>> ListAsync(
        Guid driverId, DateTime from, DateTime to, CancellationToken ct = default);
}
