namespace Rota.Domain.Packing;

/// <summary>Boş palet: dış ölçüler, dara ve taşıma sınırı.</summary>
/// <param name="HeightMm">Boş paletin yüksekliği; yük bunun üstünde başlar.</param>
/// <param name="MaxLoadKg">Paletin taşıyabileceği azami yük (dara hariç).</param>
public sealed record PalletType(
    string Code, string Name, int LengthMm, int WidthMm, int HeightMm, double TareKg, int MaxLoadKg);

/// <summary>
/// Yaygın palet standartları. Dış ölçüler standarttan gelir; dara ve taşıma sınırı tipik
/// değerlerdir, üreticiye göre değişir.
/// </summary>
public static class PalletStandards
{
    public const string Auto = "Auto";
    public const string Custom = "Custom";

    public static IReadOnlyList<PalletType> All { get; } =
    [
        new("EUR1", "EUR 1 (800×1200)", 1_200, 800, 144, 25, 1_500),
        new("EUR2", "EUR 2 (1200×1000)", 1_200, 1_000, 162, 33, 1_250),
        new("EUR6", "EUR 6 yarım (800×600)", 800, 600, 144, 10, 500),
        new("QTR", "Çeyrek (600×400)", 600, 400, 144, 5, 250),
        new("IND", "Endüstriyel (1200×1000)", 1_200, 1_000, 144, 28, 1_500),
        new("GMA", "GMA Amerika (1219×1016)", 1_219, 1_016, 141, 20, 1_130),
        new("T11", "T11 Asya (1100×1100)", 1_100, 1_100, 144, 27, 1_000),
        new("AU", "Avustralya (1165×1165)", 1_165, 1_165, 150, 35, 2_000),
    ];

    public static PalletType? Find(string? code) =>
        All.FirstOrDefault(p => string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Hangi koliler aynı paleti paylaşabilir?</summary>
public enum PalletSharing
{
    /// <summary>Aynı durağın kolileri birlikte; farklı durakların yükü karışmaz.</summary>
    ByStop = 0,

    /// <summary>Her sipariş kendi paletinde.</summary>
    ByOrder = 1,

    /// <summary>Hepsi karışabilir; palet en erken teslim edilecek kolinin durağına göre yüklenir.</summary>
    Mixed = 2,
}

/// <summary>Kolilerin araçtan önce palete dizilmesi için seçenekler.</summary>
public sealed record PalletizingOptions
{
    public const int MaxOverhangMm = 50;

    /// <summary>Standart kodu, <see cref="PalletStandards.Auto"/> ya da <see cref="PalletStandards.Custom"/>.</summary>
    public string TypeCode { get; init; } = PalletStandards.Auto;

    public PalletType? CustomType { get; init; }

    /// <summary>Palet dahil azami yükseklik (mm).</summary>
    public int MaxHeightMm { get; init; } = 1_800;

    /// <summary>Palet başına azami yük (kg, dara hariç); null ise paletin kendi sınırı.</summary>
    public int? MaxLoadKg { get; init; }

    /// <summary>Yükün paletin her kenarından taşabileceği pay (mm).</summary>
    public int OverhangMm { get; init; }

    public PalletSharing Sharing { get; init; } = PalletSharing.ByStop;

    /// <summary>Dolu paletler en fazla kaç kat dizilir (1 ya da 2).</summary>
    public int StackTiers { get; init; } = 1;

    /// <summary>Değerleri izin verilen aralığa çeker; bilinmeyen palet tipi otomatiğe döner.</summary>
    public PalletizingOptions Normalized()
    {
        var custom = CustomType is { } c && TypeCode == PalletStandards.Custom
            ? new PalletType(
                PalletStandards.Custom, "Özel palet", Math.Clamp(c.LengthMm, 200, 3_000), Math.Clamp(c.WidthMm, 200, 3_000),
                Math.Clamp(c.HeightMm, 0, 500), double.IsFinite(c.TareKg) ? Math.Clamp(c.TareKg, 0, 500) : 0,
                Math.Clamp(c.MaxLoadKg, 1, 10_000))
            : null;

        return this with
        {
            TypeCode = custom?.Code ?? PalletStandards.Find(TypeCode)?.Code ?? PalletStandards.Auto,
            CustomType = custom,
            MaxHeightMm = Math.Clamp(MaxHeightMm, 300, 3_500),
            MaxLoadKg = MaxLoadKg is > 0 ? MaxLoadKg : null,
            OverhangMm = Math.Clamp(OverhangMm, 0, MaxOverhangMm),
            StackTiers = Math.Clamp(StackTiers, 1, 2),
        };
    }

    /// <summary>Seçili tip; otomatikse null.</summary>
    public PalletType? FixedType => CustomType ?? PalletStandards.Find(TypeCode);
}

/// <summary>Palet üstündeki koli; konum, palet yükünün dış köşesinden ve yerden (mm).</summary>
public sealed record PalletItem(
    string Label, string? Sku, Guid? ParcelId, Guid? OrderId, int? DeliverySequence,
    int X, int Y, int Z, int LengthMm, int WidthMm, int HeightMm, double WeightKg)
{
    /// <summary>Planlama sırasında kolinin geldiği kalem; plana yazılmaz.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid SourceId { get; init; }
}

/// <summary>
/// Dolu palet. Planla birlikte dondurulur; araçtaki kutusu <c>LoadPlanItem.PalletNumber</c> ile
/// buraya bağlanır.
/// </summary>
/// <param name="LengthMm">Yük taşması dahil dış boy.</param>
/// <param name="HeightMm">Palet dahil toplam yükseklik.</param>
/// <param name="FillPercent">Kullanılabilir palet hacminin doluluğu.</param>
/// <param name="CanCarryPallet">Üstü düz ve sağlam; üzerine dolu palet konabilir.</param>
public sealed record PalletLoad(
    int Number, PalletType Type, int LengthMm, int WidthMm, int HeightMm,
    double LoadKg, double GrossKg, double FillPercent, bool CanCarryPallet,
    Guid? OrderId, int? DeliverySequence, IReadOnlyList<PalletItem> Items)
{
    /// <summary>Etikette ve planda görünen palet kodu.</summary>
    public string Code => $"PLT-{Number:000}";
}
