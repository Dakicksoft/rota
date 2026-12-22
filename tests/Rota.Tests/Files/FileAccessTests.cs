using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Application.Features.Files;
using Rota.Application.Features.Files.DownloadFile;
using Rota.Domain.Entities;

namespace Rota.Tests.Files;

/// <summary>
/// Dosya erişimi.
///
/// <para>Yüklenen dosyalar eskiden <c>/files</c> statik yolundan kimlik doğrulaması
/// olmadan sunuluyordu: sürücü sağlık raporu ve psikoteknik belgesi gibi <b>özel
/// nitelikli</b> KVKK verileri dahil. İzin denetimli indirme ucu bu yolla tamamen
/// atlanıyor ve erişim hiçbir iz bırakmıyordu.</para>
///
/// <para>Korunan değişmezler: içeriğe <b>tek yol</b> kimlik doğrulamalı uçtan geçer,
/// başka şirketin dosyası hiç bulunamaz, özel nitelikli belgenin indirilmesi denetim
/// izine düşer.</para>
/// </summary>
[TestFixture]
public sealed class FileAccessTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid CompanyId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => FileAccessTests.Now;
    }

    private sealed class StubUser : ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Guid? UserId { get; } = FileAccessTests.UserId;
        public Guid? CompanyId { get; } = FileAccessTests.CompanyId;
    }

    /// <summary>Bellek içi depo — içeriğin nereden geldiği testin konusu değil.</summary>
    /// <summary>Tek depolu kayıt: hangi disk sorulursa aynı bellek deposunu verir.</summary>
    private sealed class SingleStorageRegistry(IFileStorage storage) : IFileStorageRegistry
    {
        public IFileStorage Default => storage;
        public IFileStorage For(string disk) => storage;
    }

    private sealed class MemoryStorage : IFileStorage
    {
        private readonly Dictionary<string, byte[]> _objects = [];

        public string Disk => "memory";

        public Task<StoredObject> SaveAsync(
            Stream content, string key, string contentType, CancellationToken ct = default)
        {
            using var ms = new MemoryStream();
            content.CopyTo(ms);
            _objects[key] = ms.ToArray();
            return Task.FromResult(new StoredObject(key, ms.Length, Disk));
        }

        public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default) =>
            Task.FromResult<Stream?>(_objects.TryGetValue(key, out var bytes)
                ? new MemoryStream(bytes)
                : null);

        public Task DeleteAsync(string key, CancellationToken ct = default)
        {
            _objects.Remove(key);
            return Task.CompletedTask;
        }

        /// <summary>Yerel disk gibi davranır: doğrudan adres yok.</summary>
        public Task<string?> GetUrlAsync(string key, CancellationToken ct = default) =>
            Task.FromResult<string?>(null);
    }

    private TestApplicationDbContext _db = null!;
    private MemoryStorage _storage = null!;
    private DownloadFileHandler _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _storage = new MemoryStorage();
        _handler = new DownloadFileHandler(
            _db, new SingleStorageRegistry(_storage), new StubUser(), new FixedClock());
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<StoredFile> SeedAsync(string type, string name = "belge.pdf")
    {
        var key = $"co/{Guid.NewGuid():N}";
        await _storage.SaveAsync(new MemoryStream([1, 2, 3]), key, "application/pdf");

        var file = StoredFile.Create(name, "application/pdf", 3, key, "memory", type);
        file.CompanyId = CompanyId;

        _db.Files.Add(file);
        await _db.SaveChangesAsync();
        return file;
    }

    /// <summary>
    /// Diske göre depo seçen kayıt: yeni yüklemeler varsayılana gider, eski dosyalar
    /// kendi diskinden okunur.
    /// </summary>
    private sealed class TwoDiskRegistry(IFileStorage current, IFileStorage legacy) : IFileStorageRegistry
    {
        public IFileStorage Default => current;
        public IFileStorage For(string disk) => disk == "legacy" ? legacy : current;
    }

    [Test]
    public async Task Varsayilan_disk_degisse_de_eski_dosya_indirilebilir()
    {
        // Eski dosya başka bir arka uçta duruyor; aktif depo onu tanımıyor.
        var legacy = new MemoryStorage();
        var key = $"co/{Guid.NewGuid():N}";
        await legacy.SaveAsync(new MemoryStream([9, 9, 9]), key, "application/pdf");

        var file = StoredFile.Create("eski.pdf", "application/pdf", 3, key, "legacy", "document");
        file.CompanyId = CompanyId;
        _db.Files.Add(file);
        await _db.SaveChangesAsync();

        var handler = new DownloadFileHandler(
            _db, new TwoDiskRegistry(_storage, legacy), new StubUser(), new FixedClock());

        var download = await handler.Handle(new DownloadFileQuery(file.Id), default);

        // Kayıt olmasaydı aktif depodan okunur ve dosya 404 verirdi: meta veri duruyor
        // ama içerik "kayıp" görünürdü.
        Assert.That(download, Is.Not.Null);
        Assert.That(download!.FileName, Is.EqualTo("eski.pdf"));
    }

    [Test]
    public async Task Dosya_indirme_ucundan_okunur()
    {
        var file = await SeedAsync("proof");

        var download = await _handler.Handle(new DownloadFileQuery(file.Id), default);

        Assert.That(download, Is.Not.Null);
        Assert.That(download!.FileName, Is.EqualTo("belge.pdf"));
    }

    [Test]
    public async Task Olmayan_dosya_null_doner()
    {
        Assert.That(await _handler.Handle(new DownloadFileQuery(Guid.CreateVersion7()), default), Is.Null);
    }

    [Test]
    public async Task Icerigi_silinmis_kayit_null_doner()
    {
        // Meta veri var ama depoda içerik yok: akış açılamaz, boş dosya sunulmaz.
        var file = await SeedAsync("proof");
        await _storage.DeleteAsync(file.StorageKey);

        Assert.That(await _handler.Handle(new DownloadFileQuery(file.Id), default), Is.Null);
    }

    // ── Denetim izi ──────────────────────────────────────────────────────────

    [Test]
    public async Task Ozel_nitelikli_belgenin_indirilmesi_ize_yazilir()
    {
        var file = await SeedAsync("compliance-document", "saglik-raporu.pdf");

        await _handler.Handle(new DownloadFileQuery(file.Id), default);

        var trail = await _db.AuditTrails.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(trail.AuditType, Is.EqualTo(AuditType.Access));
            Assert.That(trail.UserId, Is.EqualTo(UserId));
            Assert.That(trail.TableName, Is.EqualTo(nameof(StoredFile)));
            Assert.That(trail.PrimaryKey["Id"], Is.EqualTo(file.Id));
            Assert.That(trail.NewValues!["OriginalName"], Is.EqualTo("saglik-raporu.pdf"));
        });
    }

    [Test]
    public async Task Siradan_belge_izi_gurultuye_bogmaz()
    {
        // Her indirmeyi kaydetmek izi kullanılamaz hâle getirir; asıl aranan kayıt kaybolur.
        await _handler.Handle(new DownloadFileQuery((await SeedAsync("proof")).Id), default);

        Assert.That(await _db.AuditTrails.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task Her_indirme_ayri_kayit_birakir()
    {
        var file = await SeedAsync("payroll", "bordro.pdf");

        await _handler.Handle(new DownloadFileQuery(file.Id), default);
        await _handler.Handle(new DownloadFileQuery(file.Id), default);

        Assert.That(await _db.AuditTrails.CountAsync(), Is.EqualTo(2));
    }

    [TestCase("compliance-document", true)]
    [TestCase("health-report", true)]
    [TestCase("payroll", true)]
    [TestCase("identity", true)]
    [TestCase("Contract", true, Description = "Tür adı büyük/küçük harften bağımsız")]
    [TestCase("proof", false)]
    [TestCase("photo", false)]
    [TestCase(null, false)]
    public async Task Ize_yazilan_turler(string? type, bool logged)
    {
        var file = await SeedAsync(type ?? "");

        await _handler.Handle(new DownloadFileQuery(file.Id), default);

        Assert.That(await _db.AuditTrails.CountAsync(), Is.EqualTo(logged ? 1 : 0));
    }

    // ── Adres üretimi ────────────────────────────────────────────────────────

    [Test]
    public void Indirme_yolu_kimlik_dogrulamali_uca_gider()
    {
        var id = Guid.Parse("33333333-3333-3333-3333-333333333333");

        Assert.That(FileDto.DownloadRoute(id),
            Is.EqualTo("/int/v1/files/33333333-3333-3333-3333-333333333333/download"));
    }
}
