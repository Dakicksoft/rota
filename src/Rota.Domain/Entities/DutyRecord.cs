using Rota.Domain.Common;
using Rota.Domain.Compliance;

namespace Rota.Domain.Entities;

/// <summary>Kaydın nereden geldiği — güvenilirliği belirler.</summary>
public enum DutySource
{
    /// <summary>Takograf verisinden aktarıldı.</summary>
    Tachograph = 0,

    /// <summary>Sürücü mobil uygulamadan işaretledi.</summary>
    Driver = 1,

    /// <summary>Operasyon elle girdi — düzeltme ya da eksik kayıt.</summary>
    Manual = 2,
}

/// <summary>
/// Sürücünün tek bir faaliyet aralığı (takograf kaydı karşılığı).
///
/// <para><b>Neden tutuluyor:</b> AETR sürelerini aşan sürücüye ve şirkete ceza kesilir,
/// kaza hâlinde sorumluluk ağırlaşır. Süre takip edilmezse ihlal ancak denetimde ortaya
/// çıkar — o noktada geriye dönüş yoktur. Kayıt sefer atamasından önce sorgulanabilmeli.</para>
/// </summary>
public sealed class DutyRecord : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid DriverId { get; private set; }

    public DutyActivity Activity { get; private set; }

    public DateTime StartedAt { get; private set; }

    /// <summary>Bitiş; devam eden faaliyette null.</summary>
    public DateTime? EndedAt { get; private set; }

    public DutySource Source { get; private set; } = DutySource.Driver;

    public Guid? VehicleId { get; private set; }
    public Guid? ManifestId { get; private set; }
    public string? Notes { get; private set; }

    private DutyRecord() { }

    public static DutyRecord Create(
        Guid driverId, DutyActivity activity, DateTime startedAt, DateTime? endedAt = null,
        DutySource source = DutySource.Driver, Guid? vehicleId = null, Guid? manifestId = null,
        string? notes = null)
    {
        if (endedAt is { } end && end < startedAt)
            throw new ArgumentException("Bitiş başlangıçtan önce olamaz.", nameof(endedAt));

        return new DutyRecord
        {
            DriverId = driverId,
            Activity = activity,
            StartedAt = startedAt,
            EndedAt = endedAt,
            Source = source,
            VehicleId = vehicleId,
            ManifestId = manifestId,
            Notes = notes?.Trim(),
        };
    }

    /// <summary>Devam eden faaliyeti kapatır.</summary>
    public bool Close(DateTime endedAt)
    {
        if (EndedAt is not null || endedAt < StartedAt) return false;

        EndedAt = endedAt;
        return true;
    }

    public bool IsOpen => EndedAt is null;

    /// <summary>
    /// Değerlendirme için aralığa çevirir. Açık kayıt verilen ana kadar sürüyor sayılır —
    /// aksi hâlde devam eden sürüş hiç sayılmaz ve sınır aşımı gözden kaçardı.
    /// </summary>
    public DutySegment ToSegment(DateTime asOf) =>
        new(Activity, StartedAt, EndedAt ?? asOf);

    public static string Label(DutySource source) => source switch
    {
        DutySource.Tachograph => "Takograf",
        DutySource.Driver => "Sürücü",
        DutySource.Manual => "Elle giriş",
        _ => source.ToString(),
    };

    /// <summary>
    /// Sürücü durumunun karşılık geldiği faaliyet; kayıt açılmaması gerekiyorsa null.
    ///
    /// <para><c>assigned</c> bilerek dışarıda: onu dispeç atıyor ve sürücü o sırada
    /// direksiyonda olabilir. Eşleseydi, görev ataması süren sürüşü kapatıp sürüş
    /// sayacını durdururdu — sınır aşımı görünmez olurdu.</para>
    ///
    /// <para><c>inactive</c> de dışarıda: pasife alınan sürücü faaliyet yapmıyor,
    /// açık kaydı kapatılmalı ama yerine yenisi açılmamalı.</para>
    /// </summary>
    public static DutyActivity? ActivityForDriverStatus(string? status) =>
        status?.Trim().ToLowerInvariant() switch
        {
            "driving" => DutyActivity.Driving,

            // Görev dışı da takograf karşılığında dinlenmedir: direksiyon başında değil.
            "resting" or "off-duty" => DutyActivity.Rest,

            "available" => DutyActivity.Availability,
            _ => null,
        };
}
