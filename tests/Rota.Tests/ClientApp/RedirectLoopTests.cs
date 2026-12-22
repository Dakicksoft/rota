using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Rota.ClientApp.Layout.Redirections;
using Rota.Tests.Components;

namespace Rota.Tests.ClientApp;

/// <summary>
/// Oturum yönlendirmelerinin hedefi ve geçmiş davranışı.
///
/// <para><b>Kapsam notu:</b> bu bileşenlerdeki asıl kusur, <c>OnAfterRender</c> içindeki
/// koşulsuz <c>NavigateTo</c> idi — her çizimde yeniden gezindiriyor, giriş ekranı ile ana
/// sayfa birbirine yönlendirdiği için de aralarında gidip geliniyordu. O döngü burada
/// sınanmıyor: bUnit'in renderer'ı bileşeni yeniden çizdirmenin hiçbir yolunda çocuğun
/// <c>OnAfterRender</c>'ını tekrar çalıştırmıyor, dolayısıyla korumayı kaldırsanız bile test
/// yeşil kalıyor. Yanlış güven vermemek için o testler yazılıp çıkarıldı; koruma
/// (<c>firstRender</c> + tek seferlik bayrak) kodun kendisinden okunuyor.</para>
///
/// <para>Aşağıdakiler gerçekten doğrulanıyor: nereye gidildiği ve geçmişe iz bırakılmadığı.</para>
/// </summary>
[TestFixture]
public sealed class RedirectLoopTests : ComponentTestBase
{
    private BunitNavigationManager Nav => Services.GetRequiredService<BunitNavigationManager>();

    [Test]
    public void SignIn_GoesToTheSignInPage()
    {
        Render<RedirectToSignIn>();

        Assert.That(Nav.History.Single().Uri, Does.Contain("/account/signin"));
    }

    [Test]
    public void Home_GoesToTheRoot()
    {
        Render<RedirectToHome>();

        Assert.That(Nav.History.Single().Uri, Is.EqualTo("/"));
    }

    // Ara durak geçmişte iz bırakmamalı: bırakırsa geri tuşu kullanıcıyı yönlendirmenin
    // içine geri sokar ve oradan tekrar ileri fırlatılır.

    [Test]
    public void SignIn_ReplacesTheHistoryEntry()
    {
        Render<RedirectToSignIn>();

        Assert.That(Nav.History.Single().Options.ReplaceHistoryEntry, Is.True);
    }

    [Test]
    public void Home_ReplacesTheHistoryEntry()
    {
        Render<RedirectToHome>();

        Assert.That(Nav.History.Single().Options.ReplaceHistoryEntry, Is.True);
    }
}
