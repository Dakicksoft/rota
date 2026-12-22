using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Infrastructure.Persistence;

namespace Rota.Tests.Database;

/// <summary>
/// Kiracı kapsamı.
///
/// <para><b>Neden bu katmanda:</b> global query filter'ın gerçekten SQL'e indiği ancak
/// gerçek veritabanında görülür. Denetimde bulunan sorun belge numaralarıydı: hakediş,
/// GİB irsaliye ve personel numaraları tüm şirketler üzerinden sayılıyordu. Şirket içi
/// seri kesintili olur — irsaliyede bu mevzuat riski — ve kiracılar birbirinin iş
/// hacmini numaradan okur.</para>
/// </summary>
[TestFixture]
public sealed class TenantScopeTests
{
    private Guid _first;
    private Guid _second;

    [SetUp]
    public void PrepareTenants()
    {
        PostgresFixture.RequireDatabase();

        _first = Guid.NewGuid();
        _second = Guid.NewGuid();
    }

    [Test]
    public async Task Iki_sirket_ayni_belge_turunde_kendi_serisini_kullanir()
    {
        var kinds = new[]
        {
            NumberSequenceKinds.CarrierSettlement,
            NumberSequenceKinds.DespatchAdvice,
            NumberSequenceKinds.Employee,
        };

        foreach (var kind in kinds)
        {
            var firstCompany = Service(_first);
            var secondCompany = Service(_second);

            // Birinci şirket üç belge kesiyor.
            await firstCompany.NextAsync(kind, 2026);
            await firstCompany.NextAsync(kind, 2026);
            var third = await firstCompany.NextAsync(kind, 2026);

            // İkinci şirketin ilk belgesi 1 olmalı; 4 çıkarsa seri paylaşılıyor demektir.
            var otherFirst = await secondCompany.NextAsync(kind, 2026);

            Assert.Multiple(() =>
            {
                Assert.That(third, Is.EqualTo(3), $"{kind}: kendi serisi kesintisiz ilerlemeli.");
                Assert.That(otherFirst, Is.EqualTo(1),
                    $"{kind}: ikinci şirket birinciden devam ediyor — seri paylaşılıyor.");
            });
        }
    }

    [Test]
    public async Task Sayac_satiri_sirket_basina_ayri_tutuluyor()
    {
        await Service(_first).NextAsync(NumberSequenceKinds.Invoice, 2026);
        await Service(_second).NextAsync(NumberSequenceKinds.Invoice, 2026);

        await using var db = PostgresFixture.CreateContext(_first);

        var mine = await db.NumberSequences
            .CountAsync(s => s.Kind == NumberSequenceKinds.Invoice && s.Year == 2026);

        // Süzgeç açıkken yalnız kendi satırı görünmeli.
        Assert.That(mine, Is.EqualTo(1));
    }

    [Test]
    public async Task Bir_sirketin_kayitlari_digerinin_sorgusuna_dusmez()
    {
        await using (var db = PostgresFixture.CreateContext(_first))
        {
            db.Quotations.Add(NewQuotation(_first, "TKF-2026-0001"));
            await db.SaveChangesAsync();
        }

        await using var other = PostgresFixture.CreateContext(_second);

        var visible = await other.Quotations.CountAsync();
        var byNumber = await other.Quotations.AnyAsync(q => q.Number == "TKF-2026-0001");

        Assert.Multiple(() =>
        {
            Assert.That(visible, Is.Zero);
            Assert.That(byNumber, Is.False);
        });
    }

    [Test]
    public async Task Ayni_belge_numarasi_iki_sirkette_yan_yana_durabilir()
    {
        await using var first = PostgresFixture.CreateContext(_first);
        first.Quotations.Add(NewQuotation(_first, "TKF-2026-0001"));
        await first.SaveChangesAsync();

        await using var second = PostgresFixture.CreateContext(_second);
        second.Quotations.Add(NewQuotation(_second, "TKF-2026-0001"));

        // Tekil kısıt CompanyId'yi de içeriyor: numara şirket içinde tektir, evrensel değil.
        // Aksi hâlde bir kiracının belge kesmesi diğerininkini engellerdi.
        await Assert.DoesNotThrowAsync(() => second.SaveChangesAsync());
    }

    [Test]
    public async Task Kiracisiz_baglam_tum_kayitlari_gorur()
    {
        await using (var db = PostgresFixture.CreateContext(_first))
        {
            db.Quotations.Add(NewQuotation(_first, "TKF-2026-0900"));
            await db.SaveChangesAsync();
        }

        // Gece bakımı gibi arka plan işleri şirketsiz bağlamla çalışır ve tüm kiracıları
        // işlemek zorundadır; bu davranış kasıtlı, sessizce değişmemeli.
        await using var system = PostgresFixture.CreateSystemContext();

        Assert.That(await system.Quotations.AnyAsync(q => q.Number == "TKF-2026-0900"), Is.True);
    }

    private static NumberSequenceService Service(Guid companyId) =>
        new(new TenantContextFactory(companyId), new FixedUser(companyId));

    private static Quotation NewQuotation(Guid companyId, string number)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);

        var quotation = Quotation.Create(
            number, Guid.NewGuid(), "Yıldız Lojistik", "İstanbul–Ankara parsiyel",
            today, today.AddDays(30));

        quotation.CompanyId = companyId;
        return quotation;
    }

    private sealed class TenantContextFactory(Guid companyId) : IDbContextFactory<ApplicationDbContext>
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
