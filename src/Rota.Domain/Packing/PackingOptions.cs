namespace Rota.Domain.Packing;

/// <summary>Planın neyi öncelediği — kullanıcı ödünleşimi kendisi seçer.</summary>
public enum LoadingMode
{
    /// <summary>Durak sırası: geç teslim edilecek yük içeride, ilk teslim kapıda (LIFO).</summary>
    Route = 0,

    /// <summary>Durak sırasına ek olarak aynı siparişin yükleri art arda, blok hâlinde yüklenir.</summary>
    OrderBlocks = 1,

    /// <summary>Durak sırası yok sayılır; yalnız doluluk. Tek teslim noktalı yükler için.</summary>
    MaxFill = 2,
}

/// <summary>Durak sırası kuralı ne kadar katı uygulanır?</summary>
public enum RouteStrictness
{
    /// <summary>Sırayı bozacak parça yüklenmez; sığmayan olarak raporlanır.</summary>
    Strict = 0,

    /// <summary>
    /// Önce sıraya uyularak yerleştirilir; sığmayanlar ikinci geçişte sırayı bozma pahasına
    /// yerleştirilir. Bozulan teslim sayısı planda gösterilir.
    /// </summary>
    Soft = 1,
}

/// <summary>Motor daha sıkı yerleşim için ne kadar arasın? Süre ile doluluk arasındaki ödünleşim.</summary>
public enum SearchDepth
{
    /// <summary>Sunucudaki olağan arama bütçesi.</summary>
    Balanced = 0,

    /// <summary>Yalnız hazır sıralamalar denenir; yanıt hemen gelir.</summary>
    Fast = 1,

    /// <summary>Dengeli aramanın tamamı ve üstüne daha uzun aramalar; sonuç dengeliden kötü olamaz.</summary>
    Deep = 2,
}

/// <summary>
/// Planlama seçenekleri. Plana kaydedilir; elle taşımalar da aynı seçeneklerle doğrulanır.
/// </summary>
public sealed record PackingOptions
{
    public const double DefaultMinSupportRatio = 0.9;
    public const double LowestMinSupportRatio = 0.5;
    public const int MaxGapMm = 200;

    /// <summary>Üstteki parçanın tabanının en az ne kadarı alttaki yüzeylerce taşınmalı (0,5–1).</summary>
    public double MinSupportRatio { get; init; } = DefaultMinSupportRatio;

    /// <summary>Yan yana parçalar arasında bırakılacak boşluk (mm) — sargı, köşebent, el payı.</summary>
    public int GapMm { get; init; }

    public LoadingMode Mode { get; init; } = LoadingMode.Route;

    public RouteStrictness RouteStrictness { get; init; } = RouteStrictness.Strict;

    public SearchDepth SearchDepth { get; init; } = SearchDepth.Balanced;

    /// <summary>Aynı yükün çok sayıda denendiği yerler (karşılaştırma, palet içi) için derin aramasız hâli.</summary>
    public PackingOptions WithoutDeepSearch() =>
        SearchDepth == SearchDepth.Deep ? this with { SearchDepth = SearchDepth.Balanced } : this;

    public static PackingOptions Default { get; } = new();

    /// <summary>Durak sırası denetimi bu planda uygulanır mı?</summary>
    public bool EnforcesRoute => Mode != LoadingMode.MaxFill;

    /// <summary>Değerleri izin verilen aralığa çeker; dışarıdan gelen girdi buradan geçer.</summary>
    public PackingOptions Normalized() => this with
    {
        MinSupportRatio = double.IsFinite(MinSupportRatio)
            ? Math.Clamp(MinSupportRatio, LowestMinSupportRatio, 1.0)
            : DefaultMinSupportRatio,
        GapMm = Math.Clamp(GapMm, 0, MaxGapMm),
        SearchDepth = Enum.IsDefined(SearchDepth) ? SearchDepth : SearchDepth.Balanced,
    };
}
