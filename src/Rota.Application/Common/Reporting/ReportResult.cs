namespace Rota.Application.Common.Reporting;

/// <summary>
/// Sütun değerinin anlamı — biçimlendirmenin tek doğruluk kaynağı.
///
/// <para>Ham sayı taşınır, biçimlenmiş metin değil: aynı sonuç hem tabloda, hem grafikte,
/// hem Excel'de kullanılıyor ve her biri farklı biçim istiyor. Ölçek dönüşümünü
/// (kuruş → TL, binde → adet, metre → km) istemci yapar; sunucu ne olduğunu söyler.</para>
/// </summary>
public enum ReportValueKind
{
    Text = 0,

    /// <summary>Düz sayı — adet, oran değil.</summary>
    Number = 1,

    /// <summary>Kuruş. Gösterimde 100'e bölünür.</summary>
    Money = 2,

    /// <summary>Binde tutulan miktar. Gösterimde 1000'e bölünür.</summary>
    Quantity = 3,

    /// <summary>Zaman ekseni değeri.</summary>
    Date = 4,

    /// <summary>Yüzde (0–100).</summary>
    Percent = 5,

    /// <summary>Metre. Gösterimde kilometreye çevrilir.</summary>
    Distance = 6,

    /// <summary>Saniye. Gösterimde saat/dakikaya çevrilir.</summary>
    Duration = 7,
}

/// <summary>Sonuç tablosunun bir sütunu.</summary>
/// <param name="Key">Makine anahtarı (boyut ya da ölçü adı).</param>
/// <param name="Label">Kullanıcıya gösterilen Türkçe başlık.</param>
/// <param name="Kind">Değerin anlamı — biçimlendirme buradan çözülür.</param>
/// <param name="IsMeasure">Ölçü sütunu mu? Grafikte seri, tabloda sağa yaslı.</param>
public sealed record ReportColumn(string Key, string Label, ReportValueKind Kind, bool IsMeasure);

/// <summary>
/// Rapor sonucu — tablo ve grafik aynı veriden üretilir.
///
/// <para><see cref="Rows"/> satırları <see cref="Columns"/> ile aynı sırada değer taşır.
/// Sözlük yerine dizi kullanılıyor: yüzlerce satırda tekrar eden anahtar adları hem ağa
/// hem WASM tarafındaki ayrıştırmaya gereksiz yük bindiriyordu.</para>
/// </summary>
public sealed record ReportResult(
    bool Success,
    string Dataset = "",
    string Title = "",
    IReadOnlyList<ReportColumn>? Columns = null,
    IReadOnlyList<IReadOnlyList<object?>>? Rows = null,
    string Chart = ReportCharts.Table,
    string? Summary = null,
    string? RangeLabel = null,
    bool Truncated = false,
    string? ErrorMessage = null)
{
    public static ReportResult Failure(string message) => new(false, ErrorMessage: message);

    public IReadOnlyList<ReportColumn> SafeColumns => Columns ?? [];
    public IReadOnlyList<IReadOnlyList<object?>> SafeRows => Rows ?? [];
}

/// <summary>Katalogdaki bir alan (boyut ya da ölçü) — UI'da ve model prompt'unda listelenir.</summary>
/// <param name="Values">Alanın alabileceği değerler — sabit bir kümesi varsa. Modele ve
/// arayüze bu liste veriliyor: süzgeç değerini tahmin etmek yerine listeden seçmek,
/// "Teslim" yerine "dropoff" yazıp boş sonuç almanın önüne geçiyor.</param>
public sealed record ReportFieldInfo(
    string Key, string Label, ReportValueKind Kind, string? Hint = null, IReadOnlyList<string>? Values = null);

/// <summary>
/// Katalogdaki bir veri kümesi. <see cref="RequiredPermission"/> olmadan küme ne modele
/// tanıtılır ne de çalıştırılır — yetkilendirme prompt'a bırakılmaz.
/// </summary>
public sealed record ReportDatasetInfo(
    string Key,
    string Label,
    string Description,
    string RequiredPermission,
    IReadOnlyList<ReportFieldInfo> Dimensions,
    IReadOnlyList<ReportFieldInfo> Measures,
    IReadOnlyList<ReportFieldInfo> DateFields,
    string? DefaultDateField,
    string? DefaultMeasure);
