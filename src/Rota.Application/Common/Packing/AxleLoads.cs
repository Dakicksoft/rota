using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;

namespace Rota.Application.Common.Packing;

/// <summary>Yükün bindiği bir nokta (aks, kingpin ya da toplam).</summary>
/// <param name="Key"><c>front</c> | <c>rear</c> | <c>tractorFront</c> | <c>tractorRear</c> | <c>total</c>.</param>
/// <param name="LoadKg">Yalnız yükün bindirdiği ağırlık.</param>
/// <param name="GrossKg">Dara dahil ağırlık.</param>
/// <param name="MaxLoadKg">Yük payı sınırı; yoksa null.</param>
/// <param name="MaxGrossKg">Dara dahil sınır; yoksa null.</param>
public sealed record AxlePoint(string Key, double LoadKg, double GrossKg, int? MaxLoadKg, int? MaxGrossKg)
{
    /// <summary>Sınır aşıldı ya da nokta havaya kalkıyor (dara dahil ağırlık negatif).</summary>
    public bool IsOver => LoadKg > MaxLoadKg || GrossKg > MaxGrossKg || GrossKg < 0;
}

/// <summary>Bir dingil bölgesine düşen yük.</summary>
public sealed record AxleZoneLoad(int FromMm, int ToMm, double LoadKg, int MaxLoadKg)
{
    public bool IsOver => LoadKg > MaxLoadKg;
}

/// <summary>Aks ve bölge yüklerinin dökümü.</summary>
/// <param name="SuggestedShiftMm">
/// Sınır aşılmışsa, yükün bütün olarak kapıya doğru en az ne kadar kaydırılması her sınırı
/// sağlar; böyle bir kaydırma yoksa null.
/// </param>
public sealed record AxleReport(
    IReadOnlyList<AxlePoint> Points, IReadOnlyList<AxleZoneLoad> Zones, bool IsValid, int? SuggestedShiftMm);

/// <summary>
/// Gerçek aks geometrisiyle yük dağılımı: yükün ağırlık merkezi iki mesnet etrafında moment
/// dengesine konur. Mesnedin önünde ya da arkasında kalan yük öbürünü hafifletir; uçlara doğrusal
/// paylaştıran basit model bunu göremez.
/// </summary>
public static class AxleLoads
{
    private const int ShiftStepMm = 100;

    public static AxleReport? Compute(CargoBaySpec spec, IReadOnlyList<PlacedItem> placed)
    {
        if (spec.Axles is not { } axles) return null;

        var (points, zones) = Evaluate(spec, axles, placed, 0);
        var valid = !points.Any(p => p.IsOver) && !zones.Any(z => z.IsOver);
        return new AxleReport(points, zones, valid, valid ? null : FindShift(spec, axles, placed));
    }

    /// <summary>Bütün noktalar ve bölgeler sınır içinde mi? Motor her denemede çağırır; kaydırma aranmaz.</summary>
    public static bool IsWithinLimits(CargoBaySpec spec, IReadOnlyList<PlacedItem> placed)
    {
        if (spec.Axles is not { } axles) return true;
        var (points, zones) = Evaluate(spec, axles, placed, 0);
        return !points.Any(p => p.IsOver) && !zones.Any(z => z.IsOver);
    }

    /// <summary>Yalnız yükün mesnetlere bindirdiği ağırlık.</summary>
    public static (double FrontKg, double RearKg) Reactions(
        AxleProfile axles, IReadOnlyList<PlacedItem> placed, int shiftMm = 0)
    {
        double total = 0, moment = 0;
        foreach (var p in placed)
        {
            total += p.WeightKg;
            moment += p.WeightKg
                * (p.Position.X + shiftMm + p.OrientedDimensions.LengthMm / 2.0 - axles.FrontSupportMm);
        }

        var rear = moment / (axles.RearSupportMm - axles.FrontSupportMm);
        return (total - rear, rear);
    }

    private static (List<AxlePoint> Points, List<AxleZoneLoad> Zones) Evaluate(
        CargoBaySpec spec, AxleProfile axles, IReadOnlyList<PlacedItem> placed, int shiftMm)
    {
        var (front, rear) = Reactions(axles, placed, shiftMm);
        var total = front + rear;
        var frontGross = front + axles.FrontTareKg;
        var rearGross = rear + axles.RearTareKg;

        var points = new List<AxlePoint>
        {
            Point("front", front, frontGross, spec.MaxFrontAxleLoadKg, axles.MaxFrontGrossKg),
            Point("rear", rear, rearGross, spec.MaxRearAxleLoadKg, axles.MaxRearGrossKg),
        };

        var totalGross = frontGross + rearGross;
        if (axles.Tractor is { } t)
        {
            // Kingpin yükü beşinci tekerden çekicinin iki aksına kaldıraçla paylaşılır.
            var share = (double)t.FifthWheelOffsetMm / t.WheelbaseMm;
            points.Add(Point("tractorFront", front * share, t.FrontTareKg + frontGross * share, null, t.MaxFrontGrossKg));
            points.Add(Point("tractorRear", front * (1 - share), t.RearTareKg + frontGross * (1 - share), null, t.MaxRearGrossKg));
            totalGross += t.FrontTareKg + t.RearTareKg;
        }

        points.Add(Point("total", total, totalGross,
            spec.MaxPayloadKg > 0 ? spec.MaxPayloadKg : null, axles.MaxTotalGrossKg));

        return (points, ZoneLoads(spec.Bay.LengthMm, axles.Zones, placed, shiftMm));
    }

    private static AxlePoint Point(string key, double load, double gross, int? maxLoad, int? maxGross) =>
        new(key, Math.Round(load, 1), Math.Round(gross, 1), maxLoad, maxGross);

    /// <summary>Parçanın ağırlığı boyuna eşit yayılır; iki bölgeye basan parça payına göre bölünür.</summary>
    private static List<AxleZoneLoad> ZoneLoads(
        int bayLengthMm, IReadOnlyList<AxleZone> zones, IReadOnlyList<PlacedItem> placed, int shiftMm)
    {
        var loads = new List<AxleZoneLoad>(zones.Count);
        var from = 0;
        for (var i = 0; i < zones.Count; i++)
        {
            // Son bölge, yuvarlama payına bakmadan kapıya kadar uzanır.
            var to = i == zones.Count - 1 ? Math.Max(bayLengthMm, from + zones[i].LengthMm) : from + zones[i].LengthMm;
            double load = 0;
            foreach (var p in placed)
            {
                var start = p.Position.X + shiftMm;
                var overlap = Math.Min(start + p.OrientedDimensions.LengthMm, to) - Math.Max(start, from);
                if (overlap > 0) load += p.WeightKg * overlap / p.OrientedDimensions.LengthMm;
            }
            loads.Add(new(from, to, Math.Round(load, 1), zones[i].MaxLoadKg));
            from = to;
        }
        return loads;
    }

    /// <summary>
    /// Yalnız aks ya da bölge sınırını aşan bir yerleşimi, sınırları sağlayan en kısa mesafe kadar
    /// bütün olarak kapıya kaydırır. Gerekmiyorsa ya da kaydırmak yetmiyorsa aynısını döner.
    /// </summary>
    public static IReadOnlyList<PlacedItem> ShiftIntoLimits(CargoBaySpec spec, IReadOnlyList<PlacedItem> placed)
    {
        if (spec.Axles is not { } axles || IsWithinLimits(spec, placed)) return placed;
        if (FindShift(spec, axles, placed) is not { } shift) return placed;

        return placed.Select(p => p with { Position = p.Position with { X = p.Position.X + shift } }).ToList();
    }

    private static int? FindShift(CargoBaySpec spec, AxleProfile axles, IReadOnlyList<PlacedItem> placed)
    {
        if (placed.Count == 0) return null;

        var free = spec.Bay.LengthMm - placed.Max(p => p.Position.X + p.OrientedDimensions.LengthMm);
        for (var shift = ShiftStepMm; shift <= free; shift += ShiftStepMm)
        {
            var (points, zones) = Evaluate(spec, axles, placed, shift);
            if (!points.Any(p => p.IsOver) && !zones.Any(z => z.IsOver)) return shift;
        }
        return null;
    }
}
