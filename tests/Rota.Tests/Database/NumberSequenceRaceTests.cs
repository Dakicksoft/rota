using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Infrastructure.Persistence;

namespace Rota.Tests.Database;

/// <summary>
/// Belge numarası yarışı.
///
/// <para><b>Neden gerçek veritabanı gerekiyor:</b> sayaç iyimser kilitle korunuyor ve
/// tekil kısıtla destekleniyor. Bellek içi sağlayıcı gerçek eşzamanlılık üretmediği için
/// yeniden deneme döngüsü hiç tetiklenmiyordu. Mükerrer yevmiye numarası denetimde ciddi
/// bir bulgudur; bunun sınanmamış kalması kabul edilebilir değil.</para>
/// </summary>
[TestFixture]
public sealed class NumberSequenceRaceTests : DatabaseTestBase
{
    /// <summary>Eşzamanlı istek sayısı. Yarışın oluşması için tek seferde başlatılıyorlar.</summary>
    private const int Racers = 24;

    [Test]
    public async Task Es_zamanli_istekler_ayni_numarayi_almaz()
    {
        var service = new NumberSequenceService(new FixtureContextFactory(CompanyId), new FixedUser(CompanyId));

        // Hepsi aynı anda salınsın: sıralı çalışırlarsa yarış hiç oluşmaz.
        var gate = new TaskCompletionSource();

        var racers = Enumerable.Range(0, Racers).Select(async _ =>
        {
            await gate.Task;
            return await service.NextAsync(NumberSequenceKinds.Journal, 2026);
        }).ToList();

        gate.SetResult();
        var numbers = await Task.WhenAll(racers);

        Assert.Multiple(() =>
        {
            Assert.That(numbers.Distinct().Count(), Is.EqualTo(Racers),
                "İki istek aynı numarayı almış — mükerrer belge numarası.");
            Assert.That(numbers.Order(), Is.EqualTo(Enumerable.Range(1, Racers).Select(i => (long)i)),
                "Numaralar 1..N aralığını boşluksuz doldurmalı.");
        });
    }

    [Test]
    public async Task Sayac_satiri_yarisa_ragmen_tek_kalir()
    {
        var service = new NumberSequenceService(new FixtureContextFactory(CompanyId), new FixedUser(CompanyId));

        var gate = new TaskCompletionSource();

        var racers = Enumerable.Range(0, Racers).Select(async _ =>
        {
            await gate.Task;
            return await service.NextAsync(NumberSequenceKinds.Invoice, 2026);
        }).ToList();

        gate.SetResult();
        await Task.WhenAll(racers);

        await using var db = NewContext();

        var rows = await db.NumberSequences
            .CountAsync(s => s.Kind == NumberSequenceKinds.Invoice && s.Year == 2026);

        // Sayacın yokken aynı anda yaratılması ikinci satır doğurabilirdi; tekil kısıt
        // engelliyor ve servis o hatayı yeniden deneme olarak ele alıyor.
        Assert.That(rows, Is.EqualTo(1));
    }

    [Test]
    public async Task Farkli_turler_birbirinin_sayacini_tuketmez()
    {
        var service = new NumberSequenceService(new FixtureContextFactory(CompanyId), new FixedUser(CompanyId));

        var journal = await service.NextAsync(NumberSequenceKinds.Journal, 2026);
        var invoice = await service.NextAsync(NumberSequenceKinds.Invoice, 2026);

        Assert.Multiple(() =>
        {
            Assert.That(journal, Is.EqualTo(1));
            Assert.That(invoice, Is.EqualTo(1));
        });
    }

    /// <summary>Sayaç servisi her denemede taze bir bağlam istiyor; fabrika bunu sağlıyor.</summary>
    private sealed class FixtureContextFactory(Guid companyId) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => PostgresFixture.CreateContext(companyId);
    }

    private sealed class FixedUser(Guid companyId) : ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Guid? UserId => Guid.Empty;
        public Guid? CompanyId { get; } = companyId;
    }
}
