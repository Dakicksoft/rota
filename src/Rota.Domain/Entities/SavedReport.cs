using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Kaydedilmiş rapor — yöneticinin doğal dille sorup beğendiği bir sorgunun kalıcı hâli.
///
/// <para><b>Saklanan şey soru değil sorgu tarifidir:</b> <see cref="Spec"/> alanı, modelin
/// üretip sunucunun doğruladığı yapılandırılmış sorguyu (veri kümesi, süzgeç, kırılım, ölçü)
/// tutar. Rapor yeniden çalıştırıldığında model tekrar çağrılmaz — aynı tarif aynı sonucu verir
/// ve maliyet oluşmaz. Sorunun kendisi (<see cref="Question"/>) yalnızca kullanıcı raporu
/// listede tanısın diye saklanır.</para>
///
/// <para><b>Tarih aralığı göreli tutulur:</b> tarif "bu hafta" der, "17–23 Ağustos" demez.
/// Aksi hâlde panele sabitlenen bir kart bir hafta sonra eski veriyi göstermeye devam ederdi.</para>
/// </summary>
public sealed class SavedReport : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Raporu kaydeden kullanıcı.</summary>
    public Guid UserId { get; private set; }

    public string Title { get; private set; } = null!;

    /// <summary>Raporu doğuran doğal dil sorusu — listede raporu tanımak için.</summary>
    public string? Question { get; private set; }

    /// <summary>Doğrulanmış sorgu tarifi (jsonb). Yeniden çalıştırmanın tek girdisi budur.</summary>
    public string Spec { get; private set; } = null!;

    /// <summary>Veri kümesi anahtarı — izin kontrolü çalıştırmadan önce buradan yapılır.</summary>
    public string Dataset { get; private set; } = null!;

    /// <summary>Grafik türü (table | bar | line | pie | donut).</summary>
    public string Chart { get; private set; } = "table";

    /// <summary>Kontrol paneline sabitlenmiş mi?</summary>
    public bool IsPinned { get; private set; }

    /// <summary>
    /// Şirketteki diğer kullanıcılara açık mı?
    ///
    /// <para>Paylaşmak yetki genişletmesi değildir: raporu açan kişinin veri kümesi iznine
    /// yine bakılır, izni yoksa rapor listede görünse de çalışmaz.</para>
    /// </summary>
    public bool IsShared { get; private set; }

    /// <summary>Panele sabitlenmiş kartların sırası.</summary>
    public int SortOrder { get; private set; }

    public DateTime? LastRunAt { get; private set; }

    private SavedReport() { }

    public static SavedReport Create(
        Guid userId, string title, string dataset, string spec,
        string? question = null, string chart = "table", bool isShared = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataset);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec);

        return new SavedReport
        {
            PublicId = PublicIdGenerator.New("report"),
            UserId = userId,
            Title = title.Trim(),
            Dataset = dataset.Trim(),
            Spec = spec,
            Question = question?.Trim(),
            Chart = string.IsNullOrWhiteSpace(chart) ? "table" : chart.Trim().ToLowerInvariant(),
            IsShared = isShared,
        };
    }

    public void Rename(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        Title = title.Trim();
    }

    public void SetChart(string chart) =>
        Chart = string.IsNullOrWhiteSpace(chart) ? "table" : chart.Trim().ToLowerInvariant();

    public void Pin(int sortOrder = 0)
    {
        IsPinned = true;
        SortOrder = sortOrder;
    }

    public void Unpin()
    {
        IsPinned = false;
        SortOrder = 0;
    }

    public void SetShared(bool shared) => IsShared = shared;

    public void Touch(DateTime at) => LastRunAt = at;
}
