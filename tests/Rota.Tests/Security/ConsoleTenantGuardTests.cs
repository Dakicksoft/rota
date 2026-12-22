using System.Security.Claims;
using CleanArchitecture.Blazor.Infrastructure.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Rota.Api.Authorization;

namespace Rota.Tests.Security;

/// <summary>
/// Konsol API'sinin kiracı kapısı.
///
/// <para>Kiracı süzgeci <c>CurrentCompanyId == null</c> olduğunda her şeyi geçiriyor —
/// gece bakımı için gerekli, ama bir HTTP isteğinde aynı durum "tüm kiracıları gör"
/// demek. Şirketten çıkarılan bir kullanıcının hesabı durduğu ve girişi çalıştığı için
/// bu durum gerçekten oluşabiliyordu.</para>
///
/// <para>Kapı yol öneki üzerinden çalışıyor, o yüzden hangi yolların kapsandığı burada
/// tek tek sınanıyor: fazla dar olması sızıntının açık kalması, fazla geniş olması
/// vitrinin ve sürücü uygulamasının kapanması demek.</para>
/// </summary>
[TestFixture]
public sealed class ConsoleTenantGuardTests
{
    private static ClaimsPrincipal WithCompany() =>
        new(new ClaimsIdentity([new Claim(ApplicationClaimTypes.CompanyId, Guid.NewGuid().ToString())], "Test"));

    /// <summary>Kimliği geçerli ama hiçbir şirkete üye değil — çıkarılmış kullanıcının hâli.</summary>
    private static ClaimsPrincipal WithoutCompany() =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "Test"));

    private static ClaimsPrincipal Anonymous() => new(new ClaimsIdentity());

    private static async Task<(int Status, bool Reached)> RunAsync(string path, ClaimsPrincipal user)
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var reached = false;

        var app = new ApplicationBuilder(services);
        app.UseConsoleTenantGuard();
        app.Run(_ =>
        {
            reached = true;
            return Task.CompletedTask;
        });

        var context = new DefaultHttpContext { RequestServices = services, User = user };
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();

        await app.Build()(context);

        return (context.Response.StatusCode, reached);
    }

    [Test]
    public async Task Sirketsiz_oturum_konsola_giremiyor()
    {
        // İzin istemeyen uçlar da dâhil: sızıntı tam olarak oradaydı.
        var (status, reached) = await RunAsync("/int/v1/feedback", WithoutCompany());

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That(reached, Is.False, "istek uca ulaştı — kiracı süzgeci kapalı çalışırdı");
        });
    }

    [Test]
    public async Task Sirketi_olan_oturum_geciyor()
    {
        var (_, reached) = await RunAsync("/int/v1/feedback", WithCompany());

        Assert.That(reached, Is.True);
    }

    [TestCase("/int/v1")]
    [TestCase("/int/v1/drivers/00000000-0000-0000-0000-000000000001/account")]
    [TestCase("/INT/V1/feedback")]
    public async Task Konsol_yuzeyinin_tamami_kapsamda(string path)
    {
        var (status, _) = await RunAsync(path, WithoutCompany());

        Assert.That(status, Is.EqualTo(StatusCodes.Status403Forbidden));
    }

    /// <summary>
    /// Diğer yüzeyler kapsam dışı: vitrin, portal ve public API'de şirket anahtardan
    /// geliyor, sürücü uçları da kendi kontrolünü yapıyor. Kapı oraya da uzasaydı
    /// çalışan akışları kapatırdı.
    /// </summary>
    [TestCase("/storefront/v1/products")]
    [TestCase("/portal/v1/auth/me")]
    [TestCase("/driver/v1/tasks")]
    [TestCase("/v1/orders")]
    [TestCase("/mutabakat/abc")]
    // Önek eşleşmesi segment bazlı: "/int/v1" ile başlayan başka bir kök yakalanmamalı.
    [TestCase("/int/v10/feedback")]
    public async Task Diger_yuzeyler_etkilenmiyor(string path)
    {
        var (_, reached) = await RunAsync(path, WithoutCompany());

        Assert.That(reached, Is.True);
    }

    [Test]
    public async Task Kimliksiz_istek_kapiya_takilmiyor()
    {
        // Kimlik doğrulaması yoksa kararı UseAuthorization veriyor (401). Kapının burada
        // 403 üretmesi, oturum açmamış kullanıcıya yanlış gerekçe göstermek olurdu.
        var (_, reached) = await RunAsync("/int/v1/feedback", Anonymous());

        Assert.That(reached, Is.True);
    }
}
