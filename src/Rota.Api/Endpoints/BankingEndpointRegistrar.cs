using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Ledger.Banking;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Banka hesabı ve ekstre uçları. Eşleştirme muhasebe kaydı doğurduğu için tahsilat
/// yetkisiyle korunur.
/// </summary>
public sealed class BankingEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/banking").WithTags("banking").RequireAuthorization();

        group.MapGet("/accounts", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetBankAccountsQuery())))
            .RequireAuthorization(Permissions.LedgerListWallet)
            .Produces<IReadOnlyList<BankAccountDto>>()
            .WithSummary("Banka hesapları ve bekleyen hareket sayısı");

        group.MapPost("/accounts", async (AccountBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new CreateBankAccountCommand(
                    body.Name, body.BankName, body.Branch, body.Iban, body.AccountNumber,
                    body.Currency, body.LedgerAccountCode, body.OpeningBalance)) }))
            .RequireAuthorization(Permissions.LedgerManageWallet)
            .WithSummary("Banka hesabı tanımla");

        group.MapGet("/transactions", async (
                ISender sender, Guid? bankAccountId = null, BankMatchStatus? status = null,
                int page = 1, int pageSize = 50) =>
                TypedResults.Ok(await sender.Send(new GetBankTransactionsQuery(
                    bankAccountId, status, page, pageSize))))
            .RequireAuthorization(Permissions.LedgerListWallet)
            .Produces<PaginatedResult<BankTransactionDto>>()
            .WithSummary("Ekstre hareketleri");

        group.MapPost("/accounts/{id:guid}/import", async (Guid id, ImportBody body, ISender sender) =>
                TypedResults.Ok(await sender.Send(new ImportStatementCommand(
                    id, body.Csv, body.AutoMatch))))
            .RequireAuthorization(Permissions.LedgerManageWallet)
            .Produces<StatementImportResult>()
            .WithSummary("CSV ekstre içe aktar (tarih;açıklama;tutar;referans;bakiye)");

        group.MapGet("/transactions/{id:guid}/suggestions", async (Guid id, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetMatchSuggestionsQuery(id))))
            .RequireAuthorization(Permissions.LedgerListWallet)
            .Produces<IReadOnlyList<MatchSuggestionDto>>()
            .WithSummary("Eşleşme adayları (puanlı)");

        group.MapPost("/transactions/{id:guid}/match", async (Guid id, MatchBody body, ISender sender) =>
            {
                var result = await sender.Send(new MatchTransactionCommand(id, body.TargetId, body.TargetType));
                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageWallet)
            .WithSummary("Hareketi belgeye eşle");

        group.MapPost("/transactions/{id:guid}/unmatch", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new UnmatchTransactionCommand(id));
                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageWallet)
            .WithSummary("Eşleşmeyi geri al (ters kayıtla)");

        group.MapPost("/transactions/{id:guid}/ignore", async (Guid id, IgnoreBody body, ISender sender) =>
            {
                var result = await sender.Send(new IgnoreTransactionCommand(id, body.Reason));
                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageWallet)
            .WithSummary("Banka masrafı/faiz olarak işaretle ve giderleştir");
    }

    public sealed record AccountBody(
        string Name, string BankName, string? Branch, string? Iban, string? AccountNumber,
        string? Currency, string? LedgerAccountCode, long OpeningBalance = 0);

    public sealed record ImportBody(string Csv, bool AutoMatch = true);
    public sealed record MatchBody(Guid TargetId, string TargetType);
    public sealed record IgnoreBody(string Reason);
}
