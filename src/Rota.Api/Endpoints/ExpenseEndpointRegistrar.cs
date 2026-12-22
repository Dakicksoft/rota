using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Ledger.Expenses;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Masraf fişi ve personel avansı uçları. Onay ayrı yetkiyle korunur: fişi girenle
/// onaylayanın aynı kişi olmaması muhasebenin temel kontrolüdür.
/// </summary>
public sealed class ExpenseEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/expenses").WithTags("expenses").RequireAuthorization();

        group.MapGet("/claims", async (
                ISender sender, ExpenseClaimStatus? status = null, Guid? driverId = null,
                int page = 1, int pageSize = 25) =>
                TypedResults.Ok(await sender.Send(new GetExpenseClaimsQuery(
                    status, driverId, page, pageSize))))
            .RequireAuthorization(Permissions.ExpenseListClaim)
            .Produces<PaginatedResult<ExpenseClaimDto>>()
            .WithSummary("Masraf fişleri");

        group.MapGet("/summary", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetExpenseSummaryQuery())))
            .RequireAuthorization(Permissions.ExpenseListClaim)
            .Produces<ExpenseSummaryDto>()
            .WithSummary("Onay kuyruğu, açık avans ve kategori dağılımı");

        group.MapPost("/claims", async (ClaimBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new CreateExpenseClaimCommand(
                    body.Title, body.ClaimDate,
                    body.Lines.Select(l => new ExpenseLineInput(
                        l.Category, l.Description, l.IncurredOn, l.NetAmount, l.VatRate,
                        l.DocumentKind, l.DocumentNo, l.SupplierName, l.SupplierTaxNumber,
                        l.VatDeductible, l.ReceiptFileId)).ToList(),
                    body.PaymentMethod, body.DriverId, body.VehicleId, body.CashAdvanceId,
                    body.Notes)) }))
            .RequireAuthorization(Permissions.ExpenseManageClaim)
            .WithSummary("Masraf fişi oluştur (taslak)");

        group.MapPost("/claims/{id:guid}/submit", async (Guid id, ISender sender) =>
                Respond(await sender.Send(new ExpenseActionCommand(id, "submit"))))
            .RequireAuthorization(Permissions.ExpenseManageClaim)
            .WithSummary("Onaya gönder");

        group.MapPost("/claims/{id:guid}/approve", async (Guid id, ISender sender) =>
                Respond(await sender.Send(new ExpenseActionCommand(id, "approve"))))
            .RequireAuthorization(Permissions.ExpenseApproveClaim)
            .WithSummary("Onayla ve giderleştir");

        group.MapPost("/claims/{id:guid}/reject", async (Guid id, ReasonBody body, ISender sender) =>
                Respond(await sender.Send(new ExpenseActionCommand(id, "reject", body.Reason))))
            .RequireAuthorization(Permissions.ExpenseApproveClaim)
            .WithSummary("Reddet");

        group.MapPost("/claims/{id:guid}/pay", async (Guid id, PayBody body, ISender sender) =>
                Respond(await sender.Send(new ExpenseActionCommand(
                    id, "pay", CashAccountCode: body.CashAccountCode))))
            .RequireAuthorization(Permissions.ExpenseApproveClaim)
            .WithSummary("Personele geri ödeme yap");

        group.MapGet("/advances", async (ISender sender, bool openOnly = false, Guid? driverId = null) =>
                TypedResults.Ok(await sender.Send(new GetCashAdvancesQuery(openOnly, driverId))))
            .RequireAuthorization(Permissions.ExpenseListClaim)
            .Produces<IReadOnlyList<CashAdvanceDto>>()
            .WithSummary("Personel ve yol avansları");

        group.MapPost("/advances", async (AdvanceBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new IssueAdvanceCommand(
                    body.HolderName, body.Amount, body.IssuedOn, body.DriverId,
                    body.ManifestId, body.SourceAccountCode, body.Notes)) }))
            .RequireAuthorization(Permissions.ExpenseManageAdvance)
            .WithSummary("Avans ver (196 borç / kasa-banka alacak)");

        group.MapPost("/advances/{id:guid}/refund", async (Guid id, RefundBody body, ISender sender) =>
                Respond(await sender.Send(new RefundAdvanceCommand(
                    id, body.Amount, body.CashAccountCode))))
            .RequireAuthorization(Permissions.ExpenseManageAdvance)
            .WithSummary("Harcanmayan avansı nakden geri al");
    }

    private static IResult Respond(ExpenseResult result) =>
        result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });

    public sealed record LineBody(
        ExpenseCategory Category, string Description, DateOnly IncurredOn, long NetAmount,
        decimal VatRate = 0.20m, ExpenseDocumentKind DocumentKind = ExpenseDocumentKind.Invoice,
        string? DocumentNo = null, string? SupplierName = null, string? SupplierTaxNumber = null,
        bool? VatDeductible = null, Guid? ReceiptFileId = null);

    public sealed record ClaimBody(
        string Title, DateOnly ClaimDate, List<LineBody> Lines,
        ExpensePaymentMethod PaymentMethod = ExpensePaymentMethod.Reimbursable,
        Guid? DriverId = null, Guid? VehicleId = null, Guid? CashAdvanceId = null,
        string? Notes = null);

    public sealed record ReasonBody(string Reason);
    public sealed record PayBody(string? CashAccountCode = null);
    public sealed record AdvanceBody(
        string HolderName, long Amount, DateOnly IssuedOn, Guid? DriverId = null,
        Guid? ManifestId = null, string? SourceAccountCode = null, string? Notes = null);
    public sealed record RefundBody(long Amount, string? CashAccountCode = null);
}
