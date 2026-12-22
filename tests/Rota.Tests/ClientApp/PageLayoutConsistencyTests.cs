using System.Text.RegularExpressions;

namespace Rota.Tests.ClientApp;

/// <summary>
/// Ekranlar arası yerleşim tutarlılığı.
///
/// <para>Bu testler kaynak dosyaları okuyor; çalışan bir tarayıcı gerektirmiyor.
/// Amaç, tek tek bakıldığında masum görünen ama yan yana gezilince göze çarpan
/// sapmaları yakalamak: bir sayfanın ötekilerden dar açılması, aynı türden sayının
/// bir ekranda büyük bir ekranda küçük çıkması, başlığın iki kez çizilmesi.</para>
/// </summary>
[TestFixture]
public sealed class PageLayoutConsistencyTests
{
    /// <summary>
    /// Konsol dışı sayfalar: giriş akışı ve yasal metinler kendi yerleşimlerini
    /// kullanıyor (AuthenticationLayout), dolayısıyla PageShell beklenmiyor.
    /// </summary>
    private static readonly string[] NonConsolePages =
    [
        "Pages/Account/", "Pages/Authentication.razor",
        "Pages/PrivacyPolicy.razor", "Pages/TermsOfService.razor",
    ];

    private static DirectoryInfo ClientAppRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);

        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "Rota.ClientApp")))
            dir = dir.Parent;

        Assert.That(dir, Is.Not.Null, "çözüm kökü bulunamadı");
        return new DirectoryInfo(Path.Combine(dir!.FullName, "src", "Rota.ClientApp"));
    }

    private static IEnumerable<FileInfo> Pages() =>
        ClientAppRoot().GetDirectories("Pages").Single()
            .GetFiles("*.razor", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f.FullName).Contains("@page"));

    private static string Relative(FileInfo f)
    {
        var i = f.FullName.IndexOf("Rota.ClientApp", StringComparison.Ordinal);
        return f.FullName[(i + "Rota.ClientApp/".Length)..].Replace('\\', '/');
    }

    [Test]
    public void Konsol_sayfalari_ayni_kabi_kullaniyor()
    {
        // Ortak kap yalnızca estetik değil: genişliği, üst/alt boşluğu ve başlık
        // düzenini tek yerde tutuyor. Dışında kalan sayfa, gezinirken içeriğin
        // yanlara zıplaması demek.
        var missing = Pages()
            .Select(Relative)
            .Where(p => !NonConsolePages.Any(x => p.StartsWith(x, StringComparison.Ordinal) || p == x))
            .Where(p => !File.ReadAllText(Path.Combine(ClientAppRoot().FullName, p)).Contains("<PageShell"))
            .ToList();

        Assert.That(missing, Is.Empty,
            "PageShell kullanmayan konsol sayfaları: " + string.Join(", ", missing));
    }

    [Test]
    public void Sayfa_kabi_elle_genislik_dayatmiyor()
    {
        // max-width:1100px gibi elle yazılmış kap genişlikleri PageShell'i baypas
        // ediyordu; dört sayfa bu yüzden ötekilerden dar açılıyordu.
        var offenders = Pages()
            .Where(f => Regex.IsMatch(File.ReadAllText(f.FullName),
                @"<Mud(Stack|Grid|Paper)[^>]*Style=""[^""]*max-width:\s*\d{3,}px"))
            .Select(Relative)
            .ToList();

        Assert.That(offenders, Is.Empty,
            "elle kap genişliği veren sayfalar: " + string.Join(", ", offenders));
    }

    [Test]
    public void Baslik_eylem_yuvasinda_tekrarlanmiyor()
    {
        // PageShell'e geçerken eski sayfa başlığı <Actions> yuvasına süpürülmüştü:
        // başlık iki kez çiziliyor, ikincisi düğmenin yanında duruyordu.
        var offenders = new List<string>();

        foreach (var f in Pages())
        {
            var actions = Regex.Match(File.ReadAllText(f.FullName), @"<Actions>(.*?)</Actions>", RegexOptions.Singleline);

            if (actions.Success && Regex.IsMatch(actions.Groups[1].Value, @"Typo\.h[1-6]"))
                offenders.Add(Relative(f));
        }

        Assert.That(offenders, Is.Empty,
            "eylem yuvasında başlık tipografisi olan sayfalar: " + string.Join(", ", offenders));
    }

    [Test]
    public void Olcut_kartlari_ortak_bilesenden_geliyor()
    {
        // Aynı kart (etiket + büyük sayı) dört ekranda elle yazılmıştı ve dördü de
        // farklı boydaydı. StatCard'a çıkarıldı; elle kurulmuş yenileri geri sızmasın.
        var offenders = new List<string>();

        foreach (var f in Pages())
        {
            var text = File.ReadAllText(f.FullName);

            // MudPaper içinde h4/h5/h6 hemen ardından caption = elle kurulmuş ölçüt kartı
            if (Regex.IsMatch(text,
                    @"<MudPaper[^>]*>\s*<MudText\s+Typo=""Typo\.h[456]""[^>]*>[^<]*(</MudText>|@)[\s\S]{0,120}?Typo\.caption"))
                offenders.Add(Relative(f));
        }

        Assert.That(offenders, Is.Empty,
            "elle kurulmuş ölçüt kartı olan sayfalar (StatCard kullanın): " + string.Join(", ", offenders));
    }

    [Test]
    public void Tablolar_ayni_yogunlukta()
    {
        // 54 tablonun tamamı Dense; bir tanesinin seyrek kalması satır yüksekliğini
        // ekranlar arasında oynatır.
        var offenders = Pages()
            .Where(f => File.ReadAllText(f.FullName).Contains("<MudTable"))
            .Where(f => !File.ReadAllText(f.FullName).Contains("Dense=\"true\""))
            .Select(Relative)
            .ToList();

        Assert.That(offenders, Is.Empty,
            "yoğun olmayan tablo içeren sayfalar: " + string.Join(", ", offenders));
    }
}
