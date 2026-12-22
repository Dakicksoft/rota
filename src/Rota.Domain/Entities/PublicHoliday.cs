using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Resmî tatilin kaynağı — hangi tatilin her yıl otomatik kurulabileceğini belirler.</summary>
public enum HolidayKind
{
    /// <summary>
    /// Tarihi sabit ulusal bayram (1 Ocak, 23 Nisan, 1 Mayıs…). Her yıl aynı güne düşer,
    /// kendiliğinden kurulabilir.
    /// </summary>
    National = 0,

    /// <summary>
    /// Dinî bayram (Ramazan, Kurban). Hicrî takvime bağlı olduğu için tarihi her yıl
    /// kayar ve <b>elle girilmek zorundadır</b> — tahmin edilen bir tarih, yanlış izin
    /// hesabı ve yanlış fazla mesai demektir.
    /// </summary>
    Religious = 1,

    /// <summary>Şirketin kendi tatili (idari izin, yerel kutlama).</summary>
    Company = 2,
}

/// <summary>
/// Resmî tatil günü.
///
/// <para><b>Neden gerekli:</b> izin gün sayısı yalnızca hafta sonlarını atlıyordu. Resmî
/// tatile denk gelen izin günü çalışanın hakkından düşülmemeli (İş Kanunu 56: ulusal
/// bayram ve genel tatil günleri yıllık izin süresinden sayılmaz). Sayılırsa çalışan her
/// bayramda birkaç gün izin hakkı kaybeder ve bu fark yıllar içinde birikir.</para>
///
/// <para>Arife günleri yarım gündür; yarım gün izin hesabında 0,5 gün sayılır.</para>
/// </summary>
public sealed class PublicHoliday : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public DateOnly Date { get; private set; }

    public string Name { get; private set; } = null!;

    public HolidayKind Kind { get; private set; }

    /// <summary>Arife günü — yarım gün tatil.</summary>
    public bool IsHalfDay { get; private set; }

    private PublicHoliday() { }

    public static PublicHoliday Create(
        DateOnly date, string name, HolidayKind kind = HolidayKind.National, bool isHalfDay = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new PublicHoliday
        {
            Date = date,
            Name = name.Trim(),
            Kind = kind,
            IsHalfDay = isHalfDay,
        };
    }

    public void Update(string name, bool isHalfDay)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        IsHalfDay = isHalfDay;
    }

    /// <summary>Tatilin izin hesabındaki ağırlığı: tam gün 1, arife 0,5.</summary>
    public decimal DayWeight => IsHalfDay ? 0.5m : 1m;

    public static string Label(HolidayKind kind) => kind switch
    {
        HolidayKind.National => "Ulusal bayram",
        HolidayKind.Religious => "Dinî bayram",
        HolidayKind.Company => "Şirket tatili",
        _ => kind.ToString(),
    };
}
