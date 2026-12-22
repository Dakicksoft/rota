using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Features.Feedback;
using Rota.Domain.Enums;

namespace Rota.Api.Endpoints;

/// <summary>
/// Ürün geri bildirimi uçları. Gönderme her oturum açmış kullanıcıya açıktır (özel izin
/// gerektirmez — geri bildirim vermek bir ayrıcalık değil); listeleme ve yanıtlama da aynı
/// şirket kapsamında kalır, kiracı süzgeci bunu garanti eder.
/// </summary>
public sealed class FeedbackEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/feedback").WithTags("feedback").RequireAuthorization();

        group.MapGet("/", async (ISender sender,
                int page = 1, int pageSize = 20, FeedbackStatus? status = null, FeedbackType? type = null) =>
                TypedResults.Ok(await sender.Send(new GetFeedbacksQuery(page, pageSize, status, type))))
            .Produces<PaginatedResult<FeedbackDto>>()
            .WithSummary("Geri bildirimleri listele");

        group.MapPost("/", async (CreateFeedbackCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .WithSummary("Geri bildirim gönder");

        group.MapPost("/{id:guid}/status", async (Guid id, UpdateFeedbackStatusBody body, ISender sender) =>
                await sender.Send(new UpdateFeedbackStatusCommand(id, body.Status, body.Response))
                    ? Results.NoContent() : Results.NotFound())
            .WithSummary("Geri bildirimi yanıtla / durumunu güncelle");
    }

    public sealed record UpdateFeedbackStatusBody(FeedbackStatus Status, string? Response);
}
