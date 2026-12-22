using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Drivers.GetDriverTrack;
using Rota.Domain.Entities;

// Namespace klasör adını izlemiyor: "Rota.Tests.Fleet", Fleet entity'siyle çakışıp
// TestApplicationDbContext'in DbSet<Fleet> tanımını bozuyor. Komşu ActorEntityTests de
// aynı sebeple Rota.Tests.Actors kullanıyor.
namespace Rota.Tests.Actors;

/// <summary>
/// Sürücünün konum izi (canlı haritada marker'a tıklayınca çizilen rota).
///
/// <para><c>Position</c> kırıntıları her konum bildiriminde yazılıyordu ama okuyan bir uç
/// yoktu: harita yalnızca son noktayı biliyordu. Buradaki testler izin doğru uçtan
/// kesildiğini ve doğru yöne sıralandığını tutuyor — ikisi de sessizce ters dönebilecek
/// ve ekranda makul görünecek şeyler.</para>
/// </summary>
[TestFixture]
public sealed class DriverTrackTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid DriverId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => DriverTrackTests.Now;
    }

    private TestApplicationDbContext _db = null!;
    private GetDriverTrackHandler _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _handler = new GetDriverTrackHandler(_db, new FixedClock());
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    /// <summary>Verilen dakika kadar <see cref="Now"/>'dan önce kaydedilmiş bir kırıntı.</summary>
    private void Record(int minutesAgo, double lng, double lat, Guid? subjectId = null, string type = "driver")
    {
        _db.Positions.Add(Position.Record(
            type, subjectId ?? DriverId, lng, lat, Now.AddMinutes(-minutesAgo)));
    }

    private async Task<IReadOnlyList<TrackPointDto>> TrackAsync(int hours = 4, int limit = 500) =>
        await _handler.Handle(new GetDriverTrackQuery(DriverId, hours, limit), CancellationToken.None);

    [Test]
    public async Task Iz_eskiden_yeniye_siralanir()
    {
        Record(30, 29.01, 41.01);
        Record(10, 29.03, 41.03);
        Record(20, 29.02, 41.02);
        await _db.SaveChangesAsync();

        var track = await TrackAsync();

        Assert.Multiple(() =>
        {
            Assert.That(track, Has.Count.EqualTo(3));
            Assert.That(track[0].RecordedAt, Is.EqualTo(Now.AddMinutes(-30)));
            Assert.That(track[2].RecordedAt, Is.EqualTo(Now.AddMinutes(-10)));
            // Çizgi haritaya bu sırayla veriliyor; ters dönerse rota geriye doğru çizilir.
            Assert.That(track[0].Longitude, Is.EqualTo(29.01));
            Assert.That(track[2].Longitude, Is.EqualTo(29.03));
        });
    }

    [Test]
    public async Task Pencere_disindaki_noktalar_alinmaz()
    {
        Record(30, 29.01, 41.01);
        Record(5 * 60, 28.50, 40.50);   // 5 saat önce — 4 saatlik pencerenin dışında
        await _db.SaveChangesAsync();

        var track = await TrackAsync(hours: 4);

        Assert.Multiple(() =>
        {
            Assert.That(track, Has.Count.EqualTo(1));
            Assert.That(track[0].Longitude, Is.EqualTo(29.01));
        });
    }

    [Test]
    public async Task Tavan_asilinca_en_yeni_noktalar_korunur()
    {
        // Tavanın hangi uçtan kestiği izin anlamını değiştiriyor: baştan alsaydı, kesilen
        // iz sürücünün şu anki konumuna hiç ulaşmaz ve harita eski bir rotayı gösterirdi.
        for (var minutesAgo = 60; minutesAgo >= 1; minutesAgo--)
            Record(minutesAgo, 29.0 + minutesAgo / 1000d, 41.0);

        await _db.SaveChangesAsync();

        var track = await TrackAsync(limit: 10);

        Assert.Multiple(() =>
        {
            Assert.That(track, Has.Count.EqualTo(10));
            // En yeni 10 nokta: 10 dk önce … 1 dk önce, eskiden yeniye sıralı.
            Assert.That(track[0].RecordedAt, Is.EqualTo(Now.AddMinutes(-10)));
            Assert.That(track[9].RecordedAt, Is.EqualTo(Now.AddMinutes(-1)));
        });
    }

    [Test]
    public async Task Baska_ozne_karismaz()
    {
        Record(10, 29.01, 41.01);
        Record(10, 28.00, 40.00, subjectId: Guid.Parse("44444444-4444-4444-4444-444444444444"));
        // Aynı kimlikli bir araç kırıntısı: SubjectType ayrımı düşerse iz araç ve sürücü
        // noktalarının karışımı olurdu.
        Record(10, 27.00, 39.00, type: "vehicle");
        await _db.SaveChangesAsync();

        var track = await TrackAsync();

        Assert.Multiple(() =>
        {
            Assert.That(track, Has.Count.EqualTo(1));
            Assert.That(track[0].Longitude, Is.EqualTo(29.01));
        });
    }

    [Test]
    public async Task Kaydi_olmayan_surucu_bos_doner()
    {
        var track = await TrackAsync();
        Assert.That(track, Is.Empty);
    }
}
