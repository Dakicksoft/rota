using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.ServiceQuotes.CreateServiceQuote;
using Rota.Application.Features.ServiceQuotes.PreviewQuote;
using Rota.Domain.Pricing;

namespace Rota.Api.Endpoints;

/// <summary>Fiyat teklifi uçları (konsol). Önizleme kalıcı değildir; oluşturma ServiceQuote kaydeder.</summary>
public sealed class ServiceQuotesEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/service-quotes").WithTags("service-quotes").RequireAuthorization();

        group.MapPost("/preview", async (PreviewQuoteQuery query, ISender sender) =>
                await sender.Send(query) is { } breakdown ? Results.Ok(breakdown) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsQuoteService)
            .Produces<QuoteBreakdown>()
            .WithSummary("Fiyat önizle (kalıcı değil)")
            .WithDescription("Bir tarifeye göre mesafe/durak/koli/kapıda ödeme girdisiyle dökümü hesaplar.");

        group.MapPost("/", async (CreateServiceQuoteCommand command, ISender sender) =>
                await sender.Send(command) is { } result ? Results.Ok(result) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsQuoteService)
            .Produces<CreateQuoteResult>()
            .WithSummary("Fiyat teklifi oluştur (kalıcı)");
    }
}
