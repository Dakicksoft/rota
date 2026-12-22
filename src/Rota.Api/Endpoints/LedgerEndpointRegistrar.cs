using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Ledger;
using Rota.Application.Features.Ledger.Reports;
using Rota.Domain.Enums;

namespace Rota.Api.Endpoints;

/// <summary>
/// Muhasebe konsol uçları: hesap planı, yevmiye, fatura, cüzdan ve mali raporlar
/// (çerez oturumu + <c>ledger:*</c> izinleri).
/// </summary>
public sealed class LedgerEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        RegisterAccounts(routes);
        RegisterJournals(routes);
        RegisterInvoices(routes);
        RegisterWallets(routes);
        RegisterReports(routes);
    }

    private static void RegisterAccounts(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/accounts").WithTags("ledger-accounts").RequireAuthorization();

        group.MapGet("/", async (ISender sender, AccountType? type = null, bool activeOnly = false) =>
                TypedResults.Ok(await sender.Send(new GetLedgerAccountsQuery(type, activeOnly))))
            .RequireAuthorization(Permissions.LedgerListAccount)
            .Produces<IReadOnlyList<LedgerAccountDto>>()
            .WithSummary("Hesap planını listele");

        group.MapPost("/provision", async (ISender sender) =>
                TypedResults.Ok(new { created = await sender.Send(new ProvisionAccountsCommand()) }))
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .WithSummary("Tekdüzen hesap planını kur (idempotent)");

        group.MapPost("/{id:guid}/recalculate", async (Guid id, ISender sender) =>
                TypedResults.Ok(new { balance = await sender.Send(new RecalculateAccountBalanceCommand(id)) }))
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .WithSummary("Hesap bakiyesini yevmiyeden yeniden hesapla");
    }

    private static void RegisterJournals(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/journals").WithTags("ledger-journals").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 50,
                DateOnly? from = null, DateOnly? to = null, JournalEntryType? type = null) =>
                TypedResults.Ok(await sender.Send(new GetJournalsQuery(page, pageSize, from, to, type))))
            .RequireAuthorization(Permissions.LedgerListJournal)
            .Produces<PaginatedResult<LedgerJournalDto>>()
            .WithSummary("Yevmiye kayıtlarını listele");

        group.MapPost("/", async (CreateManualJournalCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.LedgerCreateJournal)
            .WithSummary("Elle çift taraflı kayıt gir");
    }

    private static void RegisterInvoices(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/invoices").WithTags("ledger-invoices").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 50,
                InvoiceStatus? status = null, Guid? customerId = null, string? search = null) =>
                TypedResults.Ok(await sender.Send(new GetInvoicesQuery(page, pageSize, status, customerId, search))))
            .RequireAuthorization(Permissions.LedgerListInvoice)
            .Produces<PaginatedResult<LedgerInvoiceDto>>()
            .WithSummary("Faturaları listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetInvoiceQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.LedgerViewInvoice)
            .Produces<LedgerInvoiceDetailDto>()
            .WithSummary("Fatura detayı (kalemlerle)");

        group.MapPost("/", async (CreateInvoiceCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.LedgerCreateInvoice)
            .WithSummary("Fatura kes");

        group.MapPost("/from-order/{orderId:guid}", async (Guid orderId, ISender sender) =>
                await sender.Send(new CreateInvoiceFromOrderCommand(orderId)) is { } id
                    ? Results.Ok(new { id })
                    : Results.UnprocessableEntity(new { error = "Siparişten faturalanacak kalem bulunamadı." }))
            .RequireAuthorization(Permissions.LedgerCreateInvoice)
            .WithSummary("Siparişten taslak fatura üret");

        group.MapGet("/withholding-presets", (ISender sender) =>
                sender.Send(new GetWithholdingPresetsQuery()).AsTask().ContinueWith(t => Results.Ok(t.Result)))
            .RequireAuthorization(Permissions.LedgerListInvoice)
            .WithSummary("Tevkifat ön tanımları (hızlı seçim listesi)");

        group.MapPut("/{id:guid}/withholding", async (Guid id, WithholdingBody body, ISender sender) =>
                await sender.Send(new SetInvoiceWithholdingCommand(
                    id, body.Code, body.Numerator, body.Denominator))
                    ? Results.NoContent()
                    : Results.UnprocessableEntity(new
                    {
                        error = "Tevkifat uygulanamadı; fatura deftere işlenmiş ya da oran geçersiz olabilir.",
                    }))
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Taslak faturanın KDV tevkifatını belirle");

        group.MapPost("/{id:guid}/recognise-revenue", async (Guid id, ISender sender) =>
                await sender.Send(new RecogniseInvoiceRevenueCommand(id))
                    ? Results.NoContent()
                    : Results.UnprocessableEntity(new { error = "Gelir tahakkuku uygulanamadı." }))
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Gelir tahakkuku (120 / 600 + 391)");

        group.MapPost("/{id:guid}/payments", async (Guid id, RecordInvoicePaymentCommand command, ISender sender) =>
                await sender.Send(command with { InvoiceId = id })
                    ? Results.NoContent()
                    : Results.UnprocessableEntity(new { error = "Tahsilat işlenemedi (tutar bakiyeyi aşıyor olabilir)." }))
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Tahsilat işle (100 / 120)");

        // ── e-Fatura / e-Arşiv ──────────────────────────────────────────────────
        group.MapGet("/{id:guid}/e-invoice/xml", async (Guid id, IEInvoiceService eInvoice, CancellationToken ct) =>
                await eInvoice.BuildXmlAsync(id, ct) is { } xml
                    ? Results.Text(xml, "application/xml")
                    : Results.NotFound())
            .RequireAuthorization(Permissions.LedgerViewInvoice)
            .WithSummary("Faturanın UBL-TR 1.2 XML'ini üret (önizleme)");

        group.MapPost("/{id:guid}/e-invoice/send", async (Guid id, IEInvoiceService eInvoice, CancellationToken ct) =>
            {
                var result = await eInvoice.SendAsync(id, ct);
                return result.Success
                    ? Results.Ok(new { result.Ettn, result.Status })
                    : Results.UnprocessableEntity(new { error = result.ErrorMessage });
            })
            .RequireAuthorization(Permissions.LedgerSendEInvoice)
            .WithSummary("e-Fatura / e-Arşiv gönder (GİB)");
    }

    private static void RegisterWallets(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/wallets").WithTags("ledger-wallets").RequireAuthorization();

        group.MapGet("/", async (ISender sender, string? subjectType = null, Guid? subjectId = null) =>
                TypedResults.Ok(await sender.Send(new GetWalletsQuery(subjectType, subjectId))))
            .RequireAuthorization(Permissions.LedgerListWallet)
            .Produces<IReadOnlyList<LedgerWalletDto>>()
            .WithSummary("Cüzdanları listele");

        group.MapGet("/{id:guid}/transactions", async (Guid id, ISender sender, int page = 1, int pageSize = 50) =>
                TypedResults.Ok(await sender.Send(new GetWalletTransactionsQuery(id, page, pageSize))))
            .RequireAuthorization(Permissions.LedgerListWallet)
            .Produces<PaginatedResult<TransactionDto>>()
            .WithSummary("Cüzdan hareketleri");

        group.MapPost("/", async (CreateWalletCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.LedgerManageWallet)
            .WithSummary("Cüzdan oluştur");

        group.MapPost("/{id:guid}/deposit", async (Guid id, WalletDepositCommand command, ISender sender) =>
            {
                var result = await sender.Send(command with { WalletId = id });
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .RequireAuthorization(Permissions.LedgerManageWallet)
            .Produces<WalletOperationResult>()
            .WithSummary("Cüzdana para yatır");

        group.MapPost("/{id:guid}/withdraw", async (Guid id, WalletWithdrawCommand command, ISender sender) =>
            {
                var result = await sender.Send(command with { WalletId = id });
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .RequireAuthorization(Permissions.LedgerManageWallet)
            .Produces<WalletOperationResult>()
            .WithSummary("Cüzdandan para çek");

        group.MapPost("/{id:guid}/transfer", async (Guid id, WalletTransferCommand command, ISender sender) =>
            {
                var result = await sender.Send(command with { FromWalletId = id });
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .RequireAuthorization(Permissions.LedgerManageWallet)
            .Produces<WalletOperationResult>()
            .WithSummary("Cüzdanlar arası transfer");

        group.MapPost("/{id:guid}/freeze", async (Guid id, ISender sender, bool freeze = true) =>
                await sender.Send(new FreezeWalletCommand(id, freeze)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.LedgerManageWallet)
            .WithSummary("Cüzdanı dondur / çöz");
    }

    private static void RegisterReports(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/reports").WithTags("ledger-reports")
            .RequireAuthorization()
            .RequireAuthorization(Permissions.LedgerViewReport);

        group.MapGet("/trial-balance", async (ISender sender, DateOnly? from = null, DateOnly? to = null) =>
                TypedResults.Ok(await sender.Send(new GetTrialBalanceQuery(from, to))))
            .Produces<TrialBalanceResult>()
            .WithSummary("Mizan");

        group.MapGet("/balance-sheet", async (ISender sender, DateOnly? asOf = null) =>
                TypedResults.Ok(await sender.Send(new GetBalanceSheetQuery(asOf))))
            .Produces<BalanceSheetResult>()
            .WithSummary("Bilanço");

        group.MapGet("/income-statement", async (ISender sender, DateOnly? from = null, DateOnly? to = null) =>
                TypedResults.Ok(await sender.Send(new GetIncomeStatementQuery(from, to))))
            .Produces<IncomeStatementResult>()
            .WithSummary("Gelir tablosu");

        group.MapGet("/general-ledger", async (string accountCode, ISender sender,
                DateOnly? from = null, DateOnly? to = null) =>
                await sender.Send(new GetGeneralLedgerQuery(accountCode, from, to)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .Produces<GeneralLedgerResult>()
            .WithSummary("Defter-i kebir (hesap hareket dökümü)");

        group.MapGet("/ar-aging", async (ISender sender, DateOnly? asOf = null) =>
                TypedResults.Ok(await sender.Send(new GetArAgingQuery(asOf))))
            .Produces<ArAgingResult>()
            .WithSummary("Alacak yaşlandırma");
    }

    /// <summary>Tevkifat oranı kesir olarak gelir (2/10); 0/0 tevkifatsız demektir.</summary>
    public sealed record WithholdingBody(string? Code, int Numerator, int Denominator);
}

