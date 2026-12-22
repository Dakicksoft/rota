using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Tests.Ledger;

/// <summary>
/// Sefer gideri ve standart maliyet kuralları. Kârlılık kararları bu sayılara dayandığı için
/// gider sınıflandırması ve standart eşleştirmesi sabitleniyor.
/// </summary>
[TestFixture]
public sealed class ProfitabilityTests
{
    private static readonly DateTime Now = new(2026, 8, 7, 10, 0, 0, DateTimeKind.Utc);

    // ── Sefer gideri ────────────────────────────────────────────────────────────

    [Test]
    public void Expense_takes_the_default_name_for_its_type()
    {
        var expense = TripExpense.Create(Guid.CreateVersion7(), TripExpenseType.PerDiem, 50_000, Now);

        Assert.That(expense.Description, Is.EqualTo("Harcırah"));
    }

    [Test]
    public void Negative_expense_is_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            TripExpense.Create(Guid.CreateVersion7(), TripExpenseType.Toll, -100, Now));
    }

    [Test]
    public void Reimbursed_expense_is_frozen()
    {
        var expense = TripExpense.Create(
            Guid.CreateVersion7(), TripExpenseType.Toll, 20_000, Now, isReimbursable: true);

        expense.MarkReimbursed();

        // Sürücüye para ödendikten sonra tutarı değiştirmek mutabakatı bozar.
        Assert.That(() => expense.Update(30_000, "Yeni", Now, null), Throws.InvalidOperationException);
    }

    [Test]
    public void Company_paid_expense_cannot_be_reimbursed()
    {
        var expense = TripExpense.Create(
            Guid.CreateVersion7(), TripExpenseType.Toll, 20_000, Now, isReimbursable: false);

        // Şirket kartıyla ödenmiş gideri sürücüye geri ödemek çift ödeme olurdu.
        Assert.Throws<InvalidOperationException>(expense.MarkReimbursed);
    }

    // ── Standart maliyet ────────────────────────────────────────────────────────

    private static StandardCost NewStandard(CargoBodyType? bodyType = null) =>
        StandardCost.Create(
            "İstanbul", "Ankara", standardDistanceKm: 450, bodyType: bodyType,
            standardFuelLitres: 135, standardFuelCost: 7_020_00, standardTollCost: 450_00,
            standardDriverCost: 1_500_00, standardOtherCost: 1_030_00,
            standardRevenue: 12_000_00);

    [Test]
    public void Standard_total_sums_all_cost_components()
    {
        var standard = NewStandard();

        Assert.Multiple(() =>
        {
            // 7.020 + 450 + 1.500 + 1.030 = 10.000 TL
            Assert.That(standard.StandardTotalCost, Is.EqualTo(10_000_00));
            Assert.That(standard.StandardProfit, Is.EqualTo(2_000_00));
        });
    }

    [Test]
    public void City_names_are_normalised_for_matching()
    {
        var standard = NewStandard();

        // Görüntüleme adı korunur, eşleştirme ASCII anahtar üzerinden yapılır. Türkçe'nin
        // i/I sorunu yüzünden "İstanbul", "ISTANBUL" ve "istanbul" aynı anahtara inmeli.
        Assert.Multiple(() =>
        {
            Assert.That(standard.OriginCity, Is.EqualTo("İstanbul"), "girilen hâl korunmalı");
            Assert.That(standard.OriginCityKey, Is.EqualTo("istanbul"));
            Assert.That(standard.Matches("İSTANBUL", "ankara", null), Is.True);
            Assert.That(standard.Matches("ISTANBUL", "ANKARA", null), Is.True);
            Assert.That(standard.Matches("  İstanbul  ", "Ankara", null), Is.True);
            Assert.That(StandardCost.Normalize("Şanlıurfa"), Is.EqualTo("sanliurfa"));
        });
    }

    [Test]
    public void Route_must_match_in_both_directions()
    {
        var standard = NewStandard();

        // Ankara→İstanbul, İstanbul→Ankara'dan farklı bir hattır (yük dengesi, dönüş boş olabilir).
        Assert.That(standard.Matches("Ankara", "İstanbul", null), Is.False);
    }

    [Test]
    public void Body_type_narrows_the_match()
    {
        var truckOnly = NewStandard(CargoBodyType.SemiTrailerStandard);

        Assert.Multiple(() =>
        {
            Assert.That(truckOnly.Matches("İstanbul", "Ankara", CargoBodyType.SemiTrailerStandard), Is.True);
            Assert.That(truckOnly.Matches("İstanbul", "Ankara", CargoBodyType.Van), Is.False);
            // Araç tipi bilinmiyorsa kayıt yine de aday sayılır — servis en iyi eşleşmeyi seçer.
            Assert.That(truckOnly.Matches("İstanbul", "Ankara", null), Is.True);
        });
    }

    [Test]
    public void Generic_standard_matches_any_body_type()
    {
        var generic = NewStandard(bodyType: null);

        Assert.That(generic.Matches("İstanbul", "Ankara", CargoBodyType.Van), Is.True);
    }

    [Test]
    public void Missing_route_does_not_match()
    {
        var standard = NewStandard();

        Assert.Multiple(() =>
        {
            Assert.That(standard.Matches(null, "Ankara", null), Is.False);
            Assert.That(standard.Matches("İstanbul", null, null), Is.False);
        });
    }

    [Test]
    public void Negative_values_are_clamped_to_zero()
    {
        var standard = StandardCost.Create("Bursa", "İzmir", 320);
        standard.Update(-10, -5, -100, -200, -300, -400, -500, null);

        Assert.Multiple(() =>
        {
            Assert.That(standard.StandardDistanceKm, Is.Zero);
            Assert.That(standard.StandardTotalCost, Is.Zero);
            Assert.That(standard.StandardRevenue, Is.Zero);
        });
    }

    [Test]
    public void Empty_city_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => StandardCost.Create("", "Ankara", 450));
    }

    [Test]
    public void Standard_profit_can_be_negative()
    {
        var standard = StandardCost.Create(
            "İstanbul", "Ankara", 450,
            standardFuelCost: 8_000_00, standardRevenue: 6_000_00);

        // Hedef gelir maliyetin altındaysa bu hat baştan zarar demektir — rapor bunu göstermeli.
        Assert.That(standard.StandardProfit, Is.EqualTo(-2_000_00));
    }
}
