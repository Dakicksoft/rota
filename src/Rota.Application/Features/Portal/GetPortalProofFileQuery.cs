using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Files.DownloadFile;
using Rota.Application.Features.Orders.Proofs;

namespace Rota.Application.Features.Portal;

/// <summary>Portalda gösterilen teslim kanıtı.</summary>
/// <param name="KindLabel">"İmza" / "Fotoğraf" — müşteri neye baktığını bilmeli.</param>
/// <param name="FileId">İndirilebilir dosya; imza/fotoğraf yoksa null (yalnızca not vardır).</param>
public sealed record PortalProofDto(
    Guid Id, string SubjectType, string KindLabel, Guid? FileId, string? Remarks, DateTime? At);

/// <summary>Bir sevkiyatın teslim kanıtları. Sahiplik siparişten doğrulanıyor.</summary>
public sealed record GetPortalProofsQuery(Guid OrderId, Guid CustomerId)
    : IRequest<IReadOnlyList<PortalProofDto>>;

internal sealed class GetPortalProofsHandler(IApplicationDbContext db)
    : IRequestHandler<GetPortalProofsQuery, IReadOnlyList<PortalProofDto>>
{
    public async ValueTask<IReadOnlyList<PortalProofDto>> Handle(
        GetPortalProofsQuery request, CancellationToken cancellationToken)
    {
        // Önce sahiplik: sipariş müşteriye ait değilse hiç kanıt dönmüyor. Kanıtı doğrudan
        // sorgulayıp sonra siparişi kontrol etmek, sıralamayı bozan bir düzenlemede
        // kontrolün atlanmasına açık kapı bırakırdı.
        var owns = await db.Orders.AsNoTracking()
            .AnyAsync(o => o.Id == request.OrderId && o.CustomerId == request.CustomerId, cancellationToken);

        if (!owns) return [];

        var proofs = await db.Proofs.AsNoTracking()
            .Where(p => p.OrderId == request.OrderId)
            .OrderBy(p => p.Created)
            .Select(p => new { p.Id, p.SubjectType, p.FileId, p.Remarks, p.Data, p.Created })
            .ToListAsync(cancellationToken);

        // Tür etiketi konsoldakiyle aynı yerden okunuyor: müşteriye "Kanıt", şirkete "İmza"
        // demek, aynı belgeyi iki farklı adla anmak olurdu.
        return proofs
            .Select(p => new PortalProofDto(
                p.Id, p.SubjectType, ProofKind.Label(ProofKind.Read(p.Data)),
                p.FileId, p.Remarks, p.Created))
            .ToList();
    }
}

/// <summary>
/// Portalın teslim kanıtı belgesi.
///
/// <para><b>Neden ayrı bir sorgu:</b> belgenin içeriği konsolla aynı ama erişim kontrolü
/// değil. Sahiplik burada, belge kurulmadan <b>önce</b> doğrulanıyor; paketi doğrudan
/// çağırıp sonra kontrol etmek, sıralamayı bozan bir düzenlemede başkasının teslimatını
/// müşteriye basmak demek olurdu.</para>
/// </summary>
public sealed record GetPortalProofPackQuery(Guid OrderId, Guid CustomerId)
    : IRequest<OrderProofPack?>;

internal sealed class GetPortalProofPackHandler(IApplicationDbContext db, ISender sender)
    : IRequestHandler<GetPortalProofPackQuery, OrderProofPack?>
{
    public async ValueTask<OrderProofPack?> Handle(
        GetPortalProofPackQuery request, CancellationToken cancellationToken)
    {
        var owns = await db.Orders.AsNoTracking()
            .AnyAsync(o => o.Id == request.OrderId && o.CustomerId == request.CustomerId,
                cancellationToken);

        return owns
            ? await sender.Send(new GetOrderProofPackQuery(request.OrderId), cancellationToken)
            : null;
    }
}

/// <summary>
/// Teslim kanıtı dosyasının içeriği.
///
/// <para><b>Neden ayrı bir sorgu:</b> konsolun dosya indirme ucu <c>files:list:file</c>
/// izni istiyor ve kimliği konsol kullanıcısından alıyor. Müşteri o yoldan geçemez;
/// geçebilseydi şirketin bütün dosyalarına erişirdi. Burada erişim tek bir kanıt
/// dosyasıyla sınırlı ve zinciri müşteri → sipariş → kanıt → dosya olarak doğrulanıyor.</para>
/// </summary>
public sealed record GetPortalProofFileQuery(Guid ProofId, Guid CustomerId) : IRequest<FileDownload?>;

internal sealed class GetPortalProofFileHandler(IApplicationDbContext db, ISender sender)
    : IRequestHandler<GetPortalProofFileQuery, FileDownload?>
{
    public async ValueTask<FileDownload?> Handle(
        GetPortalProofFileQuery request, CancellationToken cancellationToken)
    {
        // Zincirin tamamı tek sorguda: kanıt → siparişi → siparişin müşterisi. Aradaki
        // herhangi bir halka tutmazsa dosya hiç aranmıyor.
        var fileId = await db.Proofs.AsNoTracking()
            .Where(p => p.Id == request.ProofId && p.FileId != null)
            .Join(db.Orders.AsNoTracking(), p => p.OrderId, o => o.Id, (p, o) => new { p.FileId, o.CustomerId })
            .Where(x => x.CustomerId == request.CustomerId)
            .Select(x => x.FileId)
            .FirstOrDefaultAsync(cancellationToken);

        return fileId is null
            ? null
            : await sender.Send(new DownloadFileQuery(fileId.Value), cancellationToken);
    }
}
