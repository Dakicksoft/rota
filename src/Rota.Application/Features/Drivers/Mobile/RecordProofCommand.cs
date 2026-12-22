using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Files.UploadFile;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Drivers.Mobile;

/// <summary>Kaydedilen teslim kanıtı.</summary>
public sealed record DriverProofResult(Guid ProofId, string PublicId, Guid FileId);

/// <summary>
/// Sürücünün yüklediği teslim kanıtını (imza ya da fotoğraf) kaydeder.
///
/// <para>Dosya yükleme ve <see cref="Proof"/> kaydı tek komutta: ikisini ayrı çağrılara
/// bölmek, yüklenmiş ama hiçbir siparişe bağlanmamış dosyalar bırakırdı — sürücü ikinci
/// çağrıdan önce kapsama dışına çıktığında olan tam olarak bu.</para>
///
/// <para><see cref="Kind"/> kanıtın ne olduğunu söylüyor (imza / fotoğraf); aynı sipariş
/// için birden fazla kanıt olabiliyor ve konsolda hangisinin ne olduğu ayırt edilmeli.</para>
/// </summary>
public sealed record RecordDriverProofCommand(
    Guid OrderId, Stream Content, string FileName, string ContentType, long Size,
    string Kind, string? Remarks) : IRequest<DriverProofResult?>;

internal sealed class RecordDriverProofHandler(IApplicationDbContext db, ISender sender)
    : IRequestHandler<RecordDriverProofCommand, DriverProofResult?>
{
    public async ValueTask<DriverProofResult?> Handle(
        RecordDriverProofCommand request, CancellationToken cancellationToken)
    {
        // Sipariş kontrolü burada da yapılıyor. Uç zaten atamayı doğruluyor ama bu komut
        // ileride başka bir yerden çağrılırsa kanıt, var olmayan bir siparişe bağlanabilirdi.
        if (!await db.Orders.AsNoTracking().AnyAsync(o => o.Id == request.OrderId, cancellationToken))
            return null;

        var file = await sender.Send(new UploadFileCommand(
            request.Content, request.FileName, request.ContentType, request.Size, "proof"), cancellationToken);

        var proof = Proof.Create(
            request.OrderId, request.OrderId, "order", file.Id, request.Remarks,
            rawData: null,
            // Kanıtın türü jsonb alanında: konsol imzayı fotoğraftan ayırt edebilmeli.
            data: $"{{\"kind\":\"{request.Kind}\"}}");

        db.Proofs.Add(proof);
        await db.SaveChangesAsync(cancellationToken);

        return new DriverProofResult(proof.Id, proof.PublicId, file.Id);
    }
}
