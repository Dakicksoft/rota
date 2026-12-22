using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Domain.Packing;

namespace Rota.Tests.Packing;

/// <summary>Yükleme adımları: art arda gelen aynı kalemler tek adım.</summary>
[TestFixture]
public sealed class LoadingStepsTests
{
    private static readonly Dimensions3D Bay = new(12_000, 2_400, 2_600);

    private static PlacedItem Item(int seq, string label, int x, int y, int z, int l = 1_200, int w = 800, int? stop = null) =>
        new(Guid.NewGuid(), label, new Position3D(x, y, z), new Dimensions3D(l, w, 1_000), 100, seq,
            DeliverySequence: stop);

    [Test]
    public void Consecutive_items_of_the_same_kind_form_one_step()
    {
        IReadOnlyList<PlacedItem> placed =
        [
            Item(0, "Palet", 0, 0, 0), Item(1, "Palet", 0, 800, 0), Item(2, "Palet", 0, 1_600, 0, l: 800, w: 1_200),
            Item(3, "Koli", 1_200, 0, 0, l: 600, w: 400),
            Item(4, "Palet", 1_800, 0, 0),
        ];

        var steps = LoadingSteps.Build(Bay, placed);

        Assert.Multiple(() =>
        {
            Assert.That(steps.Select(s => (s.Label, s.Count)),
                Is.EqualTo(new[] { ("Palet", 3), ("Koli", 1), ("Palet", 1) }), "çevrilmiş palet aynı kalem");
            Assert.That(steps[0].FirstSequence, Is.EqualTo(1));
            Assert.That(steps[0].LastSequence, Is.EqualTo(3));
            Assert.That(steps[0].Location, Is.EqualTo("burun tarafı · tam genişlik · zemin"));
        });
    }

    [Test]
    public void A_new_stop_starts_a_new_step()
    {
        IReadOnlyList<PlacedItem> placed = [Item(0, "Palet", 0, 0, 0, stop: 2), Item(1, "Palet", 0, 800, 0, stop: 1)];

        Assert.That(LoadingSteps.Build(Bay, placed), Has.Count.EqualTo(2));
    }

    [Test]
    public void Location_names_side_and_height()
    {
        IReadOnlyList<PlacedItem> placed = [Item(0, "Koli", 10_000, 1_600, 1_000)];

        Assert.That(LoadingSteps.Build(Bay, placed)[0].Location, Is.EqualTo("kapı tarafı · sağ · 100 cm yükseklikte"));
    }
}
