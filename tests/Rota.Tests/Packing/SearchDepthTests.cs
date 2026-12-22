using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

/// <summary>Arama derinliği: hızlı ≤ dengeli ≤ derin, hepsi yinelenebilir.</summary>
[TestFixture]
public sealed class SearchDepthTests
{
    private static readonly CargoBaySpec Van = new()
    {
        Bay = new Dimensions3D(4_000, 1_800, 1_900), MaxPayloadKg = 5_000,
    };

    private static List<CargoItemInput> MixedLoad(int seed)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, 14).Select(n => new CargoItemInput
        {
            Id = new Guid(n + 1, 0, 0, new byte[8]), Label = $"Koli {n}",
            Dimensions = new Dimensions3D(random.Next(30, 110) * 10, random.Next(25, 80) * 10, random.Next(20, 80) * 10),
            WeightKg = random.Next(5, 40), Quantity = random.Next(2, 8),
        }).ToList();
    }

    private static async Task<BinPackingResult> PackAsync(int seed, SearchDepth depth) =>
        await new SimulatedAnnealingBinPackingEngine(
                new PackingSettings { MaxIterations = 30, Restarts = 3, TimeLimitMs = 120_000 },
                NullLogger<SimulatedAnnealingBinPackingEngine>.Instance)
            .PackAsync(new BinPackingRequest(Van, MixedLoad(seed), Options: new PackingOptions { SearchDepth = depth }));

    [Test]
    public async Task Deeper_search_never_gives_a_worse_plan()
    {
        var gained = 0;
        for (var seed = 1; seed <= 4; seed++)
        {
            var scores = new List<double>();
            foreach (var depth in new[] { SearchDepth.Fast, SearchDepth.Balanced, SearchDepth.Deep })
            {
                var result = await PackAsync(seed, depth);
                scores.Add(ExtremePointBinPackingEngine.Score(result, Van, PackingOptions.Default, enforceRoute: false));
                TestContext.Out.WriteLine($"{seed} {depth}: {result.PlacedItems.Count} yerleşti, %{result.VolumeUtilizationPercent:0.0}");
            }

            Assert.That(scores, Is.Ordered, $"tohum {seed}");
            if (scores[2] > scores[1]) gained++;
        }

        Assert.That(gained, Is.Positive, "derin arama en az bir yükte fark yaratmalı");
    }

    [Test]
    public async Task Deep_search_is_repeatable()
    {
        var first = await PackAsync(1, SearchDepth.Deep);
        var second = await PackAsync(1, SearchDepth.Deep);

        Assert.That(second.PlacedItems.Select(p => (p.CargoItemId, p.Position)),
            Is.EqualTo(first.PlacedItems.Select(p => (p.CargoItemId, p.Position))));
    }

    [Test]
    public void Comparisons_run_without_the_deep_search()
    {
        var deep = new PackingOptions { SearchDepth = SearchDepth.Deep };
        Assert.Multiple(() =>
        {
            Assert.That(deep.WithoutDeepSearch().SearchDepth, Is.EqualTo(SearchDepth.Balanced));
            Assert.That((deep with { SearchDepth = SearchDepth.Fast }).WithoutDeepSearch().SearchDepth, Is.EqualTo(SearchDepth.Fast));
            Assert.That((deep with { SearchDepth = (SearchDepth)99 }).Normalized().SearchDepth, Is.EqualTo(SearchDepth.Balanced));
        });
    }
}
