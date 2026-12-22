using Bunit;
using Rota.ClientApp.Components.LoadPlan;
using Rota.ClientApp.Services.FleetOps;

namespace Rota.Tests.Components;

/// <summary>
/// Kasa görseli ve ağırlık dağılımı çizimleri. Bu iki bileşen sayı değil <b>şekil</b> üretiyor;
/// sınanan şey de o: doğru araç siluetinin seçilmesi, ölçülerin çizime doğru yazılması ve aks
/// yükünün doğru durumla renklenmesi. Yanlış siluet ya da "kingpin" yerine "ön aks" yazan bir
/// etiket, operatörü yanlış aksı boşaltmaya gönderir.
/// </summary>
[TestFixture]
public sealed class CargoBodyVisualsTests : ComponentTestBase
{
    // ── Kasa görseli ─────────────────────────────────────────────────────────

    [Test]
    public void TechnicalDrawing_WritesDimensionsInMetres()
    {
        var cut = Render<CargoBodyFigure>(p => p
            .Add(c => c.Type, "Container20ft")
            .Add(c => c.Name, "20' konteyner")
            .Add(c => c.LengthMm, 5_900)
            .Add(c => c.WidthMm, 2_350)
            .Add(c => c.HeightMm, 2_390));

        var text = cut.Markup;

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("5,90 m"), "uzunluk kotu");
            Assert.That(text, Does.Contain("2,35 m"), "genişlik kotu");
            Assert.That(text, Does.Contain("2,39 m"), "yükseklik kotu");
        });
    }

    [Test]
    public async Task Figure_SwitchesBetweenDrawingAndSilhouette()
    {
        var cut = Render<CargoBodyFigure>(p => p
            .Add(c => c.Type, "SemiTrailerStandard")
            .Add(c => c.Name, "Tır (standart dorse)")
            .Add(c => c.LengthMm, 13_600)
            .Add(c => c.WidthMm, 2_450)
            .Add(c => c.HeightMm, 2_700));

        // Teknik çizim açılışta gelir: ölçü kotları var, tekerlek yok.
        Assert.That(cut.Markup, Does.Contain("13,60 m"));
        Assert.That(cut.FindAll("circle"), Is.Empty, "teknik çizimde tekerlek olmamalı");

        await ClickAsync(cut, c => c.FindAll("button").First(b => b.TextContent.Contains("Görsel")));

        // Görselde tekerlekler var, kot yazıları yok.
        Assert.That(cut.FindAll("circle"), Is.Not.Empty, "görselde tekerlek olmalı");
        Assert.That(cut.Markup, Does.Not.Contain("13,60 m"));
    }

    [Test]
    public void IsoView_KeepsProportions_LongBodyIsWiderThanTall()
    {
        // 13,6 m dorse ile 3 m panelvan aynı çerçeveye çizilir ama oranları korunmalı:
        // uzun kasa çerçeveyi yatayda doldurur, kısa kasa dolduramaz.
        var trailer = new IsoView(13_600, 2_450, 2_700, 0, 0, 340, 150);
        var van = new IsoView(3_000, 1_700, 1_800, 0, 0, 340, 150);

        var trailerLength = trailer.P(13_600, 0, 0).X - trailer.P(0, 0, 0).X;
        var vanLength = van.P(3_000, 0, 0).X - van.P(0, 0, 0).X;

        Assert.That(trailerLength, Is.GreaterThan(vanLength),
            "aynı çerçevede uzun kasa daha uzun çizilmeli");
    }

    [TestCase("Van", CargoBodyShape.Van)]
    [TestCase("Truck12t", CargoBodyShape.RigidTruck)]
    [TestCase("SemiTrailerMega", CargoBodyShape.SemiTrailer)]
    [TestCase("Container40ft", CargoBodyShape.ContainerChassis)]
    [TestCase("Container45ftHighCube", CargoBodyShape.ContainerChassis)]
    [TestCase("ReeferTrailer", CargoBodyShape.SemiTrailer)]
    [TestCase(null, CargoBodyShape.SemiTrailer)]
    public void ShapeFor_MapsBodyTypeToSilhouette(string? bodyType, CargoBodyShape expected) =>
        Assert.That(CargoBodyArt.ShapeFor(bodyType), Is.EqualTo(expected));

    // ── Ağırlık dağılımı ─────────────────────────────────────────────────────

    [Test]
    public void WeightPanel_CallsFrontPointKingpin_OnSemiTrailer()
    {
        var cut = Render<WeightDistributionPanel>(p => p
            .Add(c => c.Plan, Plan("SemiTrailerStandard", frontKg: 7_000, rearKg: 16_000)));

        Assert.That(cut.Markup, Does.Contain("Kingpin"));
        Assert.That(cut.Markup, Does.Not.Contain("Ön Aks"));
    }

    [Test]
    public void WeightPanel_CallsFrontPointAxle_OnRigidTruck()
    {
        var cut = Render<WeightDistributionPanel>(p => p
            .Add(c => c.Plan, Plan("Truck12t", frontKg: 2_000, rearKg: 3_000)));

        Assert.That(cut.Markup, Does.Contain("Ön Aks"));
        Assert.That(cut.Markup, Does.Not.Contain("Kingpin"));
    }

    [Test]
    public void WeightPanel_FlagsAxleOverItsLimit()
    {
        // Arka aks 24 t sınırını aşıyor, ön aks aşmıyor.
        var cut = Render<WeightDistributionPanel>(p => p
            .Add(c => c.Plan, Plan("SemiTrailerStandard", frontKg: 4_000, rearKg: 26_000)));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Limit dışı"));
            Assert.That(cut.Markup, Does.Contain("Sınır aşıldı: Arka Aks"));
        });
    }

    [Test]
    public void WeightPanel_WarnsBeforeTheLimitIsBreached()
    {
        // %95 — henüz aşılmadı ama uyarılmalı; sınırda fark eden operatör yükü kaydırabilir.
        var cut = Render<WeightDistributionPanel>(p => p
            .Add(c => c.Plan, Plan("SemiTrailerStandard", frontKg: 7_600, rearKg: 10_000)));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Sınırda"));
            Assert.That(cut.Markup, Does.Contain("Sınıra yaklaşıldı: Kingpin"));
        });
    }

    [Test]
    public void WeightPanel_DoesNotClaimComplianceWhenLimitsAreMissing()
    {
        // Sınırı olmayan nokta "uygun" gösterilirse denetlenmemiş bir aks onaylanmış görünür.
        var plan = Plan("SemiTrailerStandard", frontKg: 9_000, rearKg: 20_000)
                   with { MaxFrontAxleLoadKg = null, MaxRearAxleLoadKg = null, MaxPayloadKg = 0 };

        var cut = Render<WeightDistributionPanel>(p => p.Add(c => c.Plan, plan));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Denetlenmedi"));
            Assert.That(cut.Markup, Does.Not.Contain("Uygun"));
            Assert.That(cut.Markup, Does.Contain("Aks yükü sınırları girilmediği için"));
        });
    }

    [Test]
    public void WeightPanel_ReportsCompliantLoad()
    {
        var cut = Render<WeightDistributionPanel>(p => p
            .Add(c => c.Plan, Plan("SemiTrailerStandard", frontKg: 3_000, rearKg: 9_000)));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Ağırlık dağılımı uygun"));
            Assert.That(cut.Markup, Does.Not.Contain("Limit dışı"));
        });
    }

    /// <summary>Tır sınırlarıyla (kingpin 8 t, arka aks 24 t, azami yük 24 t) bir plan.</summary>
    private static LoadPlanDto Plan(string bodyType, double frontKg, double rearKg) => new(
        Guid.CreateVersion7(), "load_plan_test", "Deneme", Guid.CreateVersion7(), "Manual", null,
        BayLengthMm: 13_600, BayWidthMm: 2_450, BayHeightMm: 2_700, MaxPayloadKg: 24_000,
        VolumeUtilizationPercent: 50, WeightUtilizationPercent: 50, TotalWeightKg: frontKg + rearKg,
        IsAxleBalanceValid: true, FrontAxleLoadKg: frontKg, RearAxleLoadKg: rearKg,
        UnplacedCount: 0, UnplacedItems: null,
        CentreOfGravityXMm: 6_000, CentreOfGravityYMm: 1_200, CentreOfGravityZMm: 900,
        LateralOffsetPercent: 4, LongitudinalPositionPercent: 44,
        Created: null,
        MaxFrontAxleLoadKg: 8_000, MaxRearAxleLoadKg: 24_000, BodyType: bodyType);
}
