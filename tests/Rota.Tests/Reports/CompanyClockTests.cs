using System.Security.Claims;
using CleanArchitecture.Blazor.Infrastructure.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Services;
using Rota.Infrastructure.Services;

namespace Rota.Tests.Reports;

/// <summary>
/// Belge ve raporlardaki tarihlerin şirket saatine çevrilmesi.
///
/// <para><b>Neden bu testler var:</b> yerelleştirme uzun süre <c>.ToLocalTime()</c> ile,
/// yani <b>sunucunun</b> saat dilimine göre yapılıyordu. Sunucu konteynerinde <c>TZ</c>
/// ayarlı olmadığı için orada yerel saat UTC'ye eşit; sonuç, geliştiricinin makinesinde
/// doğru görünen bir PDF'in üretimde üç saat geride basılmasıydı. Yerelde doğru,
/// üretimde yanlış — yakalanması en zor hata türü.</para>
///
/// <para>Testler makinenin saat dilimine bağlı olmamalı, bu yüzden hepsi açık bir
/// dilim üzerinden ölçüyor.</para>
/// </summary>
[TestFixture]
public sealed class CompanyClockTests
{
    private static CompanyClock Build(string? timeZoneClaim)
    {
        var claims = new List<Claim>();

        if (timeZoneClaim is not null)
            claims.Add(new Claim(ApplicationClaimTypes.CompanyTimeZone, timeZoneClaim));

        return new CompanyClock(
            new StubUser(new ClaimsPrincipal(new ClaimsIdentity(claims, "test"))),
            NullLogger<CompanyClock>.Instance);
    }

    /// <summary>Yaz saati uygulanmayan sabit bir an: 2026-08-11 10:00 UTC.</summary>
    private static readonly DateTime Utc = new(2026, 8, 11, 10, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Sirketin_dilimine_ceviriyor()
    {
        var clock = Build("Europe/Istanbul");

        Assert.That(clock.ToCompanyTime(Utc).ToString("HH:mm"), Is.EqualTo("13:00"));
    }

    [Test]
    public void Farkli_dilimdeki_sirket_kendi_saatini_goruyor()
    {
        // Çok kiracılı ürün: belge, üretildiği makinenin değil ait olduğu şirketin
        // saatini göstermeli.
        var berlin = Build("Europe/Berlin");

        Assert.That(berlin.ToCompanyTime(Utc).ToString("HH:mm"), Is.EqualTo("12:00"));
    }

    [Test]
    public void Talep_yoksa_istanbula_dusuyor()
    {
        // Arka plan işlerinde oturum yok. UTC'ye düşmek saatleri sessizce üç saat
        // geriye almak olurdu; ürün Türkiye pazarı için ve Company.Timezone varsayılanı
        // da Europe/Istanbul.
        var clock = Build(null);

        Assert.Multiple(() =>
        {
            Assert.That(clock.ToCompanyTime(Utc).ToString("HH:mm"), Is.EqualTo("13:00"));
            Assert.That(clock.TimeZone.BaseUtcOffset, Is.EqualTo(TimeSpan.FromHours(3)));
        });
    }

    [Test]
    public void Taninmayan_dilim_belgeyi_bozmuyor()
    {
        // Geçersiz kimlik gelirse belge basılmamaktansa varsayılan dilimle basılsın.
        var clock = Build("Mars/Olympus_Mons");

        Assert.That(clock.ToCompanyTime(Utc).ToString("HH:mm"), Is.EqualTo("13:00"));
    }

    [Test]
    public void Veritabanindan_gelen_deger_utc_sayiliyor()
    {
        // Veritabanından okunan her DateTime Kind=Unspecified geliyor ama içindeki
        // değer UTC. Yanlış sayılırsa saat üç saat kayar.
        var clock = Build("Europe/Istanbul");
        var fromDatabase = new DateTime(2026, 8, 11, 10, 0, 0, DateTimeKind.Unspecified);

        Assert.That(clock.ToCompanyTime(fromDatabase).ToString("HH:mm"), Is.EqualTo("13:00"));
    }

    [Test]
    public void Sunucunun_dilimi_sonucu_etkilemiyor()
    {
        // Asıl gerileme koruması. Eski kod .ToLocalTime() kullanıyordu: sonuç testi
        // çalıştıran makinenin dilimine bağlıydı ve üretim konteynerinde (TZ yok, yani
        // UTC) hiçbir çevirim yapmıyordu. Şimdi sonuç yalnızca şirketin dilimine bağlı.
        var expected = TimeZoneInfo.ConvertTimeFromUtc(
            Utc, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"));

        Assert.That(Build("Europe/Istanbul").ToCompanyTime(Utc), Is.EqualTo(expected),
            "sonuç makinenin saat diliminden etkileniyor");
    }

    [Test]
    public void Bos_tarih_bos_donuyor()
    {
        Assert.That(Build("Europe/Istanbul").Format(null, "dd.MM.yyyy HH:mm"), Is.Null);
    }

    private sealed class StubUser(ClaimsPrincipal principal) : ICurrentUserAccessor
    {
        public ClaimsPrincipal? User => principal;
        public Guid? UserId => Guid.Empty;
        public Guid? CompanyId => Guid.Empty;
    }
}
