using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Aracın fiziksel türü.</summary>
public enum VehicleUnitType
{
    /// <summary>Tek parça kamyon/kamyonet — kasa şasiye sabit.</summary>
    Rigid = 0,

    /// <summary>Çekici — kendi kasası yok, dorse çeker.</summary>
    Tractor = 1,

    /// <summary>Dorse/römork — motoru yok, çekiciye bağlanır. Ayrı plaka, ayrı muayene.</summary>
    Trailer = 2,
}

/// <summary>
/// Çekici–dorse eşleşmesi (drop &amp; hook).
///
/// <para><b>Neden tarih aralıklı:</b> bir çekici gün içinde birkaç dorse çeker; dorse
/// müşteride bırakılır (drop), çekici başka dorseyi alır (hook). "Hangi dorse şu an
/// nerede" ve "bu sefer hangi dorseyle yapıldı" soruları ancak zaman aralığıyla
/// cevaplanır — tek bir <c>CurrentTrailerId</c> alanı geçmişi silerdi ve e-İrsaliyedeki
/// dorse plakası sonradan doğrulanamazdı.</para>
/// </summary>
public sealed class VehicleCoupling : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid TractorId { get; private set; }
    public Guid TrailerId { get; private set; }

    public DateTime AttachedAt { get; private set; }

    /// <summary>Ayrılma anı; boşsa bağlantı hâlâ sürüyor.</summary>
    public DateTime? DetachedAt { get; private set; }

    /// <summary>Bağlantının yapıldığı sefer — dorse plakası belgeye buradan yazılır.</summary>
    public Guid? ManifestId { get; private set; }

    public string? Notes { get; private set; }

    private VehicleCoupling() { }

    public static VehicleCoupling Create(
        Guid tractorId, Guid trailerId, DateTime attachedAt,
        Guid? manifestId = null, string? notes = null)
    {
        if (tractorId == trailerId)
            throw new ArgumentException("Araç kendisine bağlanamaz.", nameof(trailerId));

        return new VehicleCoupling
        {
            TractorId = tractorId,
            TrailerId = trailerId,
            AttachedAt = attachedAt,
            ManifestId = manifestId,
            Notes = notes?.Trim(),
        };
    }

    public bool IsActive => DetachedAt is null;

    /// <summary>Bağlantıyı sonlandırır. Ayrılma bağlanmadan önce olamaz.</summary>
    public bool Detach(DateTime at, string? notes = null)
    {
        if (DetachedAt is not null || at < AttachedAt) return false;

        DetachedAt = at;
        if (!string.IsNullOrWhiteSpace(notes)) Notes = notes.Trim();
        return true;
    }

    /// <summary>Bağlantı verilen anda geçerli miydi.</summary>
    public bool CoversInstant(DateTime instant) =>
        AttachedAt <= instant && (DetachedAt is null || DetachedAt >= instant);
}
