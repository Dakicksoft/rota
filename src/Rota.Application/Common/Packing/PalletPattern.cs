using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;

namespace Rota.Application.Common.Packing;

/// <summary>
/// Aynı koliden oluşan palet için dört bloklu kat deseni: köşelerde iki yönde dizilmiş dört blok.
/// Genel amaçlı motor koliyi tek yönde başlatıp sürdürdüğü için bu desenleri kaçırır (800×1200
/// palete 400×300 koliden 8 yerine 6 koyar). Katlar üst üste aynıdır; her koli tam destekli durur.
/// </summary>
public static class PalletPattern
{
    /// <summary>Deseni aranacak en fazla kat adedi karesi; çok küçük kolilerde arama uzamasın.</summary>
    private const int MaxSplits = 400;

    /// <summary>Yalnız bu koliyle doldurulmuş palet; desen kurulamıyorsa boş liste.</summary>
    public static IReadOnlyList<PlacedItem> Fill(CargoItemInput item, int available, CargoBaySpec spec)
    {
        // Üstüne yük sınırı olan koli için kat sayısı motorun işidir.
        if (item.StackingRule != StackingRule.Stackable || !item.Dimensions.IsValid) return [];

        var (length, width, height) = (item.Dimensions.LengthMm, item.Dimensions.WidthMm, item.Dimensions.HeightMm);
        var canTurn = item.AllowedRotations.HasFlag(AllowedRotations.RotateXY);
        var layer = BestLayer(spec.Bay.LengthMm, spec.Bay.WidthMm, length, width, canTurn);
        if (layer.Count == 0) return [];

        var layers = Math.Min(spec.Bay.HeightMm / height, item.MaxStackCount ?? int.MaxValue);
        var byWeight = item.WeightKg > 0 ? (int)(spec.MaxPayloadKg / item.WeightKg + 1e-9) : int.MaxValue;
        var count = Math.Min(Math.Min(available, byWeight), layers * layer.Count);

        return Enumerable.Range(0, count).Select(n =>
        {
            var spot = layer[n % layer.Count];
            return new PlacedItem(
                item.Id, item.Label, new Position3D(spot.X, spot.Y, n / layer.Count * height),
                new Dimensions3D(spot.Length, spot.Width, height), item.WeightKg, n, Sku: item.Sku,
                StackingRule: item.StackingRule, AllowedRotations: item.AllowedRotations);
        }).ToList();
    }

    private readonly record struct Spot(int X, int Y, int Length, int Width);

    private static List<Spot> BestLayer(int bayLength, int bayWidth, int length, int width, bool canTurn)
    {
        if (canTurn && length == width) canTurn = false;

        int maxColumns = bayLength / length, maxRows = bayWidth / width;
        if (!canTurn || (long)(maxColumns + 1) * (maxRows + 1) > MaxSplits)
            return Best(Block(0, 0, maxColumns, maxRows, length, width),
                canTurn ? Block(0, 0, bayLength / width, bayWidth / length, width, length) : []);

        var bestCount = 0;
        (int C1, int R1, int C3, int R3) best = default;

        // 1 (sol alt) ve 3 (sağ üst) koliyi düz, 2 (sağ alt) ve 4 (sol üst) çevrilmiş dizer.
        for (var c1 = 0; c1 <= maxColumns; c1++)
        {
            for (var r1 = 0; r1 <= maxRows; r1++)
            {
                for (var c3 = 0; c3 <= maxColumns; c3++)
                {
                    for (var r3 = 0; r3 <= maxRows; r3++)
                    {
                        if (c1 * r1 == 0 && (c1 | r1) != 0 || c3 * r3 == 0 && (c3 | r3) != 0) continue;
                        if ((c1 + c3) * length > bayLength && (r1 + r3) * width > bayWidth) continue;

                        var (c2, r2, c4, r4) = Turned(c1, r1, c3, r3);
                        var count = c1 * r1 + c2 * r2 + c3 * r3 + c4 * r4;
                        if (count <= bestCount) continue;
                        bestCount = count;
                        best = (c1, r1, c3, r3);
                    }
                }
            }
        }

        if (bestCount == 0) return [];

        var (b2, s2, b4, s4) = Turned(best.C1, best.R1, best.C3, best.R3);
        return
        [
            .. Block(0, 0, best.C1, best.R1, length, width),
            .. Block(bayLength - b2 * width, 0, b2, s2, width, length),
            .. Block(0, bayWidth - s4 * length, b4, s4, width, length),
            .. Block(bayLength - best.C3 * length, bayWidth - best.R3 * width, best.C3, best.R3, length, width),
        ];

        // Çevrilmiş iki blok, kalan boşluğa sığdığı kadar; birbirine girerlerse küçüğü bırakılır.
        (int C2, int R2, int C4, int R4) Turned(int c1, int r1, int c3, int r3)
        {
            int c2 = (bayLength - c1 * length) / width, r2 = (bayWidth - r3 * width) / length;
            int c4 = (bayLength - c3 * length) / width, r4 = (bayWidth - r1 * width) / length;
            if ((c2 + c4) * width <= bayLength || (r2 + r4) * length <= bayWidth) return (c2, r2, c4, r4);
            return c2 * r2 >= c4 * r4 ? (c2, r2, 0, 0) : (0, 0, c4, r4);
        }
    }

    private static List<Spot> Best(List<Spot> a, List<Spot> b) => b.Count > a.Count ? b : a;

    private static List<Spot> Block(int x, int y, int columns, int rows, int length, int width) =>
    [
        .. from row in Enumerable.Range(0, rows)
           from column in Enumerable.Range(0, columns)
           select new Spot(x + column * length, y + row * width, length, width),
    ];
}
