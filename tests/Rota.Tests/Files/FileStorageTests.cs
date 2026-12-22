using Rota.Domain.Entities;
using Rota.Infrastructure.Configurations;
using Rota.Infrastructure.Services;
using Microsoft.Extensions.Options;

namespace Rota.Tests.Files;

[TestFixture]
public sealed class StoredFileTests
{
    [Test]
    public void Create_normalises_type_and_trims_name()
    {
        var file = StoredFile.Create("  photo.png  ", "image/png", 123, "co/uuid.png", "local", "  Avatar  ");
        Assert.Multiple(() =>
        {
            Assert.That(file.OriginalName, Is.EqualTo("photo.png"));
            Assert.That(file.Type, Is.EqualTo("avatar"));
            Assert.That(file.Disk, Is.EqualTo("local"));
            Assert.That(file.Size, Is.EqualTo(123));
        });
    }

    [Test]
    public void Create_defaults_type_to_attachment_when_blank()
    {
        Assert.That(StoredFile.Create("f.bin", "application/octet-stream", 1, "k", "local", "  ").Type,
            Is.EqualTo("attachment"));
    }

    [Test]
    public void Create_rejects_negative_size()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            StoredFile.Create("f", "text/plain", -1, "k", "local"));
    }
}

[TestFixture]
public sealed class LocalFileStorageTests
{
    private string _root = null!;
    private LocalFileStorage _storage = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "rota-file-tests-" + Guid.NewGuid().ToString("N"));
        _storage = new LocalFileStorage(Options.Create(
            new FileStorageSettings { Disk = "local", LocalRootPath = _root }));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Test]
    public async Task Save_then_read_round_trips_content()
    {
        var payload = new byte[] { 1, 2, 3, 4, 5 };
        var stored = await _storage.SaveAsync(new MemoryStream(payload), "co/a.bin", "application/octet-stream");

        Assert.That(stored.Size, Is.EqualTo(payload.Length));

        await using var read = await _storage.OpenReadAsync("co/a.bin");
        Assert.That(read, Is.Not.Null);
        using var ms = new MemoryStream();
        await read!.CopyToAsync(ms);
        Assert.That(ms.ToArray(), Is.EqualTo(payload));
    }

    [Test]
    public async Task Delete_removes_content()
    {
        await _storage.SaveAsync(new MemoryStream([9]), "co/b.bin", "application/octet-stream");
        await _storage.DeleteAsync("co/b.bin");
        Assert.That(await _storage.OpenReadAsync("co/b.bin"), Is.Null);
    }

    [Test]
    public async Task Yerel_disk_dogrudan_adres_vermez()
    {
        // Yerel disk artık doğrudan adres vermiyor: public bir dosya yolu, izin
        // denetimli indirme ucunu atlatan bir arka kapı açardı.
        Assert.That(await _storage.GetUrlAsync("co/c.png"), Is.Null);
    }

    [Test]
    public async Task Path_traversal_key_is_rejected()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _storage.SaveAsync(new MemoryStream([1]), "../escape.txt", "text/plain"));
    }
}
