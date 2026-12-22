using System.Diagnostics;

namespace Rota.Tests.E2e;

/// <summary>
/// Uçtan uca testlerin çalışma ortamı: API ve konsol.
///
/// <para><b>Neden bu katman:</b> bu oturumda elle bulunan hataların bir kısmı ne birim ne
/// bileşen testinden görünüyordu — PDF düğmesinin API yerine uygulamanın alan adına
/// gitmesi, kurulum rehberinin var olmayan bir düğmeye yönlendirmesi. İkisi de ancak
/// gerçek tarayıcıda, gerçek iki sunucu ayaktayken görülüyor.</para>
///
/// <para><b>Ayakta değilse başlatır:</b> testin kendi kendine yetmesi için. Zaten
/// çalışıyorsa mevcut süreçleri kullanır ve dokunmaz — geliştirici makinesinde her
/// çalıştırmada yeniden derlemek dakikalar alırdı.</para>
///
/// <para><b>Başlatılamıyorsa atlar, sessizce geçmez.</b> Yeşil bir suite'in aslında bu
/// katmanı hiç çalıştırmamış olması görülebilir kalmalı.</para>
/// </summary>
[SetUpFixture]
public sealed class E2eFixture
{
    public const string ApiUrl = "https://localhost:7342";
    public const string ConsoleUrl = "https://localhost:7823";

    /// <summary>Depodaki seed geliştirme hesabı.</summary>
    public const string Email = "admin@userota.com";
    public const string Password = "P@ssw0rd!";

    private static readonly List<Process> Started = [];
    private static string? _unavailableReason;

    public static void SkipIfUnavailable()
    {
        if (_unavailableReason is not null) Assert.Ignore(_unavailableReason);
    }

    [OneTimeSetUp]
    public static async Task StartAsync()
    {
        try
        {
            if (!await ReachableAsync(ApiUrl + "/health"))
                Launch("src/Rota.Api", "https");

            if (!await ReachableAsync(ConsoleUrl))
                Launch("src/Rota.ClientApp", "https");

            // WASM ilk derlemesi uzun sürebiliyor; sınır cömert ama sonsuz değil.
            if (!await WaitAsync(ApiUrl + "/health", TimeSpan.FromMinutes(3))
                || !await WaitAsync(ConsoleUrl, TimeSpan.FromMinutes(3)))
            {
                _unavailableReason =
                    "E2E ortamı ayağa kalkmadı (API/konsol yanıt vermedi). "
                    + "Sunucuları elle başlatıp yeniden deneyin.";
            }
        }
        catch (Exception ex)
        {
            _unavailableReason = $"E2E ortamı başlatılamadı: {ex.GetType().Name} — {ex.Message}";
        }
    }

    [OneTimeTearDown]
    public static void Stop()
    {
        // Yalnızca kendi başlattıklarımız kapatılıyor; geliştiricinin açık bıraktığı
        // sunucuyu öldürmek onun oturumunu bozardı.
        foreach (var process in Started)
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Süreç zaten kapanmışsa yapacak bir şey yok.
            }
        }
    }

    private static void Launch(string project, string profile)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = RepositoryRoot(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        info.ArgumentList.Add("run");
        info.ArgumentList.Add("--project");
        info.ArgumentList.Add(project);
        info.ArgumentList.Add("--launch-profile");
        info.ArgumentList.Add(profile);

        if (Process.Start(info) is { } process) Started.Add(process);
    }

    /// <summary>Test derlemesinden depo köküne çıkar (bin/Debug/net10.0 → yukarı).</summary>
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !Directory.Exists(Path.Join(directory.FullName, "src")))
            directory = directory.Parent;

        return directory?.FullName
               ?? throw new InvalidOperationException("Depo kökü bulunamadı.");
    }

    private static async Task<bool> ReachableAsync(string url)
    {
        using var client = Insecure();
        client.Timeout = TimeSpan.FromSeconds(3);

        try
        {
            return (await client.GetAsync(url)).IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> WaitAsync(string url, TimeSpan limit)
    {
        var deadline = DateTime.UtcNow + limit;

        while (DateTime.UtcNow < deadline)
        {
            if (await ReachableAsync(url)) return true;
            await Task.Delay(TimeSpan.FromSeconds(2));
        }

        return false;
    }

    /// <summary>Geliştirme sertifikası kendinden imzalı; doğrulama kapatılıyor.</summary>
    private static HttpClient Insecure() => new(new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
    });
}
