using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Ai;

namespace Rota.Api.Endpoints;

/// <summary>
/// Operasyon copilot'u uçları. Erişim <c>ai:use:copilot</c> iznine bağlıdır; ancak asistanın
/// <b>görebildiği veri ve önerebildiği işlemler kullanıcının diğer izinleriyle sınırlıdır</b> —
/// bu izin bir yetki genişletmesi değildir.
/// </summary>
public sealed class AiEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ai").WithTags("ai-copilot").RequireAuthorization();

        group.MapGet("/sessions", async (ISender sender, bool includeArchived = false) =>
                TypedResults.Ok(await sender.Send(new GetAiSessionsQuery(includeArchived))))
            .RequireAuthorization(Permissions.AiUseCopilot)
            .Produces<IReadOnlyList<AiSessionDto>>()
            .WithSummary("Sohbet oturumlarını listele");

        group.MapPost("/sessions", async (CreateAiSessionCommand command, ISender sender) =>
                await sender.Send(command) is { } dto ? Results.Ok(dto) : Results.Unauthorized())
            .RequireAuthorization(Permissions.AiUseCopilot)
            .Produces<AiSessionDto>()
            .WithSummary("Yeni sohbet başlat");

        group.MapGet("/sessions/{id:guid}/tasks", async (Guid id, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetAiTasksQuery(id))))
            .RequireAuthorization(Permissions.AiUseCopilot)
            .Produces<IReadOnlyList<AiTaskDto>>()
            .WithSummary("Sohbetin turlarını getir");

        group.MapPost("/ask", async (AskCopilotCommand command, ISender sender) =>
            {
                var result = await sender.Send(command);
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .RequireAuthorization(Permissions.AiUseCopilot)
            .Produces<CopilotAnswer>()
            .WithSummary("Asistana sor (yanıt + varsa onay bekleyen işlem önerisi)");

        group.MapPost("/tasks/{id:guid}/approve", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new ApproveCopilotActionCommand(id));
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .RequireAuthorization(Permissions.AiUseCopilot)
            .Produces<CopilotActionResult>()
            .WithSummary("Önerilen işlemi onayla ve uygula");

        group.MapPost("/tasks/{id:guid}/reject", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new RejectCopilotActionCommand(id));
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .RequireAuthorization(Permissions.AiUseCopilot)
            .Produces<CopilotActionResult>()
            .WithSummary("Önerilen işlemi reddet");

        group.MapGet("/tasks/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetAiTaskQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.AiViewAudit)
            .Produces<AiTaskDetailDto>()
            .WithSummary("Görevin denetim izi (çalışan yetenekler, engellenenler, maliyet)");

        group.MapGet("/capabilities", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetAiCapabilitiesQuery())))
            .RequireAuthorization(Permissions.AiUseCopilot)
            .Produces<IReadOnlyList<AiCapabilityDto>>()
            .WithSummary("Asistanın bu kullanıcı için kullanabildiği yetenekler");
    }
}
