using Mediator;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Orders.Proofs;
using Rota.Infrastructure.EInvoice;

namespace Rota.Api.Endpoints;

/// <summary>
/// Teslim kanıtı uçları (konsol).
///
/// <para>Kanıtlar sürücü uygulamasından yükleniyordu ama konsolda görülecek hiçbir yer
/// yoktu: dosya listesinde adıyla (<c>imza.png</c>) duruyor, hangi siparişe ait olduğu
/// görünmüyordu. Siparişe bağlı olarak gösterildiği tek yer müşteri portalıydı — yani
/// kanıtı müşteri görebiliyor, teslimatı yapan şirket göremiyordu.</para>
///
/// <para>Üç uç: liste, tek dosya ve belge. Üçü de <see cref="Permissions.FleetOpsViewOrder"/>
/// istiyor — siparişi görebilen kanıtını da görebilmeli, kanıt için ayrı bir izin kalemi
/// pratikte "kimsede yok" demek olurdu.</para>
/// </summary>
public sealed class OrderProofEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/orders").WithTags("orders").RequireAuthorization();

        group.MapGet("/{id:guid}/proofs", async (Guid id, ISender sender) =>
                Results.Ok(await sender.Send(new GetOrderProofsQuery(id))))
            .RequireAuthorization(Permissions.FleetOpsViewOrder)
            .Produces<IReadOnlyList<OrderProofDto>>()
            .WithSummary("Siparişin teslim kanıtları")
            .WithDescription("İmza ve fotoğraflar, yükleme sırasıyla.");

        group.MapGet("/{id:guid}/proofs/{proofId:guid}/file", async (
                Guid id, Guid proofId, ISender sender, CancellationToken ct) =>
            {
                var download = await sender.Send(new GetOrderProofFileQuery(id, proofId), ct);

                return download is null
                    ? Results.NotFound()
                    : Results.File(download.Stream, download.ContentType, download.FileName);
            })
            .RequireAuthorization(Permissions.FleetOpsViewOrder)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Teslim kanıtı dosyası")
            .WithDescription("Erişim sipariş → kanıt → dosya zinciriyle doğrulanıyor; "
                             + "konsolun genel dosya izni gerekmiyor.");

        group.MapGet("/{id:guid}/proofs/pdf", async (
                Guid id, ISender sender, IDocumentPdfService pdf,
                IOptions<EInvoiceSettings> company, ICompanyClock clock, CancellationToken ct) =>
            {
                var pack = await sender.Send(new GetOrderProofPackQuery(id), ct);
                if (pack is null) return Results.NotFound();

                // Belge portalınkiyle aynı yerden kuruluyor: müşteriyle şirketin elindeki
                // çıktı birbirinden farklı olmamalı.
                var document = ProofDocument.From(pack, DocumentIssuers.From(company.Value), clock);

                return Results.File(
                    pdf.RenderProofOfDelivery(document), "application/pdf",
                    $"teslim-kaniti-{pack.OrderNumber}.pdf");
            })
            .RequireAuthorization(Permissions.FleetOpsViewOrder)
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Teslim kanıtı belgesi (PDF)")
            .WithDescription("İmza, fotoğraf, açıklama ve siparişin künyesi tek belgede.");
    }
}
