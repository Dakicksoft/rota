using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Domain.Packing;

namespace Rota.Application.Features.LoadPlans;

/// <summary>
/// Elle taşıma/döndürmenin tam plan doğrulaması.
///
/// <para>Temel ilke: yalnız taşımanın <b>yeni ürettiği</b> ihlaller engeller. Motorun artımlı
/// doğrulaması bu küresel denetimden daha gevşek olduğu için (yerleşmiş parçalar sonradan
/// gelenlere karşı yeniden sınanmaz) planda taşımadan önce de ihlal bulunabilir; öncesi/sonrası
/// kıyası yapılmasaydı böyle bir plandaki <i>her</i> taşıma — tamamen alakasız olsa bile —
/// reddedilir ve plan düzeltilemez hâle gelirdi. Taşınan parçanın kendisi ise her zaman
/// vardığı yerde geçerli olmak zorundadır.</para>
/// </summary>
public static class ManualPlacementValidator
{
    public sealed record Input(
        Dimensions3D Bay, int? DoorWidthMm, int? DoorHeightMm,
        IReadOnlyList<PlacedItem> CurrentItems, Guid MovedItemId,
        Position3D NewPosition, Dimensions3D NewDimensions,
        PackingOptions? Options = null);

    public sealed record Output(
        IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, IReadOnlyList<PlacedItem> Proposed);

    public static Output Validate(Input input)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var options = (input.Options ?? PackingOptions.Default).Normalized();

        var moved = input.CurrentItems.First(p => p.CargoItemId == input.MovedItemId);
        var proposed = input.CurrentItems
            .Select(p => p.CargoItemId == input.MovedItemId
                ? p with { Position = input.NewPosition, OrientedDimensions = input.NewDimensions }
                : p)
            .ToList();

        // ── Döndürme serbestliği ve kapı ────────────────────────────────────
        var rotated = input.NewDimensions != moved.OrientedDimensions;

        if (rotated && RotationError(moved, input.NewDimensions) is { } rotationError)
            errors.Add(rotationError);

        // Kapı denetimi yalnız yön değiştiğinde: mevcut yön kasaya zaten girmiş kabul edilir,
        // taşımak onu kapıdan yeniden geçirmez.
        if (rotated && !PlacementRules.PassesDoor(input.NewDimensions, input.DoorWidthMm, input.DoorHeightMm))
            errors.Add("Parça bu yönüyle kapı açıklığından geçmiyor.");

        // ── Taşınan parça vardığı yerde her zaman geçerli olmalı ────────────
        var others = proposed.Where(p => p.CargoItemId != input.MovedItemId).ToList();

        if (!PlacementRules.FitsWithinBay(input.NewPosition, input.NewDimensions, input.Bay))
            errors.Add("Parça kasa sınırlarının dışına taşıyor.");

        if (PlacementRules.Overlaps(input.NewPosition, input.NewDimensions, others))
            errors.Add("Parça başka bir parçayla çakışıyor.");

        if (!PlacementRules.HasSupport(input.NewPosition, input.NewDimensions, others, options.MinSupportRatio))
            errors.Add("Parça havada kalıyor — tabana ya da başka bir parçanın üstüne oturmalı.");

        if (!PlacementRules.RespectsStackingRules(
                input.NewPosition, input.NewDimensions, moved.WeightKg, others))
            errors.Add("İstifleme kuralı ihlali — bu parça oradaki yığının üstüne konamaz (istiflenemez ya da kırılgan yük, daha hafif ya da daha küçük tabanlı yük).");

        if (!PlacementRules.RespectsStackingRulesAsBase(
                input.NewPosition, input.NewDimensions, moved.StackingRule, moved.MaxStackWeightOnTopKg, others,
                moved.WeightKg))
            errors.Add("İstifleme kuralı ihlali — üstüne gelecek yük bu parça için fazla ağır ya da bu parçanın üstüne yük konamaz.");

        // ── Diğer parçalar: yalnız YENİ bozulanlar engeller ─────────────────
        var before = CollectViolations(input.CurrentItems, options.MinSupportRatio);
        var after = CollectViolations(proposed, options.MinSupportRatio);

        foreach (var (key, message) in after)
        {
            if (key.ItemId == input.MovedItemId) continue;   // taşınan yukarıda ele alındı
            if (before.ContainsKey(key)) continue;           // taşımadan önce de vardı
            errors.Add(message);
        }

        // ── Engellemeyen uyarılar (yalnız taşımanın yeni ürettiği durumlar) ─
        // "En yüksek doluluk" kipinde durak sırası bilinçli olarak yok sayıldı; uyarı gürültü olur.
        if (options.EnforcesRoute && HasLifoViolation(proposed) && !HasLifoViolation(input.CurrentItems))
            warnings.Add("Teslim sırası (LIFO) bozuldu — ara durakta arkadaki yükü indirmek gerekebilir.");

        var seqBefore = CollectSequenceConflicts(input.CurrentItems);
        foreach (var (key, message) in CollectSequenceConflicts(proposed))
            if (!seqBefore.ContainsKey(key))
                warnings.Add(message);

        return new Output(errors.Distinct().ToList(), warnings.Distinct().ToList(), proposed);
    }

    /// <summary>
    /// Elle döndürme, parçanın izin verdiği serbestliklerle sınırlıdır. Denetim saklanan
    /// (yönlendirilmiş) ölçüden tek eksen takası üzerinden yapılır; pratikte önemli değişmez
    /// şudur: yan yatırma izni (RotateXZ/RotateYZ) olmayan parçanın yükseklik ekseni asla
    /// değişmez — "bu taraf üstte" korunur.
    /// </summary>
    private static string? RotationError(PlacedItem moved, Dimensions3D next)
    {
        var current = moved.OrientedDimensions;
        var allowed = moved.AllowedRotations;

        if (next == current.Swap(Axis.X, Axis.Y))
            return allowed.HasFlag(AllowedRotations.RotateXY)
                ? null
                : "Bu parçanın yatayda çevrilmesine izin verilmiyor.";

        if (next == current.Swap(Axis.X, Axis.Z) || next == current.Swap(Axis.Y, Axis.Z))
        {
            var tiltAllowed = next == current.Swap(Axis.X, Axis.Z)
                ? allowed.HasFlag(AllowedRotations.RotateXZ)
                : allowed.HasFlag(AllowedRotations.RotateYZ);

            return tiltAllowed ? null : "Bu parça yan yatırılamaz — üst yüzü sabit kalmalı.";
        }

        // Tek istekte bileşik permütasyon (iki takasın bileşimi). Görünümdeki döndürmeler tek
        // takas gönderir; yine de gelirse en az iki farklı serbestlik gerektirir.
        var flagCount = (allowed.HasFlag(AllowedRotations.RotateXY) ? 1 : 0)
                        + (allowed.HasFlag(AllowedRotations.RotateXZ) ? 1 : 0)
                        + (allowed.HasFlag(AllowedRotations.RotateYZ) ? 1 : 0);

        return flagCount >= 2 ? null : "Bu parçanın bu yönde döndürülmesine izin verilmiyor.";
    }

    private readonly record struct ViolationKey(string Type, Guid ItemId);

    /// <summary>Her parçanın destek ve istif kuralı durumu — öncesi/sonrası kıyası için anahtarlı.</summary>
    private static Dictionary<ViolationKey, string> CollectViolations(IReadOnlyList<PlacedItem> items, double minSupportRatio)
    {
        var result = new Dictionary<ViolationKey, string>();
        var rest = new List<PlacedItem>(items.Count);

        foreach (var p in items)
        {
            rest.Clear();
            foreach (var o in items)
                if (!ReferenceEquals(o, p))
                    rest.Add(o);

            if (!PlacementRules.HasSupport(p.Position, p.OrientedDimensions, rest, minSupportRatio))
                result[new("support", p.CargoItemId)] =
                    $"\"{p.Label}\" desteksiz kalıyor — önce üstündeki parçaları taşıyın.";

            if (!PlacementRules.RespectsStackingRules(p.Position, p.OrientedDimensions, p.WeightKg, rest))
                result[new("stacking", p.CargoItemId)] =
                    $"\"{p.Label}\" için istifleme kuralı ihlal ediliyor.";
        }

        return result;
    }

    private static bool HasLifoViolation(IReadOnlyList<PlacedItem> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var p = items[i];
            var rest = items.Where(o => !ReferenceEquals(o, p)).ToList();
            if (!PlacementRules.RespectsDeliveryOrder(p.Position, p.OrientedDimensions, p.DeliverySequence, rest))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Yükleme sırası (PackingSequence) geometriyle hâlâ uygulanabilir mi: bir parça, kendinden
    /// <b>sonra</b> yüklenecek bir parçanın üstüne taşınırsa kâğıttaki sıra takip edilemez —
    /// alttaki henüz yüklenmemişken üstteki havada kalırdı. Elle taşıma serbestisi olduğu için
    /// engellemez, uyarır.
    /// </summary>
    private static Dictionary<ViolationKey, string> CollectSequenceConflicts(IReadOnlyList<PlacedItem> items)
    {
        var result = new Dictionary<ViolationKey, string>();

        foreach (var p in items)
        {
            if (p.Position.Z == 0) continue;

            foreach (var beneath in items)
            {
                if (ReferenceEquals(beneath, p)) continue;
                if (beneath.Position.Z + beneath.OrientedDimensions.HeightMm != p.Position.Z) continue;
                if (!InPlanOverlap(p, beneath)) continue;

                if (beneath.PackingSequence > p.PackingSequence)
                {
                    result[new("sequence", p.CargoItemId)] =
                        $"Yükleme sırası geometriyle çelişiyor: \"{p.Label}\", kendinden sonra " +
                        "yüklenecek bir parçanın üstünde duruyor.";
                    break;
                }
            }
        }

        return result;
    }

    private static bool InPlanOverlap(PlacedItem a, PlacedItem b) =>
        a.Position.X < (long)b.Position.X + b.OrientedDimensions.LengthMm &&
        b.Position.X < (long)a.Position.X + a.OrientedDimensions.LengthMm &&
        a.Position.Y < (long)b.Position.Y + b.OrientedDimensions.WidthMm &&
        b.Position.Y < (long)a.Position.Y + a.OrientedDimensions.WidthMm;
}
