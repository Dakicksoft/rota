using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Ledger.CurrentAccount;
using Rota.Domain.Ledger;

namespace Rota.Api.Endpoints;

/// <summary>
/// Cari hesap uçları. Ekstre müşteriye postalanan belgedir; mali rapor yetkisiyle korunur.
/// </summary>
public sealed class CurrentAccountEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/current-accounts")
            .WithTags("current-accounts").RequireAuthorization();

        group.MapGet("/", async (ISender sender, PartyKind? kind = null, bool openOnly = true) =>
                TypedResults.Ok(await sender.Send(new GetCurrentAccountsQuery(kind, openOnly))))
            .RequireAuthorization(Permissions.LedgerViewReport)
            .Produces<IReadOnlyList<CurrentAccountSummaryDto>>()
            .WithSummary("Cari listesi — bakiyesi olan müşteri ve tedarikçiler");

        group.MapGet("/{partyId:guid}", async (
                Guid partyId, ISender sender, PartyKind kind = PartyKind.Customer,
                DateOnly? from = null, DateOnly? to = null) =>
                await sender.Send(new GetCurrentAccountStatementQuery(partyId, kind, from, to)) is { } statement
                    ? Results.Ok(statement) : Results.NotFound())
            .RequireAuthorization(Permissions.LedgerViewReport)
            .Produces<CurrentAccountStatementDto>()
            .WithSummary("Cari hesap ekstresi (açılış, hareketler, yürüyen bakiye)");

        // Devir: başka programdan geçen şirketin açılış bakiyeleri. Bu olmadan her cari
        // sıfırdan başlıyor ve müşteriye "borcunuz yok" diyen bir ekstre çıkıyordu.
        group.MapGet("/{partyId:guid}/opening", async (
                Guid partyId, ISender sender, PartyKind kind = PartyKind.Customer) =>
                await sender.Send(new GetCurrentAccountOpeningQuery(partyId, kind)) is { } opening
                    ? Results.Ok(opening) : Results.NoContent())
            .RequireAuthorization(Permissions.LedgerViewReport)
            .Produces<CurrentAccountOpeningDto>()
            .WithSummary("Cari devri");

        group.MapPut("/{partyId:guid}/opening", async (
                Guid partyId, OpeningBody body, ISender sender) =>
                await sender.Send(new SetCurrentAccountOpeningCommand(
                    partyId, body.Kind, body.Amount, body.AsOf, body.Notes))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.LedgerCreateJournal)
            .WithSummary("Cari devrini kaydet")
            .WithDescription("Taraf başına tek kayıt; sıfır tutar devri kaldırır.");

        // Dekont: iade, ıskonto, silme gibi faturaya bağlı olmayan düzeltmeler. Yolu
        // olmadığı için operasyon bunları ya hiç işliyor ya da sahte fatura kesiyordu.
        group.MapGet("/{partyId:guid}/adjustments", async (
                Guid partyId, ISender sender, PartyKind kind = PartyKind.Customer) =>
                TypedResults.Ok(await sender.Send(new GetAdjustmentsQuery(partyId, kind))))
            .RequireAuthorization(Permissions.LedgerViewReport)
            .Produces<IReadOnlyList<AdjustmentDto>>()
            .WithSummary("Cari dekontları");

        group.MapPost("/{partyId:guid}/adjustments", async (
                Guid partyId, AdjustmentBody body, ISender sender) =>
                await sender.Send(new CreateAdjustmentCommand(
                    partyId, body.Kind, body.Amount, body.EntryDate,
                    body.Description, body.CounterAccountCode)) is { } id
                    ? Results.Ok(new { id })
                    : Results.UnprocessableEntity(new { error = "Dekont oluşturulamadı." }))
            .RequireAuthorization(Permissions.LedgerCreateJournal)
            .WithSummary("Cari dekontu oluştur")
            .WithDescription("Yevmiye de yazılır; karşı hesap zorunludur.");

        group.MapGet("/{partyId:guid}/export", async (
                Guid partyId, ISender sender, PartyKind kind = PartyKind.Customer,
                string? format = null, DateOnly? from = null, DateOnly? to = null) =>
            {
                if (!Enum.TryParse<StatementFormat>(format ?? nameof(StatementFormat.Pdf),
                        ignoreCase: true, out var parsed))
                    return Results.BadRequest(new { error = $"Bilinmeyen biçim: {format}" });

                return await sender.Send(new ExportStatementQuery(partyId, kind, parsed, from, to)) is { } file
                    ? Results.File(file.Content, file.ContentType, file.FileName)
                    : Results.NotFound();
            })
            .RequireAuthorization(Permissions.LedgerViewReport)
            .WithSummary("Ekstreyi PDF ya da Excel olarak indir");
    }

    /// <summary>Devir gövdesi; taraf kimliği yoldan geliyor.</summary>
    /// <param name="Amount">Kuruş, yerel para. Pozitif borç, negatif alacak, sıfır kaldırır.</param>
    public sealed record OpeningBody(
        PartyKind Kind, long Amount, DateOnly AsOf, string? Notes = null);

    /// <summary>Dekont gövdesi.</summary>
    /// <param name="Amount">Kuruş. Pozitif borç (taraf borçlanır), negatif alacak.</param>
    public sealed record AdjustmentBody(
        PartyKind Kind, long Amount, DateOnly EntryDate, string Description,
        string CounterAccountCode);
}
