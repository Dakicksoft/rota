using Rota.Domain.Common;
using Rota.Domain.Packing;

namespace Rota.Domain.Entities;

/// <summary>Yük planının hangi kaynaktan üretildiği.</summary>
public enum LoadPlanSource
{
    /// <summary>Serbest planlayıcı — kalemler elle girildi.</summary>
    Manual = 0,

    /// <summary>Bir siparişin kolilerinden üretildi.</summary>
    Order = 1,

    /// <summary>Bir sefer planındaki (manifest) tüm siparişlerin kolilerinden üretildi.</summary>
    Manifest = 2,
}

/// <summary>
/// Bir aracın kasasına yapılan yükleme planı. Yerleşim <see cref="LoadPlanItem"/> satırlarında
/// milimetre koordinatlarla saklanır; doluluk, aks dengesi ve sığmayan parça sayısı plan
/// üretildiği anda hesaplanıp dondurulur (araç ya da koli sonradan değişse bile plan neyi
/// gösterdiğini bilir).
/// </summary>
public sealed class LoadPlan : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public Guid VehicleId { get; private set; }

    public LoadPlanSource Source { get; private set; }

    /// <summary>Kaynak kayıt (sipariş veya sefer planı) — serbest planda null.</summary>
    public Guid? SourceId { get; private set; }

    // Planlama anındaki araç ölçüleri — araç kaydı sonradan değişse bile plan tutarlı kalır.
    public int BayLengthMm { get; private set; }
    public int BayWidthMm { get; private set; }
    public int BayHeightMm { get; private set; }
    public int MaxPayloadKg { get; private set; }

    /// <summary>
    /// Planlama anındaki aks yükü sınırları (kg). Hesaplanan aks yükleri zaten donduruluyor;
    /// sınırlar da onlarla birlikte saklanmazsa "18,4 t / ? t" gibi yarım bir tablo kalırdı.
    /// Aracın sınırı girilmemişse null — o eksen denetlenmemiş demektir.
    /// </summary>
    public int? MaxFrontAxleLoadKg { get; private set; }
    public int? MaxRearAxleLoadKg { get; private set; }

    /// <summary>
    /// Planlama anındaki gövde tipi. Ağırlık dağılımı çizimi buna bakar: yarı römorkta ön yük
    /// noktası kingpin, tek parça araçta ön akstır.
    /// </summary>
    public CargoBodyType? BodyType { get; private set; }

    /// <summary>Planlama anındaki kasa taban yüksekliği (mm); bilinmiyorsa null.</summary>
    public int? DeckHeightMm { get; private set; }

    /// <summary>Planlama anındaki aks geometrisi ve dingil bölgeleri; girilmemişse null.</summary>
    public AxleProfile? AxleProfile { get; private set; }

    public double VolumeUtilizationPercent { get; private set; }
    public double WeightUtilizationPercent { get; private set; }
    public double TotalWeightKg { get; private set; }

    public bool IsAxleBalanceValid { get; private set; } = true;
    public double FrontAxleLoadKg { get; private set; }
    public double RearAxleLoadKg { get; private set; }

    // ── Ağırlık merkezi (mm, kasa köşesinden) ───────────────────────────────
    public double? CentreOfGravityXMm { get; private set; }
    public double? CentreOfGravityYMm { get; private set; }
    public double? CentreOfGravityZMm { get; private set; }

    /// <summary>Merkezin kasa orta ekseninden yanal sapması (%0 ortada, %100 duvarda).</summary>
    public double? LateralOffsetPercent { get; private set; }

    /// <summary>Merkezin kasa boyunca konumu (%0 kabin, %100 kapı tarafı).</summary>
    public double? LongitudinalPositionPercent { get; private set; }

    /// <summary>Araca sığmayan parça sayısı — sıfırdan büyükse sevkiyat bölünmeli.</summary>
    public int UnplacedCount { get; private set; }

    // ── Planlama seçenekleri (bkz. PackingOptions) ──────────────────────────
    // Plana yazılır: elle taşıma aynı destek oranı ve rota kipiyle doğrulanır.
    public double MinSupportRatio { get; private set; } = PackingOptions.DefaultMinSupportRatio;
    public int GapMm { get; private set; }
    public LoadingMode LoadingMode { get; private set; } = LoadingMode.Route;
    public RouteStrictness RouteStrictness { get; private set; } = RouteStrictness.Strict;
    public SearchDepth SearchDepth { get; private set; } = SearchDepth.Balanced;

    /// <summary>Planın üretildiği seçenekler.</summary>
    public PackingOptions PackingOptions => new()
    {
        MinSupportRatio = MinSupportRatio, GapMm = GapMm, Mode = LoadingMode, RouteStrictness = RouteStrictness,
        SearchDepth = SearchDepth,
    };

    /// <summary>Sığmayan kalemlerin özeti (jsonb) — kullanıcıya "ne sığmadı" göstermek için.</summary>
    public string? UnplacedItems { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>
    /// İyimser eşzamanlılık belirteci. Elle taşıma "oku-doğrula-yaz" akışıyla çalışır; iki
    /// operatör aynı planda aynı anda kutu taşırsa ikinci yazan, ilk yazanın görmediği bir
    /// duruma göre doğrulanmış olur. Kabul edilen her taşıma plan istatistiklerini de yazdığı
    /// için bu sayaç taşımaları plan satırı üzerinde sıraya sokar: bayat yazan çakışma hatası
    /// alır ve istemciden tazeleyip yeniden denemesi istenir.
    /// </summary>
    public int Version { get; private set; }

    private LoadPlan() { }

    /// <summary>Koliler önce palete dizildiyse dolu paletler; paletsiz planda null.</summary>
    public IReadOnlyList<PalletLoad>? Pallets { get; private set; }

    public void SetPallets(IReadOnlyList<PalletLoad> pallets) => Pallets = pallets.Count == 0 ? null : pallets;

    // ── Birden çok araca bölünmüş yük ───────────────────────────────────────
    /// <summary>Aynı yükten çıkan planları bağlar; tek araçlık planda null.</summary>
    public Guid? SplitGroupId { get; private set; }

    /// <summary>Gruptaki kaçıncı araç (1'den başlar).</summary>
    public int? SplitIndex { get; private set; }
    public int? SplitCount { get; private set; }

    public void SetSplit(Guid groupId, int index, int count) =>
        (SplitGroupId, SplitIndex, SplitCount) = (groupId, index, count);

    /// <summary>Kasadaki son kalemin de yüklendiği an (UTC); yükleme sürüyorsa null.</summary>
    public DateTime? LoadingCompletedAt { get; private set; }

    /// <summary>Yükleme iş emri alanları; girilmemişse null.</summary>
    public LoadPlanWorkOrder? WorkOrder { get; private set; }

    public void SetWorkOrder(LoadPlanWorkOrder? workOrder) =>
        WorkOrder = workOrder is null || workOrder.IsEmpty ? null : workOrder.Normalized();

    public static LoadPlan Create(
        string name, Guid vehicleId, Dimensions3D bay, int maxPayloadKg,
        LoadPlanSource source = LoadPlanSource.Manual, Guid? sourceId = null, string? notes = null,
        int? maxFrontAxleLoadKg = null, int? maxRearAxleLoadKg = null, CargoBodyType? bodyType = null,
        PackingOptions? options = null, int? deckHeightMm = null, AxleProfile? axleProfile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var packing = (options ?? PackingOptions.Default).Normalized();

        return new LoadPlan
        {
            PublicId = PublicIdGenerator.New("load_plan"),
            Name = name.Trim(),
            VehicleId = vehicleId,
            Source = source,
            SourceId = sourceId,
            BayLengthMm = bay.LengthMm,
            BayWidthMm = bay.WidthMm,
            BayHeightMm = bay.HeightMm,
            MaxPayloadKg = maxPayloadKg,
            MaxFrontAxleLoadKg = maxFrontAxleLoadKg,
            MaxRearAxleLoadKg = maxRearAxleLoadKg,
            BodyType = bodyType,
            DeckHeightMm = deckHeightMm,
            AxleProfile = axleProfile,
            Notes = notes?.Trim(),
            MinSupportRatio = packing.MinSupportRatio,
            GapMm = packing.GapMm,
            LoadingMode = packing.Mode,
            RouteStrictness = packing.RouteStrictness,
            SearchDepth = packing.SearchDepth,
        };
    }

    /// <summary>Planlama sonucunu (doluluk, aks, sığmayanlar) kaydeder.</summary>
    public void SetResult(
        double volumePercent, double weightPercent, double totalWeightKg,
        bool axleBalanceValid, double frontAxleKg, double rearAxleKg,
        int unplacedCount, string? unplacedItemsJson)
    {
        VolumeUtilizationPercent = volumePercent;
        WeightUtilizationPercent = weightPercent;
        TotalWeightKg = totalWeightKg;
        IsAxleBalanceValid = axleBalanceValid;
        FrontAxleLoadKg = frontAxleKg;
        RearAxleLoadKg = rearAxleKg;
        UnplacedCount = unplacedCount;
        UnplacedItems = unplacedItemsJson;
        Version++;
    }

    /// <summary>Ağırlık merkezini kaydeder (yerleşim boşsa hesaplanmaz).</summary>
    public void SetCentreOfGravity(
        double? xMm, double? yMm, double? zMm, double? lateralPercent, double? longitudinalPercent)
    {
        CentreOfGravityXMm = xMm;
        CentreOfGravityYMm = yMm;
        CentreOfGravityZMm = zMm;
        LateralOffsetPercent = lateralPercent;
        LongitudinalPositionPercent = longitudinalPercent;
    }

    public Dimensions3D Bay => new(BayLengthMm, BayWidthMm, BayHeightMm);
}

/// <summary>
/// Kasaya yerleştirilmiş <b>tek bir parça</b>. Konum ve yönlendirilmiş ölçüler milimetredir;
/// <see cref="PackingSequence"/> yükleme sırasıdır — boşaltma bunun tersi sırayla yapılır (LIFO).
/// </summary>
public sealed class LoadPlanItem : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid LoadPlanId { get; private set; }

    /// <summary>Kaynak koli (Fleet-Ops <see cref="Parcel"/>) — serbest planda null.</summary>
    public Guid? ParcelId { get; private set; }

    /// <summary>Bu kutu dolu bir paletse planın <see cref="LoadPlan.Pallets"/> listesindeki numarası.</summary>
    public int? PalletNumber { get; private set; }

    /// <summary>Parçanın ait olduğu sipariş — çok siparişli sefer planlarında renk/gruplama için.</summary>
    public Guid? OrderId { get; private set; }

    public string Label { get; private set; } = null!;
    public string? Sku { get; private set; }

    public int PositionX { get; private set; }
    public int PositionY { get; private set; }
    public int PositionZ { get; private set; }

    public int LengthMm { get; private set; }
    public int WidthMm { get; private set; }
    public int HeightMm { get; private set; }

    public double WeightKg { get; private set; }
    public int PackingSequence { get; private set; }

    // İstif kuralları planla birlikte dondurulur: elle taşıma sonradan doğrulanırken
    // "bu kutunun üstüne konabilir mi" sorusu koli kataloğuna dönmeden yanıtlanabilmeli.
    public StackingRule StackingRule { get; private set; } = StackingRule.Stackable;

    /// <summary>
    /// Parçanın izin verdiği döndürmeler — elle döndürme de bununla sınırlanır ("bu taraf
    /// üstte" işaretli koli 3B görünümde de yan yatırılamasın).
    /// </summary>
    public AllowedRotations AllowedRotations { get; private set; } = AllowedRotations.RotateXY;

    /// <summary>Üstüne konabilecek azami ağırlık (kg) — yalnız <see cref="StackingRule.FragileTopOnly"/> için.</summary>
    public double? MaxStackWeightOnTopKg { get; private set; }

    /// <summary>Teslim sırası (1 = ilk teslim). Null ise LIFO kısıtı yok.</summary>
    public int? DeliverySequence { get; private set; }

    /// <summary>
    /// Rampada kasaya konduğu an (UTC). Null ise henüz yüklenmedi. Kim işaretlediği ad olarak
    /// da saklanır: kullanıcı sonradan silinse ya da adı değişse de tutanak aynı kalır.
    /// </summary>
    public DateTime? LoadedAt { get; private set; }
    public Guid? LoadedByUserId { get; private set; }
    public string? LoadedByName { get; private set; }

    public bool IsLoaded => LoadedAt is not null;

    /// <summary>Yüklendi işaretler; zaten işaretliyse ilk işaret (zaman ve kişi) korunur.</summary>
    public void MarkLoaded(DateTime atUtc, Guid? userId, string? userName)
    {
        if (IsLoaded) return;

        LoadedAt = atUtc;
        LoadedByUserId = userId;
        LoadedByName = string.IsNullOrWhiteSpace(userName) ? null : userName.Trim()[..Math.Min(userName.Trim().Length, 128)];
    }

    /// <summary>Yanlış işareti geri alır (kalem rampaya geri indi ya da yanlış tıklandı).</summary>
    public void ClearLoaded()
    {
        LoadedAt = null;
        LoadedByUserId = null;
        LoadedByName = null;
    }

    private LoadPlanItem() { }

    public static LoadPlanItem Create(
        Guid loadPlanId, string label, Position3D position, Dimensions3D dimensions,
        double weightKg, int packingSequence, Guid? parcelId = null, Guid? orderId = null, string? sku = null,
        StackingRule stackingRule = StackingRule.Stackable, double? maxStackWeightOnTopKg = null,
        int? deliverySequence = null, AllowedRotations allowedRotations = AllowedRotations.RotateXY,
        int? palletNumber = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);

        return new LoadPlanItem
        {
            LoadPlanId = loadPlanId,
            Label = label.Trim(),
            Sku = sku?.Trim(),
            ParcelId = parcelId,
            OrderId = orderId,
            PositionX = position.X,
            PositionY = position.Y,
            PositionZ = position.Z,
            LengthMm = dimensions.LengthMm,
            WidthMm = dimensions.WidthMm,
            HeightMm = dimensions.HeightMm,
            WeightKg = weightKg,
            PackingSequence = packingSequence,
            StackingRule = stackingRule,
            MaxStackWeightOnTopKg = maxStackWeightOnTopKg,
            DeliverySequence = deliverySequence,
            AllowedRotations = allowedRotations,
            PalletNumber = palletNumber,
        };
    }

    /// <summary>
    /// Parçayı elle taşır/döndürür. Yeni ölçüler eskisinin bir eksen takası olmalıdır —
    /// elle düzenleme parçayı döndürebilir ama büyütüp küçültemez.
    /// </summary>
    public void Reposition(Position3D position, Dimensions3D dimensions)
    {
        if (!dimensions.IsValid)
            throw new ArgumentException("Ölçüler pozitif olmalıdır.", nameof(dimensions));
        if (position.X < 0 || position.Y < 0 || position.Z < 0)
            throw new ArgumentException("Konum negatif olamaz.", nameof(position));

        Span<int> before = [LengthMm, WidthMm, HeightMm];
        Span<int> after = [dimensions.LengthMm, dimensions.WidthMm, dimensions.HeightMm];
        before.Sort();
        after.Sort();
        if (!before.SequenceEqual(after))
            throw new ArgumentException("Yeni ölçüler mevcut parçanın bir döndürmesi olmalıdır.", nameof(dimensions));

        PositionX = position.X;
        PositionY = position.Y;
        PositionZ = position.Z;
        LengthMm = dimensions.LengthMm;
        WidthMm = dimensions.WidthMm;
        HeightMm = dimensions.HeightMm;
    }

    /// <summary>
    /// Sabitlenmiş parça: "Otomatiğe dön" yeniden planlamasında motor ona dokunmaz, diğerleri
    /// çevresine dizilir. Elle taşınan parça kendiliğinden sabitlenir.
    /// </summary>
    public bool IsPinned { get; private set; }

    /// <summary>
    /// Parça kasadan çıkarılıp rampaya indirildi: yerleşimde, istatistikte ve yükleme adımlarında
    /// sayılmaz. Son konumu saklanır ama anlamı yoktur; kasaya geri alınırken yeni yer bulunur.
    /// </summary>
    public bool IsOnRamp { get; private set; }

    public void SetPinned(bool pinned) => IsPinned = pinned && !IsOnRamp;

    /// <summary>Kasadan çıkarır. Rampadaki parça sabit kalamaz ve yüklendi işareti düşer.</summary>
    public void MoveToRamp()
    {
        IsOnRamp = true;
        IsPinned = false;
        ClearLoaded();
    }

    /// <summary>Rampadaki parçayı verilen yere geri koyar.</summary>
    public void LoadFromRamp(Position3D position, Dimensions3D dimensions)
    {
        Reposition(position, dimensions);
        IsOnRamp = false;
    }

    /// <summary>Yeniden planlamada yükleme sırası değişir.</summary>
    public void SetPackingSequence(int sequence)
    {
        if (sequence < 0) throw new ArgumentOutOfRangeException(nameof(sequence));
        PackingSequence = sequence;
    }

    public Position3D Position => new(PositionX, PositionY, PositionZ);
    public Dimensions3D Dimensions => new(LengthMm, WidthMm, HeightMm);
}
