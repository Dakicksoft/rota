using Rota.Application.Features.FreightTariffs;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Pricing;

namespace Rota.Tests.Pricing;

[TestFixture]
public sealed class FreightCityNormalizationTests
{
    [TestCase("İstanbul", "ISTANBUL")]
    [TestCase("istanbul", "ISTANBUL")]
    [TestCase("ISTANBUL", "ISTANBUL")]
    [TestCase("Istanbul", "ISTANBUL")]
    [TestCase("  İSTANBUL  ", "ISTANBUL")]
    [TestCase("Şanlıurfa", "SANLIURFA")]
    [TestCase("şanlıurfa", "SANLIURFA")]
    [TestCase("Kahramanmaraş", "KAHRAMANMARAS")]
    [TestCase("Çanakkale", "CANAKKALE")]
    [TestCase("Muğla", "MUGLA")]
    [TestCase("Düzce", "DUZCE")]
    [TestCase("Nevşehir", "NEVSEHIR")]
    public void Turkish_City_Names_Normalize_To_One_Form(string input, string expected)
    {
        // Noktalı/noktasız i ayrımı .NET'in varsayılan büyütmesinde yanlış sonuç verir;
        // tarife eşleşmezse fatura yanlış çıkar.
        Assert.That(FreightLane.NormalizeCity(input), Is.EqualTo(expected));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("*")]
    public void Empty_City_Becomes_Wildcard(string? input)
    {
        Assert.That(FreightLane.NormalizeCity(input), Is.EqualTo(FreightLane.AnyCity));
    }
}

[TestFixture]
public sealed class FreightBracketTests
{
    private static readonly Guid LaneId = Guid.CreateVersion7();

    [Test]
    public void Unit_Price_Multiplies_Quantity()
    {
        var bracket = FreightBracket.Create(LaneId, 0, 10, unitPrice: 1_200_00);

        Assert.That(bracket.PriceFor(7.5), Is.EqualTo(9_000_00));
    }

    [Test]
    public void Flat_Price_Ignores_Quantity()
    {
        // Komple tarifede tonaj aralığına tek fiyat yazılır, miktarla çarpılmaz.
        var bracket = FreightBracket.Create(LaneId, 10, 15, unitPrice: 0, flatPrice: 18_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(bracket.PriceFor(10), Is.EqualTo(18_000_00));
            Assert.That(bracket.PriceFor(14.9), Is.EqualTo(18_000_00));
        });
    }

    [Test]
    public void Covers_Includes_Both_Bounds()
    {
        var bracket = FreightBracket.Create(LaneId, 10, 15, unitPrice: 100_00);

        Assert.Multiple(() =>
        {
            Assert.That(bracket.Covers(10), Is.True);
            Assert.That(bracket.Covers(15), Is.True);
            Assert.That(bracket.Covers(9.99), Is.False);
            Assert.That(bracket.Covers(15.01), Is.False);
        });
    }

    [Test]
    public void Open_Ended_Bracket_Covers_Everything_Above_Minimum()
    {
        var bracket = FreightBracket.Create(LaneId, 20, null, unitPrice: 900_00);

        Assert.That(bracket.Covers(1000), Is.True);
    }

    [Test]
    public void Bracket_Without_Any_Price_Is_Rejected()
    {
        // Ücretsiz kademe tarifede hata demektir; sessizce sıfır fiyat üretmemeli.
        Assert.Throws<ArgumentException>(() => FreightBracket.Create(LaneId, 0, 10, 0));
    }

    [Test]
    public void Inverted_Range_Is_Rejected()
    {
        Assert.Throws<ArgumentException>(() => FreightBracket.Create(LaneId, 15, 10, 100_00));
    }
}

[TestFixture]
public sealed class FreightTariffResolverTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private readonly List<FreightTariff> _tariffs = new();
    private readonly Dictionary<Guid, IReadOnlyList<FreightLane>> _lanes = new();
    private readonly Dictionary<Guid, IReadOnlyList<FreightBracket>> _brackets = new();

    [SetUp]
    public void SetUp()
    {
        _tariffs.Clear();
        _lanes.Clear();
        _brackets.Clear();
    }

    private FreightTariff AddTariff(
        string name = "Genel liste", Guid? customerId = null, int priority = 0,
        DateOnly? from = null, DateOnly? to = null, bool active = true)
    {
        var tariff = FreightTariff.Create(name, "TRY", customerId, from, to, priority);
        if (!active) tariff.SetActive(false);

        _tariffs.Add(tariff);
        return tariff;
    }

    private FreightLane AddLane(
        FreightTariff tariff, string? origin, string? destination,
        FreightBasis basis = FreightBasis.Shipment, TransportMode? mode = null,
        long minimumCharge = 0)
    {
        var lane = FreightLane.Create(tariff.Id, origin, destination, basis, mode, minimumCharge);

        var list = _lanes.TryGetValue(tariff.Id, out var existing)
            ? existing.ToList() : new List<FreightLane>();
        list.Add(lane);
        _lanes[tariff.Id] = list;

        return lane;
    }

    private void AddBracket(
        FreightLane lane, double min, double? max, long unitPrice, long? flatPrice = null)
    {
        var bracket = FreightBracket.Create(lane.Id, min, max, unitPrice, flatPrice);

        var list = _brackets.TryGetValue(lane.Id, out var existing)
            ? existing.ToList() : new List<FreightBracket>();
        list.Add(bracket);
        _brackets[lane.Id] = list;
    }

    private FreightMatch? Resolve(FreightQuery query) =>
        FreightTariffResolver.Resolve(_tariffs, _lanes, _brackets, query);

    [Test]
    public void Full_Load_Lane_Uses_Flat_Tier_Price()
    {
        // "İstanbul → Ankara, komple, 10–15 t, 18.000 TL" — klasik TR tarifesi.
        var tariff = AddTariff();
        var lane = AddLane(tariff, "İstanbul", "Ankara", FreightBasis.Ton, TransportMode.Full);
        AddBracket(lane, 0, 10, 0, flatPrice: 14_000_00);
        AddBracket(lane, 10, 15, 0, flatPrice: 18_000_00);
        AddBracket(lane, 15, null, 0, flatPrice: 22_000_00);

        var match = Resolve(new FreightQuery(
            "istanbul", "ANKARA", TransportMode.Full, WeightKg: 12_500, On: Today));

        Assert.Multiple(() =>
        {
            Assert.That(match, Is.Not.Null);
            Assert.That(match!.Amount, Is.EqualTo(18_000_00));
            Assert.That(match.Quantity, Is.EqualTo(12.5));
            Assert.That(match.MinimumApplied, Is.False);
        });
    }

    [Test]
    public void Partial_Load_Charges_Per_Ton()
    {
        var tariff = AddTariff();
        var lane = AddLane(tariff, "İzmir", "Bursa", FreightBasis.Ton, TransportMode.Partial);
        AddBracket(lane, 0, null, unitPrice: 1_200_00);

        var match = Resolve(new FreightQuery(
            "izmir", "bursa", TransportMode.Partial, WeightKg: 3_000, On: Today));

        Assert.That(match!.Amount, Is.EqualTo(3_600_00));
    }

    [Test]
    public void Minimum_Charge_Wins_For_Small_Shipments()
    {
        // 80 kiloluk yükü ton fiyatıyla çarpmak aracın masrafını karşılamaz.
        var tariff = AddTariff();
        var lane = AddLane(tariff, "Ankara", "Konya", FreightBasis.Ton,
            TransportMode.Partial, minimumCharge: 2_500_00);
        AddBracket(lane, 0, null, unitPrice: 1_000_00);

        var match = Resolve(new FreightQuery(
            "ankara", "konya", TransportMode.Partial, WeightKg: 80, On: Today));

        Assert.Multiple(() =>
        {
            Assert.That(match!.Amount, Is.EqualTo(2_500_00));
            Assert.That(match.MinimumApplied, Is.True);
            Assert.That(match.Description, Does.Contain("asgari ücret"));
        });
    }

    [Test]
    public void Chargeable_Weight_Uses_The_Larger_Of_Actual_And_Desi()
    {
        // Bir tır yastık hafiftir ama yeri kaplar; ücret hacimden doğar.
        var tariff = AddTariff();
        var lane = AddLane(tariff, "İstanbul", "Antalya", FreightBasis.ChargeableKg);
        AddBracket(lane, 0, null, unitPrice: 5_00);

        var match = Resolve(new FreightQuery(
            "istanbul", "antalya", WeightKg: 300, Desi: 1_200, On: Today));

        Assert.Multiple(() =>
        {
            Assert.That(match!.Quantity, Is.EqualTo(1_200));
            Assert.That(match.Amount, Is.EqualTo(6_000_00));
        });
    }

    [Test]
    public void Specific_Lane_Beats_Wildcard_Lane()
    {
        var tariff = AddTariff();

        var wildcard = AddLane(tariff, "İstanbul", "*", FreightBasis.Shipment);
        AddBracket(wildcard, 0, null, 0, flatPrice: 9_000_00);

        var exact = AddLane(tariff, "İstanbul", "Ankara", FreightBasis.Shipment);
        AddBracket(exact, 0, null, 0, flatPrice: 7_500_00);

        var match = Resolve(new FreightQuery("İstanbul", "Ankara", On: Today));

        Assert.Multiple(() =>
        {
            Assert.That(match!.Amount, Is.EqualTo(7_500_00));
            Assert.That(match.Lane.DestinationCity, Is.EqualTo("ANKARA"));
        });
    }

    [Test]
    public void Wildcard_Lane_Catches_Unlisted_Destination()
    {
        var tariff = AddTariff();
        var wildcard = AddLane(tariff, "İstanbul", "*", FreightBasis.Shipment);
        AddBracket(wildcard, 0, null, 0, flatPrice: 9_000_00);

        var match = Resolve(new FreightQuery("İstanbul", "Hakkari", On: Today));

        Assert.That(match!.Amount, Is.EqualTo(9_000_00));
    }

    [Test]
    public void Customer_Tariff_Overrides_The_General_List()
    {
        var customerId = Guid.CreateVersion7();

        var general = AddTariff("Genel liste");
        var generalLane = AddLane(general, "İstanbul", "Ankara", FreightBasis.Shipment);
        AddBracket(generalLane, 0, null, 0, flatPrice: 18_000_00);

        var special = AddTariff("Sözleşmeli müşteri", customerId);
        var specialLane = AddLane(special, "İstanbul", "Ankara", FreightBasis.Shipment);
        AddBracket(specialLane, 0, null, 0, flatPrice: 15_500_00);

        var match = Resolve(new FreightQuery("İstanbul", "Ankara", On: Today));

        Assert.Multiple(() =>
        {
            Assert.That(match!.Amount, Is.EqualTo(15_500_00));
            Assert.That(match.Tariff.Name, Is.EqualTo("Sözleşmeli müşteri"));
        });
    }

    [Test]
    public void Mode_Specific_Lane_Does_Not_Match_A_Different_Mode()
    {
        var tariff = AddTariff();
        var lane = AddLane(tariff, "İstanbul", "Ankara", FreightBasis.Shipment, TransportMode.Full);
        AddBracket(lane, 0, null, 0, flatPrice: 18_000_00);

        var match = Resolve(new FreightQuery("İstanbul", "Ankara", TransportMode.Partial, On: Today));

        Assert.That(match, Is.Null, "komple satırı parsiyel sorguya fiyat verdi");
    }

    [Test]
    public void Mode_Agnostic_Lane_Matches_Any_Mode()
    {
        var tariff = AddTariff();
        var lane = AddLane(tariff, "İstanbul", "Ankara", FreightBasis.Shipment);
        AddBracket(lane, 0, null, 0, flatPrice: 18_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(Resolve(new FreightQuery("İstanbul", "Ankara", TransportMode.Full, On: Today)), Is.Not.Null);
            Assert.That(Resolve(new FreightQuery("İstanbul", "Ankara", null, On: Today)), Is.Not.Null);
        });
    }

    [Test]
    public void Expired_Tariff_Is_Ignored()
    {
        var expired = AddTariff("Geçen yıl", from: new DateOnly(2025, 1, 1), to: new DateOnly(2025, 12, 31));
        var lane = AddLane(expired, "İstanbul", "Ankara");
        AddBracket(lane, 0, null, 0, flatPrice: 10_000_00);

        Assert.That(Resolve(new FreightQuery("İstanbul", "Ankara", On: Today)), Is.Null);
    }

    [Test]
    public void Inactive_Tariff_Is_Ignored()
    {
        var tariff = AddTariff(active: false);
        var lane = AddLane(tariff, "İstanbul", "Ankara");
        AddBracket(lane, 0, null, 0, flatPrice: 10_000_00);

        Assert.That(Resolve(new FreightQuery("İstanbul", "Ankara", On: Today)), Is.Null);
    }

    [Test]
    public void Unknown_Lane_Returns_No_Match()
    {
        var tariff = AddTariff();
        var lane = AddLane(tariff, "İstanbul", "Ankara");
        AddBracket(lane, 0, null, 0, flatPrice: 10_000_00);

        Assert.That(Resolve(new FreightQuery("Van", "Rize", On: Today)), Is.Null);
    }

    [Test]
    public void Narrower_Bracket_Wins_When_Ranges_Overlap()
    {
        // "0–10 t" ile "5–10 t" birlikte tanımlıysa 7 ton için doğru cevap ikincisidir.
        var tariff = AddTariff();
        var lane = AddLane(tariff, "İstanbul", "Ankara", FreightBasis.Ton);
        AddBracket(lane, 0, 10, 0, flatPrice: 12_000_00);
        AddBracket(lane, 5, 10, 0, flatPrice: 10_000_00);

        var match = Resolve(new FreightQuery("İstanbul", "Ankara", WeightKg: 7_000, On: Today));

        Assert.That(match!.Amount, Is.EqualTo(10_000_00));
    }

    [Test]
    public void Gap_In_Brackets_Falls_Back_To_Minimum_Charge()
    {
        // Aralık boşluğu tarifede sık yapılan hata; teklifin tamamen boş dönmesi yerine
        // taban ücretle çıkması operasyonu daha az yanıltır.
        var tariff = AddTariff();
        var lane = AddLane(tariff, "İstanbul", "Ankara", FreightBasis.Ton, minimumCharge: 5_000_00);
        AddBracket(lane, 0, 5, 0, flatPrice: 8_000_00);
        AddBracket(lane, 10, null, 0, flatPrice: 16_000_00);

        var match = Resolve(new FreightQuery("İstanbul", "Ankara", WeightKg: 7_000, On: Today));

        Assert.Multiple(() =>
        {
            Assert.That(match!.Amount, Is.EqualTo(5_000_00));
            Assert.That(match.Bracket, Is.Null);
            Assert.That(match.MinimumApplied, Is.True);
        });
    }

    [Test]
    public void Shipment_Basis_Ignores_Weight()
    {
        var tariff = AddTariff();
        var lane = AddLane(tariff, "İstanbul", "Ankara", FreightBasis.Shipment);
        AddBracket(lane, 0, null, 0, flatPrice: 18_000_00);

        var match = Resolve(new FreightQuery("İstanbul", "Ankara", WeightKg: 24_000, On: Today));

        Assert.Multiple(() =>
        {
            Assert.That(match!.Quantity, Is.EqualTo(1));
            Assert.That(match.Amount, Is.EqualTo(18_000_00));
        });
    }

    [TestCase(FreightBasis.CubicMetre, 42.0)]
    [TestCase(FreightBasis.Pallet, 6.0)]
    [TestCase(FreightBasis.Desi, 900.0)]
    public void Quantity_Follows_The_Lane_Basis(FreightBasis basis, double expected)
    {
        var query = new FreightQuery(
            "İstanbul", "Ankara", WeightKg: 500, VolumeM3: 42, Desi: 900, PalletCount: 6);

        Assert.That(FreightTariffResolver.QuantityFor(basis, query), Is.EqualTo(expected));
    }
}

[TestFixture]
public sealed class FreightMatrixPricingEngineTests
{
    private static ServiceRate MatrixRate() =>
        ServiceRate.Create("Yurt içi navlun", RateCalculationMethod.FreightMatrix, baseFee: 1_000_00);

    [Test]
    public void Resolved_Matrix_Amount_Becomes_The_Base_Line()
    {
        var breakdown = PricingEngine.Calculate(
            MatrixRate(),
            new QuoteInput(FreightMatrixAmount: 18_000_00, FreightMatrixDetails: "ISTANBUL → ANKARA, 12 ton"));

        var line = breakdown.Lines.Single(l => l.Code == "BASE");

        Assert.Multiple(() =>
        {
            Assert.That(line.Amount, Is.EqualTo(18_000_00));
            Assert.That(line.Details, Does.Contain("ISTANBUL → ANKARA"));
            Assert.That(breakdown.Total, Is.EqualTo(18_000_00));
        });
    }

    [Test]
    public void Unmatched_Lane_Falls_Back_To_The_Rate_Base_Fee()
    {
        // Eşleşmeyen güzergâh teklifin sıfır çıkmasına değil, taban fiyata dönmeli.
        var breakdown = PricingEngine.Calculate(MatrixRate(), new QuoteInput());

        Assert.That(breakdown.Total, Is.EqualTo(1_000_00));
    }

    [Test]
    public void Fuel_Surcharge_Applies_On_Top_Of_The_Matrix_Amount()
    {
        var breakdown = PricingEngine.Calculate(
            MatrixRate(),
            new QuoteInput(FuelSurchargePercent: 8m, FreightMatrixAmount: 20_000_00));

        var fuel = breakdown.Lines.Single(l => l.Code == "FUEL");

        Assert.Multiple(() =>
        {
            Assert.That(fuel.Amount, Is.EqualTo(1_600_00));
            Assert.That(breakdown.Total, Is.EqualTo(21_600_00));
        });
    }
}

/// <summary>
/// Aday tarife seçiminin veritabanı tarafı: yürürlük ve müşteri kapsamı filtresi.
/// Saf çözümleyici testleri bu filtreyi görmez.
/// </summary>
[TestFixture]
public sealed class FreightTariffLookupTests
{
    private static readonly Guid CompanyId = Guid.CreateVersion7();
    private static readonly DateOnly Today = new(2026, 6, 15);

    private TestApplicationDbContext _db = null!;

    [SetUp]
    public void SetUp() => _db = TestApplicationDbContext.CreateInMemory();

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<FreightTariff> SeedTariffAsync(
        string name, long flatPrice, Guid? customerId = null, bool active = true)
    {
        var tariff = FreightTariff.Create(name, "TRY", customerId);
        tariff.CompanyId = CompanyId;
        if (!active) tariff.SetActive(false);
        _db.FreightTariffs.Add(tariff);
        await _db.SaveChangesAsync();

        var lane = FreightLane.Create(tariff.Id, "İstanbul", "Ankara", FreightBasis.Shipment);
        lane.CompanyId = CompanyId;
        _db.FreightLanes.Add(lane);
        await _db.SaveChangesAsync();

        var bracket = FreightBracket.Create(lane.Id, 0, null, 0, flatPrice);
        bracket.CompanyId = CompanyId;
        _db.FreightBrackets.Add(bracket);
        await _db.SaveChangesAsync();

        return tariff;
    }

    private Task<FreightMatch?> ResolveAsync(Guid? customerId) =>
        FreightTariffLookup.ResolveAsync(
            _db, new FreightQuery("İstanbul", "Ankara", On: Today), customerId, CancellationToken.None);

    [Test]
    public async Task General_List_Is_Used_When_Customer_Has_No_Tariff()
    {
        await SeedTariffAsync("Genel liste", 18_000_00);

        var match = await ResolveAsync(Guid.CreateVersion7());

        Assert.That(match!.Amount, Is.EqualTo(18_000_00));
    }

    [Test]
    public async Task Another_Customers_Tariff_Is_Never_Used()
    {
        // Başka müşterinin sözleşme fiyatıyla teklif vermek sözleşme ihlalidir.
        await SeedTariffAsync("Genel liste", 18_000_00);
        await SeedTariffAsync("A müşterisi", 12_000_00, Guid.CreateVersion7());

        var match = await ResolveAsync(Guid.CreateVersion7());

        Assert.That(match!.Amount, Is.EqualTo(18_000_00));
    }

    [Test]
    public async Task Own_Customer_Tariff_Wins()
    {
        var customerId = Guid.CreateVersion7();
        await SeedTariffAsync("Genel liste", 18_000_00);
        await SeedTariffAsync("Sözleşmeli", 15_500_00, customerId);

        var match = await ResolveAsync(customerId);

        Assert.Multiple(() =>
        {
            Assert.That(match!.Amount, Is.EqualTo(15_500_00));
            Assert.That(match.Tariff.Name, Is.EqualTo("Sözleşmeli"));
        });
    }

    [Test]
    public async Task Inactive_Tariff_Is_Not_A_Candidate()
    {
        await SeedTariffAsync("Kapalı liste", 18_000_00, active: false);

        Assert.That(await ResolveAsync(null), Is.Null);
    }

    [Test]
    public async Task No_Tariff_Yields_No_Match()
    {
        Assert.That(await ResolveAsync(null), Is.Null);
    }
}
