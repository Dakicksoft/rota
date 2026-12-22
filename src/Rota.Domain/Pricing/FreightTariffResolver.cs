using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Domain.Pricing;

/// <summary>Navlun sorgusunun girdisi — güzergâh, mod ve ölçüler.</summary>
public sealed record FreightQuery(
    string? OriginCity,
    string? DestinationCity,
    TransportMode? Mode = null,
    double WeightKg = 0,
    double VolumeM3 = 0,
    double Desi = 0,
    int PalletCount = 0,
    DateOnly? On = null);

/// <summary>
/// Eşleşen tarife satırı ve hesaplanan tutar. <paramref name="MinimumApplied"/> asgari
/// ücretin devreye girdiğini söyler — teklifte müşteriye bunu açıklamak gerekir.
/// </summary>
public sealed record FreightMatch(
    FreightTariff Tariff, FreightLane Lane, FreightBracket? Bracket,
    double Quantity, long Amount, bool MinimumApplied)
{
    public string Description =>
        $"{Lane.OriginCity} → {Lane.DestinationCity}"
        + (Lane.Mode is { } mode ? $" ({ModeLabel(mode)})" : "")
        + $", {Quantity.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} {BasisLabel(Lane.Basis)}"
        + (MinimumApplied ? " · asgari ücret" : "");

    private static string ModeLabel(TransportMode mode) => mode switch
    {
        TransportMode.Full => "komple",
        TransportMode.Partial => "parsiyel",
        TransportMode.MilkRun => "toplama turu",
        TransportMode.Intermodal => "karma",
        TransportMode.Drayage => "liman çekişi",
        _ => mode.ToString(),
    };

    private static string BasisLabel(FreightBasis basis) => basis switch
    {
        FreightBasis.Shipment => "sevkiyat",
        FreightBasis.Ton => "ton",
        FreightBasis.CubicMetre => "m³",
        FreightBasis.Desi => "desi",
        FreightBasis.ChargeableKg => "kg (ücrete esas)",
        FreightBasis.Pallet => "palet",
        _ => "birim",
    };
}

/// <summary>
/// Navlun tarife matrisi çözümleyicisi — saf, yan-etkisiz. Şehir çiftine ve moda uyan en
/// belirgin satırı bulur, miktarı satırın esasına çevirir ve kademeden tutarı hesaplar.
///
/// <para><see cref="PricingEngine"/> gibi tarife tablosunu kendi içine almaz: çağıran taraf
/// veriyi yükler, motor yalnızca karar verir. Böylece tüm eşleştirme kuralları veritabanı
/// olmadan test edilebilir.</para>
/// </summary>
public static class FreightTariffResolver
{
    /// <summary>
    /// Aday tarifeler arasından uygun olanı seçer ve tutarı hesaplar; eşleşme yoksa null.
    /// </summary>
    /// <param name="lanesByTariff">Tarife kimliği → o tarifenin güzergâh satırları.</param>
    /// <param name="bracketsByLane">Güzergâh kimliği → kademeleri.</param>
    public static FreightMatch? Resolve(
        IReadOnlyList<FreightTariff> tariffs,
        IReadOnlyDictionary<Guid, IReadOnlyList<FreightLane>> lanesByTariff,
        IReadOnlyDictionary<Guid, IReadOnlyList<FreightBracket>> bracketsByLane,
        FreightQuery query)
    {
        var on = query.On ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var origin = FreightLane.NormalizeCity(query.OriginCity);
        var destination = FreightLane.NormalizeCity(query.DestinationCity);

        var candidates = new List<(FreightTariff Tariff, FreightLane Lane, int Score)>();

        foreach (var tariff in tariffs.Where(t => t.IsEffectiveOn(on)))
        {
            if (!lanesByTariff.TryGetValue(tariff.Id, out var lanes)) continue;

            foreach (var lane in lanes)
            {
                if (Score(lane, origin, destination, query.Mode) is not { } score) continue;
                candidates.Add((tariff, lane, score));
            }
        }

        if (candidates.Count == 0) return null;

        // Önce tarife önceliği (müşteriye özel genel listeyi ezer), sonra satırın
        // belirginliği: "İSTANBUL → ANKARA" joker satırdan önce gelir.
        var best = candidates
            .OrderByDescending(c => c.Tariff.Priority)
            .ThenByDescending(c => c.Score)
            .ThenByDescending(c => c.Lane.MinimumCharge)
            .First();

        var quantity = QuantityFor(best.Lane.Basis, query);
        var brackets = bracketsByLane.TryGetValue(best.Lane.Id, out var found)
            ? found
            : (IReadOnlyList<FreightBracket>)[];

        var bracket = MatchBracket(brackets, quantity);

        // Kademe bulunamadıysa satır yine de geçerlidir: asgari ücret uygulanır. Tarifede
        // aralık boşluğu bırakmak sık yapılan bir hata, teklifin tamamen boş dönmesi yerine
        // taban ücretle çıkması operasyonu daha az yanıltır.
        var raw = bracket?.PriceFor(quantity) ?? 0;
        var amount = Math.Max(raw, best.Lane.MinimumCharge);

        return new FreightMatch(
            best.Tariff, best.Lane, bracket, quantity, amount,
            MinimumApplied: amount > raw);
    }

    /// <summary>
    /// Satırın belirginlik puanı; eşleşmiyorsa null. Tam ad joker'den, mod belirtilmiş satır
    /// mod ayrımı yapmayandan üstündür.
    /// </summary>
    private static int? Score(FreightLane lane, string origin, string destination, TransportMode? mode)
    {
        if (lane.Mode is { } laneMode)
        {
            // Satır belirli bir moda yazılmışsa sorgu da o modu istemeli.
            if (mode is null || mode != laneMode) return null;
        }

        var originScore = lane.OriginCity == origin ? 2 : lane.IsWildcardOrigin ? 1 : 0;
        if (originScore == 0) return null;

        var destinationScore = lane.DestinationCity == destination ? 2 : lane.IsWildcardDestination ? 1 : 0;
        if (destinationScore == 0) return null;

        // Kalkış eşleşmesi varışa göre biraz daha ağır: tarifeler genellikle çıkış
        // deposundan yazılır.
        return originScore * 3 + destinationScore * 2 + (lane.Mode is not null ? 1 : 0);
    }

    /// <summary>
    /// Miktarı güzergâhın esasına çevirir. Ücrete esas kilogram, fiili ağırlıkla desinin
    /// büyüğüdür — hafif ama hacimli yükün araçta kapladığı yer bedavaya gelmemeli.
    /// </summary>
    public static double QuantityFor(FreightBasis basis, FreightQuery query) => basis switch
    {
        FreightBasis.Shipment => 1,
        FreightBasis.Ton => query.WeightKg / 1000.0,
        FreightBasis.CubicMetre => query.VolumeM3,
        FreightBasis.Desi => query.Desi,
        FreightBasis.ChargeableKg => CargoUnits.ChargeableWeight(query.WeightKg, query.Desi),
        FreightBasis.Pallet => query.PalletCount,
        _ => 1,
    };

    /// <summary>
    /// Miktarı kapsayan kademe. Birden çoğu kapsıyorsa dar olan kazanır — "0–10 t" ile
    /// "5–10 t" birlikte tanımlıysa 7 ton için doğru cevap ikincisidir.
    /// </summary>
    private static FreightBracket? MatchBracket(IReadOnlyList<FreightBracket> brackets, double quantity) =>
        brackets
            .Where(b => b.Covers(quantity))
            .OrderBy(b => (b.MaxQuantity ?? double.MaxValue) - b.MinQuantity)
            .ThenByDescending(b => b.MinQuantity)
            .FirstOrDefault();
}
