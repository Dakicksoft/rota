namespace Rota.Domain.Packing;

/// <summary>Kasa tabanında burundan kapıya sıralı bir dingil bölgesi.</summary>
/// <param name="LengthMm">Bölgenin kasa boyunca uzunluğu (lademetre × 1000).</param>
/// <param name="MaxLoadKg">Bölgeye konabilecek azami yük.</param>
public sealed record AxleZone(int LengthMm, int MaxLoadKg);

/// <summary>Yarı römorku çeken araç: kingpin yükünü kendi ön ve çekiş aksına paylaştırır.</summary>
/// <param name="WheelbaseMm">Ön aks ile çekiş aksı arası.</param>
/// <param name="FifthWheelOffsetMm">Beşinci tekerin çekiş aksından öne uzaklığı.</param>
/// <param name="FrontTareKg">Yalnız çekici boşken ön akstaki ağırlık.</param>
/// <param name="RearTareKg">Yalnız çekici boşken çekiş aksındaki ağırlık.</param>
public sealed record TractorAxles(
    int WheelbaseMm, int FifthWheelOffsetMm, int FrontTareKg, int RearTareKg,
    int MaxFrontGrossKg, int MaxRearGrossKg);

/// <summary>
/// Aracın gerçek aks geometrisi ve dingil bölgeleri. Kasa iki noktada taşınır: önde kingpin (yarı
/// römork) ya da ön aks (tek parça araç), arkada aks grubunun ortası. Konumlar burun duvarından
/// ölçülür; ön aks kasanın önünde kaldığında değer negatiftir.
/// </summary>
public sealed record AxleProfile
{
    public int FrontSupportMm { get; init; }
    public int RearSupportMm { get; init; }

    /// <summary>Boş aracın (yarı römorkta yalnız dorsenin) ön mesnete bindirdiği ağırlık.</summary>
    public int FrontTareKg { get; init; }
    public int RearTareKg { get; init; }

    /// <summary>Dara dahil sınırlar; null ise o nokta brüt ağırlıkla denetlenmez.</summary>
    public int? MaxFrontGrossKg { get; init; }
    public int? MaxRearGrossKg { get; init; }
    public int? MaxTotalGrossKg { get; init; }

    public TractorAxles? Tractor { get; init; }

    public IReadOnlyList<AxleZone> Zones { get; init; } = [];

    /// <summary>İki mesnet arası bundan kısaysa moment dengesi anlamsız büyür.</summary>
    public const int MinSupportDistanceMm = 1_000;

    public const int MaxZoneCount = 20;

    /// <summary>İlk geçersiz alanın açıklaması; profil geçerliyse null.</summary>
    public string? Validate(int bayLengthMm)
    {
        if (FrontSupportMm is < -5_000 or > 20_000 || RearSupportMm is < 0 or > 25_000)
            return "Aks konumları kasa ölçüsüyle uyuşmuyor.";
        if (RearSupportMm - FrontSupportMm < MinSupportDistanceMm)
            return "Arka aks, ön mesnetten en az 1 m geride olmalıdır.";
        if (FrontTareKg is < 0 or > 60_000 || RearTareKg is < 0 or > 60_000)
            return "Dara 0 ile 60.000 kg arasında olmalıdır.";
        if (MaxFrontGrossKg is <= 0 || MaxRearGrossKg is <= 0 || MaxTotalGrossKg is <= 0)
            return "Brüt sınırlar sıfırdan büyük olmalıdır.";

        if (Tractor is { } t)
        {
            if (t.WheelbaseMm is < MinSupportDistanceMm or > 10_000)
                return "Çekicinin aks mesafesi 1 ile 10 m arasında olmalıdır.";
            if (t.FifthWheelOffsetMm < 0 || t.FifthWheelOffsetMm > t.WheelbaseMm)
                return "Beşinci teker çekicinin iki aksı arasında olmalıdır.";
            if (t.FrontTareKg < 0 || t.RearTareKg < 0 || t.MaxFrontGrossKg <= 0 || t.MaxRearGrossKg <= 0)
                return "Çekici darası ve aks sınırları geçerli olmalıdır.";
        }

        if (Zones.Count > MaxZoneCount) return $"En fazla {MaxZoneCount} dingil bölgesi girilebilir.";
        if (Zones.Any(z => z.LengthMm <= 0 || z.MaxLoadKg < 0))
            return "Dingil bölgelerinin boyu sıfırdan büyük, yükü negatif olmayan bir değer olmalıdır.";
        if (Zones.Count > 0 && Math.Abs(Zones.Sum(z => (long)z.LengthMm) - bayLengthMm) > 50)
            return $"Dingil bölgelerinin toplamı kasa boyuna ({bayLengthMm / 1_000.0:0.00} m) eşit olmalıdır.";

        return null;
    }

    // Liste üyesi yüzünden üretilen eşitlik başvuruya bakardı; araç karşılaştırması aynı kasaları
    // içerikle eşleştirir.
    public bool Equals(AxleProfile? other) =>
        other is not null
        && FrontSupportMm == other.FrontSupportMm && RearSupportMm == other.RearSupportMm
        && FrontTareKg == other.FrontTareKg && RearTareKg == other.RearTareKg
        && MaxFrontGrossKg == other.MaxFrontGrossKg && MaxRearGrossKg == other.MaxRearGrossKg
        && MaxTotalGrossKg == other.MaxTotalGrossKg && Equals(Tractor, other.Tractor)
        && Zones.SequenceEqual(other.Zones);

    public override int GetHashCode() =>
        HashCode.Combine(FrontSupportMm, RearSupportMm, FrontTareKg, RearTareKg, Tractor, Zones.Count);
}
