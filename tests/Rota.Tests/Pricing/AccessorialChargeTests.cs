using Rota.Domain.Entities;
using Rota.Domain.Pricing;

namespace Rota.Tests.Pricing;

/// <summary>
/// Ek hizmet ücretleri ve yakıt farkı. Bu kalemler doğrudan faturaya gittiği için
/// hesaplama kuralları (ücretsiz süre, asgari/azami sınır, yuvarlama) sabitleniyor.
/// </summary>
[TestFixture]
public sealed class AccessorialChargeTests
{
    private static readonly DateTime Now = new(2026, 8, 7, 9, 0, 0, DateTimeKind.Utc);

    // ── Tarife hesabı ───────────────────────────────────────────────────────────

    [Test]
    public void Free_units_are_deducted_before_billing()
    {
        // İlk 2 saat ücretsiz, sonrası saat başı 150 TL.
        var tariff = AccessorialTariff.Create(AccessorialType.Detention, 15_000, "hour", freeUnits: 2);

        Assert.Multiple(() =>
        {
            Assert.That(tariff.CalculateAmount(1.5m), Is.Zero, "ücretsiz sürenin içinde");
            Assert.That(tariff.CalculateAmount(2m), Is.Zero, "tam sınırda ücret doğmaz");
            Assert.That(tariff.CalculateAmount(5m), Is.EqualTo(45_000), "3 saat × 150 TL");
        });
    }

    [Test]
    public void Minimum_charge_does_not_apply_inside_free_time()
    {
        // Asgari ücret, faturalanabilir bir süre doğduktan sonra devreye girmeli — ücretsiz
        // sürenin içinde kalan beklemeye asgari ücret kesmek sözleşmeye aykırı olur.
        var tariff = AccessorialTariff.Create(
            AccessorialType.Detention, 15_000, "hour", freeUnits: 2, minimumCharge: 20_000);

        Assert.Multiple(() =>
        {
            Assert.That(tariff.CalculateAmount(1m), Is.Zero);
            Assert.That(tariff.CalculateAmount(2.5m), Is.EqualTo(20_000), "0,5 saat = 75 TL → asgariye çekilir");
            Assert.That(tariff.CalculateAmount(4m), Is.EqualTo(30_000), "2 saat = 300 TL, asgarinin üstünde");
        });
    }

    [Test]
    public void Maximum_charge_caps_the_amount()
    {
        var tariff = AccessorialTariff.Create(
            AccessorialType.Detention, 15_000, "hour", maximumCharge: 100_000);

        Assert.That(tariff.CalculateAmount(20m), Is.EqualTo(100_000), "günlük tavan");
    }

    [Test]
    public void Default_unit_matches_the_charge_type()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AccessorialTariff.Create(AccessorialType.Detention, 100).Unit, Is.EqualTo("hour"));
            Assert.That(AccessorialTariff.Create(AccessorialType.ExtraStop, 100).Unit, Is.EqualTo("stop"));
            Assert.That(AccessorialTariff.Create(AccessorialType.Storage, 100).Unit, Is.EqualTo("day"));
            Assert.That(AccessorialTariff.Create(AccessorialType.Tarp, 100).Unit, Is.EqualTo("trip"));
        });
    }

    // ── Ücret kalemi değişmezleri ───────────────────────────────────────────────

    [Test]
    public void Invoiced_charge_is_frozen()
    {
        var tariff = AccessorialTariff.Create(AccessorialType.Detention, 15_000, "hour", freeUnits: 2);
        var charge = OrderCharge.FromTariff(Guid.CreateVersion7(), tariff, 5m);

        charge.AttachInvoice(Guid.CreateVersion7());

        Assert.Multiple(() =>
        {
            Assert.That(() => charge.UpdateAmount(6m, 15_000, 60_000), Throws.InvalidOperationException);
            Assert.That(() => charge.SetBillable(false), Throws.InvalidOperationException);
            Assert.That(() => charge.AttachInvoice(Guid.CreateVersion7()), Throws.InvalidOperationException);
        });
    }

    [Test]
    public void Manual_edit_clears_the_automatic_flag()
    {
        var tariff = AccessorialTariff.Create(AccessorialType.Detention, 15_000, "hour");
        var charge = OrderCharge.FromTariff(Guid.CreateVersion7(), tariff, 3m, isAutomatic: true);

        Assert.That(charge.IsAutomatic, Is.True);

        charge.UpdateAmount(3m, 12_000, 36_000, "müşteriyle 120 TL'ye anlaşıldı");

        // Operatör dokunduktan sonra yeniden hesaplama bu kalemin üzerine yazmamalı.
        Assert.Multiple(() =>
        {
            Assert.That(charge.IsAutomatic, Is.False);
            Assert.That(charge.Amount, Is.EqualTo(36_000));
        });
    }

    [Test]
    public void Charge_from_tariff_freezes_unit_price()
    {
        var tariff = AccessorialTariff.Create(AccessorialType.Detention, 15_000, "hour", freeUnits: 2);
        var charge = OrderCharge.FromTariff(Guid.CreateVersion7(), tariff, 5m);

        // Tarife sonradan zamlanırsa kesilmiş kalem etkilenmemeli.
        tariff.Update(30_000, "hour", null, 2, null, null, null);

        Assert.Multiple(() =>
        {
            Assert.That(charge.UnitPrice, Is.EqualTo(15_000));
            Assert.That(charge.Amount, Is.EqualTo(45_000));
        });
    }

    // ── Durakta bekleme süresi ──────────────────────────────────────────────────

    [Test]
    public void Dwell_time_is_measured_between_arrival_and_departure()
    {
        var waypoint = Waypoint.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), 1);

        Assert.That(waypoint.DwellTime(Now), Is.Null, "varış yoksa süre hesaplanamaz");

        waypoint.MarkArrived(Now);
        Assert.That(waypoint.DwellTime(Now.AddHours(3)), Is.EqualTo(TimeSpan.FromHours(3)),
            "araç hâlâ duraktaysa süre şu ana kadar ölçülür");

        waypoint.MarkDeparted(Now.AddHours(4));
        Assert.That(waypoint.DwellTime(Now.AddHours(9)), Is.EqualTo(TimeSpan.FromHours(4)),
            "ayrılıştan sonra süre sabitlenir");
    }

    [Test]
    public void Repeated_arrival_keeps_the_first_timestamp()
    {
        var waypoint = Waypoint.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), 1);

        waypoint.MarkArrived(Now);
        waypoint.MarkArrived(Now.AddHours(2));   // sürücü uygulaması olayı iki kez gönderdi

        // İkinci damga kabul edilseydi bekleme süresi 2 saat kısalırdı — ücret kaybı.
        Assert.That(waypoint.ArrivedAt, Is.EqualTo(Now));
    }

    [Test]
    public void Departure_without_arrival_yields_zero_dwell()
    {
        var waypoint = Waypoint.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), 1);

        waypoint.MarkDeparted(Now);

        // Sürücü varış bildirimini atladıysa süre negatif değil sıfır olmalı.
        Assert.Multiple(() =>
        {
            Assert.That(waypoint.ArrivedAt, Is.EqualTo(Now));
            Assert.That(waypoint.DwellTime(Now), Is.EqualTo(TimeSpan.Zero));
        });
    }

    // ── Yakıt farkı kademeleri ──────────────────────────────────────────────────

    private static List<FuelSurchargeBracket> Brackets(Guid scheduleId) =>
    [
        FuelSurchargeBracket.Create(scheduleId, 0, 40_00, 0m),
        FuelSurchargeBracket.Create(scheduleId, 40_00, 50_00, 4m),
        FuelSurchargeBracket.Create(scheduleId, 50_00, 60_00, 8m),
        FuelSurchargeBracket.Create(scheduleId, 60_00, null, 12m),
    ];

    [Test]
    public void Bracket_lower_bound_is_inclusive_upper_is_exclusive()
    {
        var id = Guid.CreateVersion7();
        var brackets = Brackets(id);

        Assert.Multiple(() =>
        {
            Assert.That(FuelSurchargeBracket.ResolvePercent(brackets, 39_99), Is.EqualTo(0m));
            // Tam sınırda üst kademeye geçer — komşu kademeler çakışmasın diye.
            Assert.That(FuelSurchargeBracket.ResolvePercent(brackets, 40_00), Is.EqualTo(4m));
            Assert.That(FuelSurchargeBracket.ResolvePercent(brackets, 49_99), Is.EqualTo(4m));
            Assert.That(FuelSurchargeBracket.ResolvePercent(brackets, 50_00), Is.EqualTo(8m));
            Assert.That(FuelSurchargeBracket.ResolvePercent(brackets, 99_00), Is.EqualTo(12m), "tavansız son kademe");
        });
    }

    [Test]
    public void Unmatched_price_yields_no_surcharge()
    {
        var id = Guid.CreateVersion7();
        // Yalnızca 50-60 TL aralığı tanımlı; dışına düşen fiyat zam üretmemeli.
        List<FuelSurchargeBracket> partial = [FuelSurchargeBracket.Create(id, 50_00, 60_00, 8m)];

        Assert.That(FuelSurchargeBracket.ResolvePercent(partial, 30_00), Is.Zero,
            "eksik tarifede hatalı zam yansıtmaktansa hiç yansıtmamak doğrusu");
    }

    [Test]
    public void Bracket_rejects_inverted_range()
    {
        Assert.Throws<ArgumentException>(() =>
            FuelSurchargeBracket.Create(Guid.CreateVersion7(), 60_00, 50_00, 8m));
    }

    // ── Fiyat motoruna entegrasyon ──────────────────────────────────────────────

    private static ServiceRate FlatRate(long baseFee) =>
        ServiceRate.Create("Test tarifesi", Rota.Domain.Enums.RateCalculationMethod.FixedRate,
            baseFee: baseFee, currency: "TRY");

    [Test]
    public void Fuel_surcharge_applies_to_linehaul_only()
    {
        var rate = FlatRate(1_000_00);
        var input = new QuoteInput(FuelSurchargePercent: 10m, CodAmount: 500_00);

        var quote = PricingEngine.Calculate(rate, input);
        var fuel = quote.Lines.FirstOrDefault(l => l.Code == "FUEL");

        Assert.Multiple(() =>
        {
            Assert.That(fuel, Is.Not.Null);
            // 1000 TL navlunun %10'u = 100 TL. COD ücreti bu hesaba girmez.
            Assert.That(fuel!.Amount, Is.EqualTo(100_00));
        });
    }

    [Test]
    public void Accessorials_are_added_as_separate_lines()
    {
        var rate = FlatRate(1_000_00);
        var input = new QuoteInput(Accessorials:
        [
            new AccessorialLine(AccessorialType.Detention, "Bekleme ücreti", 45_000),
            new AccessorialLine(AccessorialType.ExtraStop, "Ekstra durak", 10_000),
            new AccessorialLine(AccessorialType.Tarp, "Branda", 0),   // sıfır kalem eklenmemeli
        ]);

        var quote = PricingEngine.Calculate(rate, input);

        Assert.Multiple(() =>
        {
            Assert.That(quote.Lines.Count(l => l.Code.StartsWith("ACC_")), Is.EqualTo(2));
            Assert.That(quote.Total, Is.EqualTo(1_000_00 + 45_000 + 10_000));
        });
    }

    [Test]
    public void No_surcharge_line_when_percent_is_zero()
    {
        var quote = PricingEngine.Calculate(FlatRate(1_000_00), new QuoteInput());

        Assert.That(quote.Lines.Any(l => l.Code == "FUEL"), Is.False);
    }
}
