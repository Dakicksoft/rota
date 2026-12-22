using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rota.Infrastructure.Configurations;
using Rota.Infrastructure.Services;

namespace Rota.Tests.Database;

/// <summary>
/// Dosya içeriğinin veritabanında tutulması.
///
/// <para><b>Neden bu katmanda:</b> <c>bytea</c> yuvarlanışı, tekil anahtar ve kiracı
/// kapsamı ancak gerçek PostgreSQL'de görülür.</para>
/// </summary>
[TestFixture]
public sealed class DatabaseFileStorageTests : DatabaseTestBase
{
    private static readonly byte[] Content = Encoding.UTF8.GetBytes("irsaliye taraması");

    [Test]
    public async Task Yuklenen_icerik_aynen_geri_okunur()
    {
        var storage = StorageFor();
        var key = NewKey();

        var stored = await storage.SaveAsync(new MemoryStream(Content), key, "application/pdf");

        await using var stream = await StorageFor().OpenReadAsync(key);
        Assert.That(stream, Is.Not.Null);

        using var buffer = new MemoryStream();
        await stream!.CopyToAsync(buffer);

        Assert.Multiple(() =>
        {
            Assert.That(buffer.ToArray(), Is.EqualTo(Content));
            Assert.That(stored.Size, Is.EqualTo(Content.LongLength));
            Assert.That(stored.Disk, Is.EqualTo("database"));
        });
    }

    [Test]
    public async Task Olmayan_anahtar_null_doner()
    {
        var stream = await StorageFor().OpenReadAsync(NewKey());

        Assert.That(stream, Is.Null);
    }

    [Test]
    public async Task Silinen_icerik_geri_okunamaz()
    {
        var key = NewKey();

        await StorageFor().SaveAsync(new MemoryStream(Content), key, "application/pdf");
        await StorageFor().DeleteAsync(key);

        Assert.That(await StorageFor().OpenReadAsync(key), Is.Null);
    }

    [Test]
    public async Task Ayni_anahtara_yeniden_yazmak_tek_satir_birakir()
    {
        var key = NewKey();
        var updated = Encoding.UTF8.GetBytes("düzeltilmiş tarama");

        await StorageFor().SaveAsync(new MemoryStream(Content), key, "application/pdf");
        await StorageFor().SaveAsync(new MemoryStream(updated), key, "application/pdf");

        await using var db = NewContext();
        var rows = await db.FileUploads.CountAsync(u => u.StorageKey == key);

        await using var stream = await StorageFor().OpenReadAsync(key);
        using var buffer = new MemoryStream();
        await stream!.CopyToAsync(buffer);

        Assert.Multiple(() =>
        {
            Assert.That(rows, Is.EqualTo(1), "Tekil anahtar iki satıra izin vermemeli.");
            Assert.That(buffer.ToArray(), Is.EqualTo(updated));
        });
    }

    [Test]
    public async Task Sinirin_ustundeki_dosya_reddedilir()
    {
        var storage = StorageFor(maxBytes: 64);
        var oversized = new byte[128];
        await

                // Sınır okunurken uygulanıyor: istemcinin bildirdiği uzunluk bir iddiadır,
                // baytları sayan taraf sunucu olmalı.
                Assert.ThrowsAsync<InvalidOperationException>(
            () => storage.SaveAsync(new MemoryStream(oversized), NewKey(), "application/pdf"));
    }

    [Test]
    public async Task Baska_sirketin_icerigi_okunamaz()
    {
        var key = NewKey();
        await StorageFor().SaveAsync(new MemoryStream(Content), key, "application/pdf");

        // Kiracı süzgeci içerik tablosunda da geçerli: anahtarı bilmek yetmez.
        var otherCompany = new DatabaseFileStorage(
            PostgresFixture.CreateContext(Guid.NewGuid()), Settings(25 * 1024 * 1024));

        Assert.That(await otherCompany.OpenReadAsync(key), Is.Null);
    }

    private readonly List<IAsyncDisposable> _contexts = [];

    [TearDown]
    public async Task DisposeContextsAsync()
    {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    /// <summary>Her çağrı taze bir bağlam kurar — depo, üretimde de istek kapsamlıdır.</summary>
    private DatabaseFileStorage StorageFor(long maxBytes = 25 * 1024 * 1024)
    {
        var db = NewContext();
        _contexts.Add(db);

        return new DatabaseFileStorage(db, Settings(maxBytes));
    }

    private static IOptions<FileStorageSettings> Settings(long maxBytes) =>
        Options.Create(new FileStorageSettings { Disk = "database", MaxUploadBytes = maxBytes });

    private static string NewKey() => $"{Guid.CreateVersion7():N}/{Guid.CreateVersion7():N}.pdf";
}
