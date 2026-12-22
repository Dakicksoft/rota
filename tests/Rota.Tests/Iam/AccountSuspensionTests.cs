using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Rota.Api.Identity;
using Rota.Domain.Identities;

namespace Rota.Tests.Iam;

/// <summary>
/// Askıya alınan hesabın gerçekten dışarıda kalması.
///
/// <para><c>IsActive</c> alanı vardı ve konsolun düğmesi onu yazıyordu, ama giriş yolunda
/// kimse okumuyordu: askıya alınan kullanıcı ertesi gün de girebiliyordu. Kapatma iki
/// parçalı — yeni girişleri <see cref="ApplicationSignInManager"/>, açık oturumları
/// güvenlik damgası engelliyor. İkisi de burada sınanıyor.</para>
/// </summary>
[TestFixture]
public sealed class AccountSuspensionTests
{
    /// <summary>
    /// Kayıt sırası: <c>AddApiEndpoints</c> kendi <c>SignInManager</c>'ını kaydediyor ve
    /// bizimki ondan sonra gelmezse sessizce eziliyor — kod derlenir, testler geçer,
    /// askıya alınan hesap girmeye devam ederdi. Program.cs'teki sıra buna dayanıyor.
    /// </summary>
    [Test]
    public void Askiya_alma_kontrolu_kayitta_eziliyor_mu()
    {
        var services = new ServiceCollection();

        services.AddIdentityCore<ApplicationUser>()
            .AddApiEndpoints()
            .AddSignInManager<ApplicationSignInManager>();

        // Aynı hizmet için birden çok kayıtta son kayıt çözülüyor.
        var resolved = services.Last(d => d.ServiceType == typeof(SignInManager<ApplicationUser>));

        Assert.That(resolved.ImplementationType, Is.EqualTo(typeof(ApplicationSignInManager)),
            "SignInManager kaydı AddApiEndpoints tarafından geri alınmış — askıya alma kontrolü devre dışı");
    }

    [Test]
    public void Askiya_alinan_hesabin_oturumlari_dusuyor()
    {
        var user = new ApplicationUser
        {
            FirstName = "Askı",
            LastName = "Testi",
            SecurityStamp = "ilk-damga",
        };

        user.Deactivate();

        Assert.Multiple(() =>
        {
            Assert.That(user.IsActive, Is.False);
            // Damga değişmezse elindeki çerez ya da jeton süresi dolana kadar çalışmaya
            // devam ederdi; askıya alma o süre boyunca hiçbir şey ifade etmezdi.
            Assert.That(user.SecurityStamp, Is.Not.EqualTo("ilk-damga"));
            Assert.That(user.SecurityStamp, Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public void Yeniden_aktif_edilen_hesap_girebiliyor()
    {
        var user = new ApplicationUser { FirstName = "Geri", LastName = "Dönen" };

        user.Deactivate();
        user.Activate();

        Assert.That(user.IsActive, Is.True);
    }
}
