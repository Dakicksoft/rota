using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Flow;

namespace Rota.Application.Features.Drivers.Mobile;

/// <summary>Sürücünün mobil uygulamada gördüğü kendi kaydı.</summary>
/// <param name="MustChangePassword">
/// Hesap geçici parolayla açıldı ve sürücü kendi parolasını henüz kurmadı. Bayrak kalkana
/// kadar oturum yalnızca parola değiştirmeye yetiyor — uygulama da başka ekran açmıyor,
/// sunucu da başka uç kabul etmiyor.
/// </param>
public sealed record DriverProfileDto(
    Guid Id, string PublicId, string Name, string? Phone, string Status, string StatusLabel,
    Guid? VehicleId, string? VehicleName, Guid? CurrentJobId, bool MustChangePassword = false);

/// <summary>
/// Oturumu açan kullanıcının sürücü kaydını bulur.
///
/// <para>Mobil uygulamanın tüm yetkilendirmesi bunun üzerine kuruluyor: kullanıcının
/// bir sürücü kaydı yoksa sürücü uçlarına hiç girmiyor. Konsol kullanıcısı olmak
/// yetmiyor — sürücü olmak gerekiyor.</para>
/// </summary>
public sealed record GetDriverByUserQuery(Guid UserId) : IRequest<DriverProfileDto?>;

internal sealed class GetDriverByUserHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetDriverByUserQuery, DriverProfileDto?>
{
    /// <summary>
    /// Çevrimiçilik damgasının yeniden yazılma sıklığı. Uygulama görev listesini de düzenli
    /// çekiyor; her istekte UPDATE atmak, hiçbir şey değiştirmeyen bir yazma trafiği üretirdi.
    /// </summary>
    private static readonly TimeSpan TouchInterval = TimeSpan.FromSeconds(30);

    public async ValueTask<DriverProfileDto?> Handle(GetDriverByUserQuery request, CancellationToken cancellationToken)
    {
        var driver = await db.Drivers.AsNoTracking()
            .FirstOrDefaultAsync(d => d.UserId == request.UserId, cancellationToken);

        if (driver is null) return null;

        var account = await db.Users.AsNoTracking()
            .Where(u => u.Id == request.UserId)
            .Select(u => new { u.IsActive, u.MustChangePassword })
            .FirstOrDefaultAsync(cancellationToken);

        // Askıya alınan hesap sürücü sayılmıyor. Kontrol burada çünkü konsolun "hesabı
        // askıya al" düğmesine basan yönetici, sürücünün telefonunun da kapandığını
        // varsayıyor — jeton süresi dolana kadar iş görmeye devam etmesi, askıya almayı
        // anlamsız kılardı. Çağıran uçlar buna "sürücü kaydı yok" muamelesi yapıyor;
        // gösterilen mesaj ("yöneticinizle görüşün") her iki durumda da doğru yönlendirme.
        if (account is null || !account.IsActive) return null;

        // ── Çevrimiçilik ────────────────────────────────────────────────────────
        // Bu sorgu her /driver/v1 çağrısında geçiyor; "sürücü uygulaması şu an çalışıyor"
        // bilgisinin tek güvenilir kaynağı burası. Yalnızca konum bildirimine bağlansaydı,
        // konum iznini reddeden sürücü hiç çevrimiçi görünmezdi.
        //
        // Okuma yolunda yazmak alışıldık değil ama alternatifi her uca ayrı bir çağrı
        // eklemekti — biri unutulduğunda sessizce çevrimdışı görünen bir sürücü demek.
        // Hedefli UPDATE kullanılıyor: kayıt AsNoTracking okundu ve izlenmiyor.
        var now = dateTime.Now;
        var cutoff = now - TouchInterval;

        if (driver.LastSeenAt is null || driver.LastSeenAt < cutoff)
        {
            await db.Drivers
                .Where(d => d.Id == driver.Id && (d.LastSeenAt == null || d.LastSeenAt < cutoff))
                .ExecuteUpdateAsync(
                    s => s.SetProperty(d => d.LastSeenAt, now).SetProperty(d => d.Online, true),
                    cancellationToken);
        }

        var vehicleName = driver.VehicleId is { } vehicleId
            ? await db.Vehicles.AsNoTracking().Where(v => v.Id == vehicleId)
                .Select(v => v.PlateNumber).FirstOrDefaultAsync(cancellationToken)
            : null;

        return new DriverProfileDto(
            driver.Id, driver.PublicId, driver.Name, driver.Phone,
            driver.Status, StatusLabels.Driver(driver.Status),
            driver.VehicleId, vehicleName, driver.CurrentJobId, account.MustChangePassword);
    }
}

/// <summary>Sürücünün görev listesindeki bir iş — adresler dâhil, telefonda tek ekranda okunacak kadar.</summary>
/// <param name="StopSequence">
/// İşin sefer planındaki durak sırası. Liste bu sırayla geliyor; numara ekranda da görünüyor ki
/// sürücü kâğıttaki/konsoldaki sırayla aynı işe baktığını doğrulayabilsin. Sefere bağlı olmayan
/// işte boş.
/// </param>
public sealed record DriverTaskDto(
    Guid Id, string PublicId, string Status, string StatusLabel, string Type,
    DateTime? ScheduledAt, bool PodRequired, string? Notes, string? TrackingCode,
    string? PickupAddress, string? DropoffAddress, string? CustomerName, string? CustomerPhone,
    double? DropoffLongitude, double? DropoffLatitude,
    int ParcelCount, IReadOnlyList<string> NextActivities,
    double? PickupLongitude = null, double? PickupLatitude = null,
    Guid? ManifestId = null, string? ManifestPublicId = null, int? StopSequence = null);

// ── Sefer (sürücünün rotası) ────────────────────────────────────────────────

/// <summary>Sürücünün seferindeki tek durak — alım durakları da dâhil.</summary>
/// <param name="OrderPublicId">
/// Teslim durağının iş numarası; alım durağı birden çok işe hizmet ettiği için boş. Takip kodu
/// varsa o, yoksa sistem kimliği: görev listesi ve konsol siparişi aynı numarayla gösteriyor,
/// sefer ekranı da aynısını göstermeli. Alan adı eski uygulama sürümleri için korunuyor.
/// </param>
public sealed record DriverStopDto(
    Guid Id, int Sequence, string StopType, string Status, string? Label,
    double? Longitude, double? Latitude, Guid? OrderId, string? OrderPublicId);

/// <summary>Sürücünün yürüttüğü sefer ve sıralı durakları.</summary>
public sealed record DriverManifestDto(
    Guid Id, string PublicId, string Status, IReadOnlyList<DriverStopDto> Stops);

/// <summary>
/// Sürücünün güncel seferi. Yolda olan sefer önceliklidir; yoksa en yakın taslak gösterilir —
/// sürücü yola çıkmadan da rotasını görebilmeli.
///
/// <para>Görev listesi siparişleri gösterir, bu uç <b>rotayı</b>: alım durakları siparişe bağlı
/// olmadığı için (bir depodan çok teslimat) görev listesinde hiç görünemiyorlar.</para>
/// </summary>
public sealed record GetDriverManifestQuery(Guid DriverId) : IRequest<DriverManifestDto?>;

internal sealed class GetDriverManifestHandler(IApplicationDbContext db)
    : IRequestHandler<GetDriverManifestQuery, DriverManifestDto?>
{
    public async ValueTask<DriverManifestDto?> Handle(
        GetDriverManifestQuery request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.AsNoTracking()
            .Where(m => m.DriverId == request.DriverId && (m.Status == "in_progress" || m.Status == "draft"))
            .OrderBy(m => m.Status == "in_progress" ? 0 : 1)
            .ThenBy(m => m.ScheduledDate ?? m.Created)
            .Select(m => new { m.Id, m.PublicId, m.Status })
            .FirstOrDefaultAsync(cancellationToken);

        if (manifest is null) return null;

        var stops = await db.ManifestStops.AsNoTracking()
            .Where(s => s.ManifestId == manifest.Id)
            .OrderBy(s => s.Sequence)
            .Select(s => new DriverStopDto(
                s.Id, s.Sequence, s.StopType, s.Status,
                db.Places.Where(p => p.Id == s.PlaceId).Select(p => p.Name).FirstOrDefault(),
                db.Places.Where(p => p.Id == s.PlaceId).Select(p => (double?)p.Location!.X).FirstOrDefault(),
                db.Places.Where(p => p.Id == s.PlaceId).Select(p => (double?)p.Location!.Y).FirstOrDefault(),
                s.OrderId,
                db.Orders.Where(o => o.Id == s.OrderId)
                    .Select(o => db.TrackingNumbers
                        .Where(t => t.Id == o.TrackingNumberId)
                        .Select(t => t.Code)
                        .FirstOrDefault() ?? o.PublicId)
                    .FirstOrDefault()))
            .ToListAsync(cancellationToken);

        return new DriverManifestDto(manifest.Id, manifest.PublicId, manifest.Status, stops);
    }
}

/// <summary>
/// Sürücüye atanmış işler.
///
/// <para>Varsayılan olarak yalnızca <b>açık</b> işler geliyor: sürücünün sorusu "şimdi ne
/// yapacağım", geçen haftanın listesi değil. Tamamlanmış ve iptal edilmiş işler ancak
/// açıkça istenince ekleniyor.</para>
///
/// <para><see cref="DriverId"/> istemciden değil, oturumdan geliyor. Parametre olsaydı
/// sürücü başkasının listesini isteyebilirdi.</para>
/// </summary>
public sealed record GetDriverTasksQuery(Guid DriverId, bool IncludeFinished = false)
    : IRequest<IReadOnlyList<DriverTaskDto>>;

internal sealed class GetDriverTasksHandler(IApplicationDbContext db)
    : IRequestHandler<GetDriverTasksQuery, IReadOnlyList<DriverTaskDto>>
{
    public async ValueTask<IReadOnlyList<DriverTaskDto>> Handle(
        GetDriverTasksQuery request, CancellationToken cancellationToken)
    {
        var query = db.Orders.AsNoTracking().Where(o => o.DriverAssignedId == request.DriverId);

        if (!request.IncludeFinished)
            query = query.Where(o => o.Status != "completed" && o.Status != "canceled");

        var orders = await query
            .OrderBy(o => o.ScheduledAt ?? o.Created)
            .Take(100)
            .ToListAsync(cancellationToken);

        if (orders.Count == 0) return [];

        // Sürücünün göreceği sıra, sefer planındaki durak sırasıdır: rota zaten orada
        // çözülmüş (alım önce, teslimler LIFO'ya göre). Planlanan saate göre sıralamak,
        // aynı saate düşen iki işi rastgele sıraya sokuyor ve sürücüyü şehirde ileri geri
        // gezdirebiliyordu.
        var orderIds = orders.Select(o => o.Id).ToList();

        var stopRows = await db.ManifestStops.AsNoTracking()
            .Where(s => s.OrderId != null && orderIds.Contains(s.OrderId.Value))
            .Join(db.Manifests.Where(m => m.DriverId == request.DriverId && m.Status != "cancelled"),
                s => s.ManifestId, m => m.Id,
                (s, m) => new { OrderId = s.OrderId!.Value, s.Sequence, ManifestStatus = m.Status, ManifestId = m.Id, m.PublicId })
            .ToListAsync(cancellationToken);

        // Bir iş normalde tek seferde olur; yine de birden çoksa yürüyen sefer öne alınır —
        // sürücünün şu an yaptığı iş, yarına planlanmış taslaktan önce gelmeli.
        var stopByOrder = stopRows
            .GroupBy(x => x.OrderId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(x => x.ManifestStatus == "in_progress" ? 0 : 1)
                      .ThenBy(x => x.Sequence)
                      .First());

        var ordered = orders
            .OrderBy(o => stopByOrder.ContainsKey(o.Id) ? 0 : 1)
            .ThenBy(o => stopByOrder.TryGetValue(o.Id, out var stop) ? stop.Sequence : int.MaxValue)
            .ThenBy(o => o.ScheduledAt ?? o.Created)
            .ToList();

        // Adresler ayrı sorgularla toplanıyor: gevşek referanslar arasında join,
        // sipariş sayısı azken tek tek sorgu açmaktan ucuz.
        var payloadIds = orders.Select(o => o.PayloadId).ToList();
        var payloads = await db.Payloads.AsNoTracking()
            .Where(p => payloadIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var placeIds = payloads.Values
            .SelectMany(p => new[] { p.PickupId, p.DropoffId })
            .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();

        var places = await db.Places.AsNoTracking()
            .Where(p => placeIds.Contains(p.Id))
            .Select(p => new
            {
                p.Id, p.Name, p.Street1, p.Building, p.Neighborhood,
                p.District, p.City, p.Location,
            })
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var customerIds = orders.Where(o => o.CustomerId.HasValue)
            .Select(o => o.CustomerId!.Value).Distinct().ToList();

        var customers = await db.Contacts.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name, c.Phone })
            .ToDictionaryAsync(c => c.Id, cancellationToken);

        var parcelCounts = await db.Parcels.AsNoTracking()
            .Where(p => payloadIds.Contains(p.PayloadId))
            .GroupBy(p => p.PayloadId)
            .Select(g => new { PayloadId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.PayloadId, x => x.Count, cancellationToken);

        var trackingIds = orders.Where(o => o.TrackingNumberId.HasValue)
            .Select(o => o.TrackingNumberId!.Value).ToList();

        var trackingCodes = await db.TrackingNumbers.AsNoTracking()
            .Where(t => trackingIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Code, cancellationToken);

        var configIds = orders.Where(o => o.OrderConfigId.HasValue)
            .Select(o => o.OrderConfigId!.Value).Distinct().ToList();

        var flows = await db.OrderConfigs.AsNoTracking()
            .Where(c => configIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Flow, cancellationToken);

        return ordered.Select(order =>
        {
            payloads.TryGetValue(order.PayloadId, out var payload);

            var pickup = Address(payload?.PickupId);
            var dropoff = Address(payload?.DropoffId);
            var dropoffPlace = payload?.DropoffId is { } d && places.TryGetValue(d, out var dp) ? dp : null;
            var pickupPlace = payload?.PickupId is { } p && places.TryGetValue(p, out var pp) ? pp : null;
            var stop = stopByOrder.GetValueOrDefault(order.Id);

            var customer = order.CustomerId is { } cid && customers.TryGetValue(cid, out var c) ? c : null;

            // Sonraki adımlar sunucuda hesaplanıyor: telefon akış JSON'unu bilmiyor ve
            // bilmemeli. Geçersiz bir düğmeyi gösterip sunucuya reddettirmek, sürücüyü
            // teslimat kapısında hata mesajıyla baş başa bırakırdı.
            var flowJson = order.OrderConfigId is { } configId && flows.TryGetValue(configId, out var f) ? f : null;
            var flow = OrderFlow.Parse(flowJson);
            var next = flow.Get(order.Status)?.Next ?? [];

            return new DriverTaskDto(
                order.Id, order.PublicId, order.Status,
                OrderFlow.Label(order.Status, order.Type), order.Type,
                order.ScheduledAt, order.PodRequired, order.Notes,
                order.TrackingNumberId is { } tid && trackingCodes.TryGetValue(tid, out var code) ? code : null,
                pickup, dropoff, customer?.Name, customer?.Phone,
                dropoffPlace?.Location?.X, dropoffPlace?.Location?.Y,
                parcelCounts.TryGetValue(order.PayloadId, out var count) ? count : 0,
                next.ToList(),
                pickupPlace?.Location?.X, pickupPlace?.Location?.Y,
                stop?.ManifestId, stop?.PublicId, stop?.Sequence);
        }).ToList();

        // Sürücünün telefonda okuyacağı tek satırlık adres. Boş alanlar atlanıyor:
        // "Kadıköy, , İstanbul" gibi bir metin, adresin eksik girildiğini değil
        // uygulamanın bozuk olduğunu düşündürüyor.
        string? Address(Guid? placeId)
        {
            if (placeId is not { } id || !places.TryGetValue(id, out var place)) return null;

            var parts = new[] { place.Street1, place.Building, place.Neighborhood, place.District, place.City }
                .Where(x => !string.IsNullOrWhiteSpace(x));

            var line = string.Join(", ", parts);

            return string.IsNullOrWhiteSpace(line) ? place.Name : $"{place.Name} — {line}";
        }
    }
}

/// <summary>
/// Siparişin gerçekten bu sürücüye atandığını doğrular.
///
/// <para>Sürücü uçlarının tamamı önce bunu çağırıyor. Olmasaydı sürücü, kimliğini bildiği
/// herhangi bir siparişin durumunu değiştirebilir, teslim kanıtı yükleyebilir ya da
/// parçalarını okutabilirdi.</para>
/// </summary>
public sealed record IsOrderAssignedToDriverQuery(Guid OrderId, Guid DriverId) : IRequest<bool>;

internal sealed class IsOrderAssignedToDriverHandler(IApplicationDbContext db)
    : IRequestHandler<IsOrderAssignedToDriverQuery, bool>
{
    public ValueTask<bool> Handle(IsOrderAssignedToDriverQuery request, CancellationToken cancellationToken) =>
        new(db.Orders.AsNoTracking()
            .AnyAsync(o => o.Id == request.OrderId && o.DriverAssignedId == request.DriverId, cancellationToken));
}
