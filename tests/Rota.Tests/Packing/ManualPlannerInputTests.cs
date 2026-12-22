using Rota.Application.Common.Interfaces;
using Rota.Application.Features.LoadPlans;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

/// <summary>Serbest planlayıcı girdisi: grup, durak ve döndürme motora doğru geçer.</summary>
[TestFixture]
public sealed class ManualPlannerInputTests
{
    [Test]
    public void Same_group_name_maps_to_the_same_order_id()
    {
        var items = LoadPlanBuilder.FromManual(
        [
            new ManualCargoInput("Palet", 1_200, 800, 1_000, 300, Group: "Müşteri A"),
            new ManualCargoInput("Koli", 600, 400, 400, 20, Group: " müşteri a "),
            new ManualCargoInput("Koli", 600, 400, 400, 20, Group: "Müşteri B"),
            new ManualCargoInput("Koli", 600, 400, 400, 20),
        ]);

        Assert.Multiple(() =>
        {
            Assert.That(items[0].OrderId, Is.Not.Null);
            Assert.That(items[1].OrderId, Is.EqualTo(items[0].OrderId), "büyük/küçük harf ve boşluk duyarsız");
            Assert.That(items[2].OrderId, Is.Not.EqualTo(items[0].OrderId));
            Assert.That(items[3].OrderId, Is.Null);
        });
    }

    [Test]
    public void Stop_and_rotation_reach_the_engine()
    {
        var items = LoadPlanBuilder.FromManual(
        [
            new ManualCargoInput("Makine", 2_000, 1_000, 1_500, 900,
                AllowedRotations: AllowedRotations.None, DeliverySequence: 2),
            new ManualCargoInput("Koli", 600, 400, 400, 20, DeliverySequence: 0),
        ]);

        Assert.Multiple(() =>
        {
            Assert.That(items[0].DeliverySequence, Is.EqualTo(2));
            Assert.That(items[0].AllowedRotations, Is.EqualTo(AllowedRotations.None));
            Assert.That(items[1].DeliverySequence, Is.Null, "0 durak yok demektir");
        });
    }

    [Test]
    public async Task Later_stop_is_loaded_towards_the_nose()
    {
        var items = LoadPlanBuilder.FromManual(
        [
            new ManualCargoInput("İlk durak", 1_200, 800, 1_000, 300, Quantity: 4, DeliverySequence: 1),
            new ManualCargoInput("Son durak", 1_200, 800, 1_000, 300, Quantity: 4, DeliverySequence: 2),
        ]);
        var spec = new CargoBaySpec { Bay = new Dimensions3D(13_600, 2_450, 2_700), MaxPayloadKg = 24_000 };

        var result = await new ExtremePointBinPackingEngine().PackAsync(new BinPackingRequest(spec, items));

        var lastStopFront = result.PlacedItems.Where(p => p.DeliverySequence == 2).Max(p => p.Position.X);
        var firstStopBack = result.PlacedItems.Where(p => p.DeliverySequence == 1).Min(p => p.Position.X);
        Assert.That(lastStopFront, Is.LessThanOrEqualTo(firstStopBack), "son durağın yükü burunda, ilk durağınki kapıda");
    }
}
