using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;

namespace Rota.Application.Common.Packing;

/// <summary>
/// Rampada uygulanan yükleme adımı: yükleme sırasında art arda gelen aynı kalemler (aynı ad,
/// ölçü ve durak) tek adımdır — "6 × Koli 60×40, burun tarafı, sol, zemin". Sıra numaraları
/// 3B görünümdeki kutu etiketleriyle aynıdır (birden başlar).
/// </summary>
/// <param name="Location">Adımın kasadaki yeri, yükleyicinin diliyle.</param>
public sealed record LoadingStep(
    int Number, int FirstSequence, int LastSequence, string Label, int Count,
    int? DeliverySequence, string Location);

public static class LoadingSteps
{
    public static IReadOnlyList<LoadingStep> Build(Dimensions3D bay, IReadOnlyList<PlacedItem> placed)
    {
        var steps = new List<LoadingStep>();
        var group = new List<PlacedItem>();

        void Flush()
        {
            if (group.Count == 0) return;
            steps.Add(new LoadingStep(
                steps.Count + 1,
                group[0].PackingSequence + 1, group[^1].PackingSequence + 1,
                group[0].Label, group.Count, group[0].DeliverySequence,
                Describe(bay, group)));
            group.Clear();
        }

        foreach (var item in placed.OrderBy(p => p.PackingSequence))
        {
            if (group.Count > 0 && !SameKind(group[0], item)) Flush();
            group.Add(item);
        }

        Flush();
        return steps;
    }

    private static bool SameKind(PlacedItem a, PlacedItem b) =>
        a.Label == b.Label && a.DeliverySequence == b.DeliverySequence
        && SameSize(a.OrientedDimensions, b.OrientedDimensions);

    /// <summary>Aynı kutunun yatayda çevrilmiş hâli de aynı kalemdir.</summary>
    private static bool SameSize(Dimensions3D a, Dimensions3D b) =>
        a.HeightMm == b.HeightMm && Footprint(a) == Footprint(b);

    /// <summary>Tabanın kısa ve uzun kenarı; kutunun hangi yöne baktığından bağımsızdır.</summary>
    private static (int Short, int Long) Footprint(Dimensions3D size) =>
        (Math.Min(size.LengthMm, size.WidthMm), Math.Max(size.LengthMm, size.WidthMm));

    /// <summary>Grubun kapladığı alanın kaba tarifi: boyuna bölge, enine bölge, yükseklik.</summary>
    internal static string Describe(Dimensions3D bay, IReadOnlyList<PlacedItem> group)
    {
        var minX = group.Min(p => p.Position.X);
        var maxX = group.Max(p => p.Position.X + p.OrientedDimensions.LengthMm);
        var minY = group.Min(p => p.Position.Y);
        var maxY = group.Max(p => p.Position.Y + p.OrientedDimensions.WidthMm);
        var minZ = group.Min(p => p.Position.Z);

        var midX = (minX + maxX) / 2.0 / Math.Max(1, bay.LengthMm);
        var along = midX < 1 / 3.0 ? "burun tarafı" : midX > 2 / 3.0 ? "kapı tarafı" : "kasa ortası";

        var span = (double)(maxY - minY) / Math.Max(1, bay.WidthMm);
        var midY = (minY + maxY) / 2.0 / Math.Max(1, bay.WidthMm);
        var across = span >= 0.66 ? "tam genişlik"
            : midY < 0.4 ? "sol" : midY > 0.6 ? "sağ" : "orta";

        var height = minZ == 0 ? "zemin" : $"{minZ / 10} cm yükseklikte";

        return $"{along} · {across} · {height}";
    }
}
