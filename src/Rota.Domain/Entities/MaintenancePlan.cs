using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Km ve/veya süre bazlı periyodik bakım planı.
///
/// <para><b>Neden gerekli:</b> bakım yalnızca tekil iş emri düzeyindeydi; "30.000 km'de
/// yağ bakımı" gibi bir tetik yoktu. Kilometre verisi zaten toplanıyordu ama
/// kullanılmıyordu. Periyodik bakımı takvimde tutmak, atlanan bakım demektir: atlanan
/// yağ bakımı motor, atlanan fren bakımı kaza.</para>
///
/// <para>İki ölçüt birlikte çalışır ve <b>hangisi önce dolarsa</b> bakım gelir: az
/// çalışan araçta süre, çok çalışanda kilometre öne geçer. Yalnızca birine bakmak
/// filonun bir yarısını ihmal etmek olurdu.</para>
/// </summary>
public sealed class MaintenancePlan : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid VehicleId { get; private set; }

    /// <summary>Bakımın adı (<c>Yağ ve filtre</c>, <c>Fren balatası</c>).</summary>
    public string Name { get; private set; } = null!;

    /// <summary>Kilometre aralığı; sıfır ise km ölçütü kullanılmaz.</summary>
    public int IntervalKm { get; private set; }

    /// <summary>Gün aralığı; sıfır ise süre ölçütü kullanılmaz.</summary>
    public int IntervalDays { get; private set; }

    /// <summary>Son bakımın yapıldığı kilometre.</summary>
    public int LastServiceKm { get; private set; }

    public DateOnly? LastServiceOn { get; private set; }

    /// <summary>Bakım bu kadar km kala uyarı verilir.</summary>
    public int WarnBeforeKm { get; private set; } = 1_000;

    /// <summary>Bakım bu kadar gün kala uyarı verilir.</summary>
    public int WarnBeforeDays { get; private set; } = 14;

    public bool IsActive { get; private set; } = true;

    public string? Notes { get; private set; }

    private MaintenancePlan() { }

    public static MaintenancePlan Create(
        Guid vehicleId, string name, int intervalKm = 0, int intervalDays = 0,
        int lastServiceKm = 0, DateOnly? lastServiceOn = null,
        int warnBeforeKm = 1_000, int warnBeforeDays = 14, string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (intervalKm <= 0 && intervalDays <= 0)
            throw new ArgumentException(
                "Bakım planı en az bir ölçüt istiyor: kilometre ya da gün aralığı.", nameof(intervalKm));

        return new MaintenancePlan
        {
            PublicId = PublicIdGenerator.New("mplan"),
            VehicleId = vehicleId,
            Name = name.Trim(),
            IntervalKm = Math.Max(0, intervalKm),
            IntervalDays = Math.Max(0, intervalDays),
            LastServiceKm = Math.Max(0, lastServiceKm),
            LastServiceOn = lastServiceOn,
            WarnBeforeKm = Math.Max(0, warnBeforeKm),
            WarnBeforeDays = Math.Max(0, warnBeforeDays),
            Notes = notes?.Trim(),
        };
    }

    /// <summary>Bakımın beklendiği kilometre; km ölçütü yoksa null.</summary>
    public int? DueAtKm => IntervalKm > 0 ? LastServiceKm + IntervalKm : null;

    /// <summary>Bakımın beklendiği tarih; süre ölçütü yoksa null.</summary>
    public DateOnly? DueOn =>
        IntervalDays > 0 && LastServiceOn is { } last ? last.AddDays(IntervalDays) : null;

    /// <summary>
    /// Planın o andaki durumu. Km ve süre ölçütlerinden <b>hangisi önce dolarsa</b> o
    /// belirleyicidir.
    /// </summary>
    public MaintenanceDue Evaluate(int currentKm, DateOnly today)
    {
        if (!IsActive) return MaintenanceDue.NotDue;

        var kmRemaining = DueAtKm is { } dueKm ? dueKm - currentKm : (int?)null;
        var daysRemaining = DueOn is { } dueOn ? dueOn.DayNumber - today.DayNumber : (int?)null;

        var overdue = kmRemaining is < 0 || daysRemaining is < 0;
        if (overdue) return MaintenanceDue.Overdue;

        var soon = (kmRemaining is { } km && km <= WarnBeforeKm)
                   || (daysRemaining is { } days && days <= WarnBeforeDays);

        return soon ? MaintenanceDue.Soon : MaintenanceDue.NotDue;
    }

    /// <summary>Bakım yapıldı; sayaç sıfırlanır.</summary>
    public void RecordService(int atKm, DateOnly on)
    {
        // Kilometre geri gitmez: yanlış girilen düşük değer planı sonsuza kadar
        // "vadesi geçmiş" gösterirdi.
        LastServiceKm = Math.Max(LastServiceKm, atKm);
        LastServiceOn = on;
    }

    public void SetActive(bool isActive) => IsActive = isActive;
}

/// <summary>Bakımın aciliyeti.</summary>
public enum MaintenanceDue
{
    NotDue = 0,
    Soon = 1,
    Overdue = 2,
}
