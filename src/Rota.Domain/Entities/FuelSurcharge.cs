using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Yakıt farkı tarifesi (fuel surcharge). Motorin fiyatı oynadıkça navluna eklenen yüzdeyi
/// kademe tablosundan okur — Türkiye'de yıllık sözleşmelerin standart eki.
///
/// <para><b>Neden kademe tablosu, endeks formülü değil:</b> "motorin 50 ile 55 TL arasındaysa
/// navluna %6" cümlesi hem müşteriyle mutabık kalınabilir hem de faturada savunulabilir.
/// Formül (güncel−baz)/baz gibi bir ifade teknik olarak daha zarif ama sözleşmeye
/// yazılması ve tartışması zordur.</para>
///
/// <para><see cref="CurrentDieselPrice"/> operatör tarafından güncellenir; her fiyat
/// güncellemesi <see cref="PriceUpdatedAt"/> ile damgalanır çünkü hangi tarihli fiyatla
/// fatura kesildiği sonradan sorulur.</para>
/// </summary>
public sealed class FuelSurchargeSchedule : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    /// <summary>Güncel motorin fiyatı (kuruş/litre) — kademe bu değerle eşleşir.</summary>
    public long CurrentDieselPrice { get; private set; }

    public DateTime? PriceUpdatedAt { get; private set; }

    /// <summary>Yalnızca bu müşteriye özel tarife; boşsa şirketin genel tarifesi.</summary>
    public Guid? CustomerId { get; private set; }

    public bool IsActive { get; private set; } = true;
    public string? Notes { get; private set; }

    private FuelSurchargeSchedule() { }

    public static FuelSurchargeSchedule Create(
        string name, long currentDieselPrice, Guid? customerId = null, string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (currentDieselPrice < 0) throw new ArgumentException("Motorin fiyatı negatif olamaz.", nameof(currentDieselPrice));

        return new FuelSurchargeSchedule
        {
            PublicId = PublicIdGenerator.New("fsc"),
            Name = name.Trim(),
            CurrentDieselPrice = currentDieselPrice,
            CustomerId = customerId,
            Notes = notes?.Trim(),
        };
    }

    /// <summary>Güncel motorin fiyatını günceller. Bu andan sonraki teklifler yeni kademeye düşer.</summary>
    public void UpdatePrice(long dieselPrice, DateTime utcNow)
    {
        if (dieselPrice < 0) throw new ArgumentException("Motorin fiyatı negatif olamaz.", nameof(dieselPrice));

        CurrentDieselPrice = dieselPrice;
        PriceUpdatedAt = utcNow;
    }

    public void Rename(string name, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Notes = notes?.Trim();
    }

    public void SetActive(bool active) => IsActive = active;
}

/// <summary>
/// Yakıt farkı kademesi: motorin fiyatı <see cref="MinPrice"/> ile <see cref="MaxPrice"/>
/// arasındayken navluna eklenecek yüzde.
///
/// <para>Aralık <b>alt sınır dâhil, üst sınır hariç</b> yorumlanır — komşu kademeler
/// (50–55) ve (55–60) sınırda çakışmasın diye.</para>
/// </summary>
public sealed class FuelSurchargeBracket : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid ScheduleId { get; private set; }

    /// <summary>Alt sınır (kuruş/litre), dâhil.</summary>
    public long MinPrice { get; private set; }

    /// <summary>Üst sınır (kuruş/litre), hariç. Null = tavan yok (son kademe).</summary>
    public long? MaxPrice { get; private set; }

    /// <summary>Navluna eklenecek yüzde (ör. 6.5).</summary>
    public decimal Percent { get; private set; }

    private FuelSurchargeBracket() { }

    public static FuelSurchargeBracket Create(Guid scheduleId, long minPrice, long? maxPrice, decimal percent)
    {
        if (minPrice < 0) throw new ArgumentException("Alt sınır negatif olamaz.", nameof(minPrice));
        if (maxPrice is { } max && max <= minPrice)
            throw new ArgumentException("Üst sınır alt sınırdan büyük olmalı.", nameof(maxPrice));
        if (percent < 0) throw new ArgumentException("Yüzde negatif olamaz.", nameof(percent));

        return new FuelSurchargeBracket
        {
            ScheduleId = scheduleId,
            MinPrice = minPrice,
            MaxPrice = maxPrice,
            Percent = percent,
        };
    }

    public bool Matches(long dieselPrice) =>
        dieselPrice >= MinPrice && (MaxPrice is null || dieselPrice < MaxPrice);

    public void Update(long minPrice, long? maxPrice, decimal percent)
    {
        if (maxPrice is { } max && max <= minPrice)
            throw new ArgumentException("Üst sınır alt sınırdan büyük olmalı.", nameof(maxPrice));

        MinPrice = minPrice;
        MaxPrice = maxPrice;
        Percent = Math.Max(0, percent);
    }

    /// <summary>
    /// Güncel fiyata uyan kademenin yüzdesini bulur. Hiçbir kademe eşleşmezse sıfır döner —
    /// tarife eksik yapılandırılmışsa müşteriye hatalı zam yansıtmaktansa hiç yansıtmamak
    /// doğrusudur.
    /// </summary>
    public static decimal ResolvePercent(IReadOnlyList<FuelSurchargeBracket> brackets, long dieselPrice) =>
        brackets.FirstOrDefault(b => b.Matches(dieselPrice))?.Percent ?? 0m;
}
