using System.Text.Json;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Files.DownloadFile;
using Rota.Domain.Flow;

namespace Rota.Application.Features.Orders.Proofs;

/// <summary>Konsolda gösterilen teslim kanıtı.</summary>
/// <param name="Kind">İmza mı fotoğraf mı — sürücü uygulaması kaydederken yazıyor.</param>
/// <param name="FileId">Görüntü dosyası; yalnızca not olarak kaydedilmiş kanıtta null.</param>
public sealed record OrderProofDto(
    Guid Id, string PublicId, string Kind, string KindLabel,
    Guid? FileId, string? Remarks, DateTime? At);

/// <summary>
/// Kanıtın türü <see cref="Domain.Entities.Proof.Data"/> içinde jsonb olarak duruyor
/// (<c>{"kind":"signature"}</c>).
///
/// <para>Ayrı bir sütun değil çünkü alan Fleetbase şemasından geliyor ve serbest biçimli;
/// tür bilgisi de sonradan, sürücü uygulamasıyla birlikte eklendi. Eski kayıtlarda alan
/// boş olabiliyor — o zaman uydurmak yerine "kanıt" deniyor.</para>
/// </summary>
internal static class ProofKind
{
    public static string Read(string? data)
    {
        if (string.IsNullOrWhiteSpace(data)) return "";

        try
        {
            using var json = JsonDocument.Parse(data);

            return json.RootElement.TryGetProperty("kind", out var kind)
                   && kind.ValueKind == JsonValueKind.String
                ? kind.GetString() ?? ""
                : "";
        }
        catch (JsonException)
        {
            // Bozuk jsonb yüzünden kanıt listesi hiç açılmamalı: tür bilinmiyor sayılıyor.
            return "";
        }
    }

    public static string Label(string kind) => kind switch
    {
        "signature" => "İmza",
        "photo" => "Fotoğraf",
        _ => "Kanıt",
    };
}

/// <summary>
/// Bir siparişin teslim kanıtları (konsol).
///
/// <para><b>Neden portal sorgusunun kopyası değil:</b> portal tarafı erişimi
/// müşteri → sipariş zinciriyle doğruluyor; konsolda kapsamı şirket süzgeci ve
/// <c>fleet-ops:view:order</c> izni belirliyor. İkisini tek sorguda birleştirmek,
/// hangi kimliğin hangi kontrolü geçtiğini okunmaz hâle getirirdi.</para>
/// </summary>
public sealed record GetOrderProofsQuery(Guid OrderId) : IRequest<IReadOnlyList<OrderProofDto>>;

internal sealed class GetOrderProofsHandler(IApplicationDbContext db)
    : IRequestHandler<GetOrderProofsQuery, IReadOnlyList<OrderProofDto>>
{
    public async ValueTask<IReadOnlyList<OrderProofDto>> Handle(
        GetOrderProofsQuery request, CancellationToken cancellationToken)
    {
        // Şirket süzgeci global: başka şirketin siparişi hiç bulunamıyor ve kanıtına da
        // gidilemiyor. Yine de sipariş önce doğrulanıyor — kanıtı doğrudan sorgulamak,
        // var olmayan bir siparişte boş liste ile "kanıt yok"u aynı cevaba indirirdi.
        var exists = await db.Orders.AsNoTracking()
            .AnyAsync(o => o.Id == request.OrderId, cancellationToken);

        if (!exists) return [];

        var proofs = await db.Proofs.AsNoTracking()
            .Where(p => p.OrderId == request.OrderId)
            .OrderBy(p => p.Created)
            .Select(p => new { p.Id, p.PublicId, p.FileId, p.Remarks, p.Data, p.Created })
            .ToListAsync(cancellationToken);

        return proofs.Select(p =>
        {
            var kind = ProofKind.Read(p.Data);

            return new OrderProofDto(
                p.Id, p.PublicId, kind, ProofKind.Label(kind), p.FileId, p.Remarks, p.Created);
        }).ToList();
    }
}

/// <summary>
/// Kanıt dosyasının içeriği — <b>sipariş üzerinden</b>.
///
/// <para><b>Neden konsolun dosya ucundan geçmiyor:</b> <c>/int/v1/files/{id}/download</c>
/// <c>files:list:file</c> izni istiyor. Sipariş ekranını kullanan operasyon kullanıcısının
/// bu izni çoğu rolde yok; olsaydı da teslim kanıtını görmek için şirketin bütün dosya
/// deposuna yetki vermek gerekirdi. Burada erişim tek bir kanıtla sınırlı ve zincir
/// sipariş → kanıt → dosya olarak doğrulanıyor.</para>
/// </summary>
public sealed record GetOrderProofFileQuery(Guid OrderId, Guid ProofId) : IRequest<FileDownload?>;

internal sealed class GetOrderProofFileHandler(IApplicationDbContext db, ISender sender)
    : IRequestHandler<GetOrderProofFileQuery, FileDownload?>
{
    public async ValueTask<FileDownload?> Handle(
        GetOrderProofFileQuery request, CancellationToken cancellationToken)
    {
        var fileId = await db.Proofs.AsNoTracking()
            .Where(p => p.Id == request.ProofId && p.OrderId == request.OrderId && p.FileId != null)
            .Select(p => p.FileId)
            .FirstOrDefaultAsync(cancellationToken);

        return fileId is null
            ? null
            : await sender.Send(new DownloadFileQuery(fileId.Value), cancellationToken);
    }
}

/// <summary>Belgeye basılacak tek kanıt; görüntüsü olmayan kanıt yalnızca not taşır.</summary>
public sealed record OrderProofPackItem(string Label, byte[]? Image, string? Remarks, DateTime? At);

/// <summary>
/// Kanıt paketini basılabilir belgeye çevirir.
///
/// <para><b>Neden ortak:</b> aynı belgeyi hem konsol hem müşteri portalı veriyor. İki yerde
/// ayrı ayrı kurulsaydı, uyuşmazlıkta karşılaştırılan iki çıktı birbirinden farklı olurdu —
/// belgenin bütün değeri iki tarafın aynı şeyi görmesinde.</para>
/// </summary>
public static class ProofDocument
{
    public static ProofOfDeliveryDocument From(
        OrderProofPack pack, DocumentIssuer issuer, ICompanyClock clock)
    {
        // Boş alanlar belgeye hiç girmiyor: "Araç: —" satırı, aracın kaydedilmediğini değil
        // belgenin eksik üretildiğini düşündürürdü.
        var summary = new List<DocumentField> { new("Sipariş no", pack.OrderNumber) };

        Add("Takip no", pack.TrackingCode);
        Add("Durum", pack.StatusLabel);
        Add("Müşteri", pack.CustomerName);
        Add("Sürücü", pack.DriverName);
        Add("Araç", pack.VehicleLabel);
        Add("Alış adresi", pack.PickupAddress);
        Add("Teslim adresi", pack.DropoffAddress);
        Add("Sipariş tarihi", clock.Format(pack.OrderedAt, "dd.MM.yyyy HH:mm"));
        Add("Teslim tarihi", clock.Format(pack.DeliveredAt, "dd.MM.yyyy HH:mm"));

        return new ProofOfDeliveryDocument(
            issuer, pack.OrderNumber, summary,
            pack.Items
                .Select(i => new ProofOfDeliveryItem(i.Label, i.Image, i.Remarks, i.At))
                .ToList());

        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) summary.Add(new DocumentField(label, value));
        }
    }
}

/// <summary>
/// Teslim kanıtı belgesinin içeriği: siparişin künyesi ve kanıtların kendisi.
/// </summary>
public sealed record OrderProofPack(
    string OrderNumber, string StatusLabel, string? TrackingCode,
    string? CustomerName, string? DriverName, string? VehicleLabel,
    string? PickupAddress, string? DropoffAddress,
    DateTime? OrderedAt, DateTime? DeliveredAt,
    IReadOnlyList<OrderProofPackItem> Items);

/// <summary>
/// Teslim kanıtı belgesi için gereken her şeyi tek seferde toplar.
///
/// <para><b>Neden görüntüler de burada:</b> belge kanıtın kendisini taşımalı. Yalnızca
/// "imza var" yazan bir PDF, itiraz edildiğinde hiçbir şey kanıtlamaz — ki bu belgenin
/// var olma sebebi tam olarak o an.</para>
/// </summary>
public sealed record GetOrderProofPackQuery(Guid OrderId) : IRequest<OrderProofPack?>;

internal sealed class GetOrderProofPackHandler(IApplicationDbContext db, ISender sender)
    : IRequestHandler<GetOrderProofPackQuery, OrderProofPack?>
{
    public async ValueTask<OrderProofPack?> Handle(
        GetOrderProofPackQuery request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == request.OrderId, cancellationToken);

        if (order is null) return null;

        var payload = await db.Payloads.AsNoTracking()
            .Where(p => p.Id == order.PayloadId)
            .Select(p => new { p.PickupId, p.DropoffId })
            .FirstOrDefaultAsync(cancellationToken);

        var placeIds = new[] { payload?.PickupId, payload?.DropoffId }
            .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();

        var places = await db.Places.AsNoTracking()
            .Where(p => placeIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Street1, p.Building, p.Neighborhood, p.District, p.City })
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var customerName = order.CustomerId is { } customerId
            ? await db.Contacts.AsNoTracking()
                .Where(c => c.Id == customerId).Select(c => c.Name)
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        var driverName = order.DriverAssignedId is { } driverId
            ? await db.Drivers.AsNoTracking()
                .Where(d => d.Id == driverId).Select(d => d.Name)
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        var vehicle = order.VehicleAssignedId is { } vehicleId
            ? await db.Vehicles.AsNoTracking()
                .Where(v => v.Id == vehicleId).Select(v => new { v.Name, v.PlateNumber })
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        string? trackingCode = null;
        DateTime? deliveredAt = null;

        if (order.TrackingNumberId is { } trackingId)
        {
            trackingCode = await db.TrackingNumbers.AsNoTracking()
                .Where(t => t.Id == trackingId).Select(t => t.Code)
                .FirstOrDefaultAsync(cancellationToken);

            // Teslim anı takip geçmişinden: siparişin son durumu hangi anda yazıldıysa o.
            // Kanıtın yüklenme saatini teslim saati saymak yanlış olurdu — sürücü kapsama
            // girdiğinde yükleyebiliyor ve aradaki fark saatler olabilir.
            deliveredAt = await db.TrackingStatuses.AsNoTracking()
                .Where(s => s.TrackingNumberId == trackingId && s.Status == order.Status)
                .OrderByDescending(s => s.Created)
                .Select(s => (DateTime?)s.Created)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var proofs = await sender.Send(new GetOrderProofsQuery(request.OrderId), cancellationToken);

        var items = new List<OrderProofPackItem>(proofs.Count);

        foreach (var proof in proofs)
        {
            items.Add(new OrderProofPackItem(
                proof.KindLabel, await ImageAsync(proof.FileId), proof.Remarks, proof.At));
        }

        return new OrderProofPack(
            order.PublicId, OrderFlow.Label(order.Status, order.Type), trackingCode,
            customerName, driverName,
            vehicle is null
                ? null
                : string.IsNullOrWhiteSpace(vehicle.PlateNumber)
                    ? vehicle.Name
                    : $"{vehicle.Name} ({vehicle.PlateNumber})",
            Address(payload?.PickupId), Address(payload?.DropoffId),
            order.Created, deliveredAt, items);

        string? Address(Guid? placeId)
        {
            if (placeId is not { } id || !places.TryGetValue(id, out var place)) return null;

            var line = string.Join(", ", new[]
                {
                    place.Street1, place.Building, place.Neighborhood, place.District, place.City,
                }
                .Where(part => !string.IsNullOrWhiteSpace(part)));

            return string.IsNullOrWhiteSpace(line) ? null : line;
        }

        // Yalnızca görüntüler belgeye giriyor. Kanıt bir PDF ya da başka bir belgeyse
        // gömülmüyor: QuestPDF onu çizemez ve çizemediğinde belgenin tamamı patlar.
        async Task<byte[]?> ImageAsync(Guid? fileId)
        {
            if (fileId is not { } id) return null;

            var file = await sender.Send(new DownloadFileQuery(id), cancellationToken);

            if (file is null
                || !file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                return null;

            await using var stream = file.Stream;
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);

            return buffer.ToArray();
        }
    }
}
