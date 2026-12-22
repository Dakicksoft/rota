using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;

namespace Rota.Tests;

/// <summary>
/// Testlerde kullanılan sayaç servisi.
///
/// <para>Üretimdeki <c>NumberSequenceService</c> numarayı çağıranın işlem sınırından
/// bağımsız bir bağlamda kalıcılaştırır; bunun için <c>IDbContextFactory</c> ister ve
/// test bağlamıyla kurulamaz. Bu ikiz aynı varlığı ve aynı artırma kuralını kullanır,
/// yalnızca ayrı bağlam açmaz.</para>
///
/// <para>Test edilen değişmez ikisinde de aynı: <b>numara hiç geri gitmez ve
/// tekrarlanmaz.</b></para>
/// </summary>
internal sealed class TestNumberSequences(TestApplicationDbContext db) : INumberSequenceService
{
    public async Task<long> NextAsync(string kind, int year = 0, CancellationToken ct = default)
    {
        var normalized = kind.Trim().ToLowerInvariant();

        var sequence = await db.NumberSequences
            .FirstOrDefaultAsync(s => s.Kind == normalized && s.Year == year, ct);

        if (sequence is null)
        {
            sequence = NumberSequence.Create(normalized, year);
            db.NumberSequences.Add(sequence);
        }

        var next = sequence.Next();
        await db.SaveChangesAsync(ct);
        return next;
    }

    public async Task SeedAsync(string kind, int year, long lastValue, CancellationToken ct = default)
    {
        var normalized = kind.Trim().ToLowerInvariant();

        var sequence = await db.NumberSequences
            .FirstOrDefaultAsync(s => s.Kind == normalized && s.Year == year, ct);

        if (sequence is null)
        {
            db.NumberSequences.Add(NumberSequence.Create(normalized, year, lastValue));
        }
        else
        {
            sequence.EnsureAtLeast(lastValue);
        }

        await db.SaveChangesAsync(ct);
    }
}
