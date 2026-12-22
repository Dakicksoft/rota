using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;

namespace Rota.Api.Endpoints;

/// <summary>
/// Yüklenen dosyayı bir kayda bağlayan uçlar.
///
/// <para><b>Neden tek dosyada, modül modül ayrı uçlar:</b> beş modülün beşi de aynı işi
/// yapıyor — yüklenmiş bir dosyanın kimliğini kaydın alanına yazmak. Tek bir "her şeye
/// bağla" ucu yazmak izin denetimini bulanıklaştırırdı: hakediş masrafına ekleme yetkisi
/// olan biri sözleşme ekini değiştirebilmemeli. Uçlar ayrı, her biri kendi modülünün
/// iznini istiyor; ortak olan yalnızca gövde biçimi.</para>
///
/// <para>Dosyanın kendisi <c>POST /int/v1/files</c> ile yükleniyor ve kiracı kapsamlı;
/// buradaki uçlar yalnızca bağlantıyı kuruyor.</para>
/// </summary>
public sealed class AttachmentEndpointRegistrar : IEndpointRegistrar
{
    public sealed record AttachBody(Guid FileId);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1").WithTags("attachments").RequireAuthorization();

        group.MapPost("/compliance/documents/{id:guid}/file", async (
                Guid id, AttachBody body, IApplicationDbContext db, CancellationToken ct) =>
                await AttachAsync(db, ct, body.FileId,
                    () => db.ComplianceDocuments.FirstOrDefaultAsync(d => d.Id == id, ct),
                    (document, fileId) => document.AttachFile(fileId)))
            .RequireAuthorization(Permissions.FleetOpsUpdateVehicle)
            .WithSummary("Belge taramasını ekle");

        group.MapPost("/contracts/{id:guid}/file", async (
                Guid id, AttachBody body, IApplicationDbContext db, CancellationToken ct) =>
                await AttachAsync(db, ct, body.FileId,
                    () => db.Contracts.FirstOrDefaultAsync(c => c.Id == id, ct),
                    (contract, fileId) => contract.AttachFile(fileId)))
            .RequireAuthorization(Permissions.FreightManageTariff)
            .WithSummary("İmzalı sözleşme nüshasını ekle");

        group.MapPost("/expenses/lines/{id:guid}/receipt", async (
                Guid id, AttachBody body, IApplicationDbContext db, CancellationToken ct) =>
                await AttachAsync(db, ct, body.FileId,
                    () => db.ExpenseClaimLines.FirstOrDefaultAsync(l => l.Id == id, ct),
                    (line, fileId) => line.AttachReceipt(fileId)))
            .RequireAuthorization(Permissions.ExpenseManageClaim)
            .WithSummary("Masraf fişini ekle");

        group.MapPost("/trip-expenses/{id:guid}/receipt", async (
                Guid id, AttachBody body, IApplicationDbContext db, CancellationToken ct) =>
                await AttachAsync(db, ct, body.FileId,
                    () => db.TripExpenses.FirstOrDefaultAsync(e => e.Id == id, ct),
                    (expense, fileId) => expense.AttachReceipt(fileId)))
            .RequireAuthorization(Permissions.ProfitManageExpense)
            .WithSummary("Sefer masrafı fişini ekle");

        group.MapPost("/shipment-exceptions/{id:guid}/evidence", async (
                Guid id, AttachBody body, IApplicationDbContext db, CancellationToken ct) =>
                await AttachAsync(db, ct, body.FileId,
                    () => db.ShipmentExceptions.FirstOrDefaultAsync(e => e.Id == id, ct),
                    (exception, fileId) => exception.AttachEvidence(fileId)))
            .RequireAuthorization(Permissions.ExceptionsReportException)
            .WithSummary("İstisna kanıtını ekle");
    }

    /// <summary>
    /// Dosyanın varlığı bağlamadan önce doğrulanır: olmayan bir kimliği alana yazmak,
    /// ekranda "ek var" gösterip indirmede 404 veren bir kayıt üretirdi. Sorgular kiracı
    /// süzgecinden geçtiği için başka şirketin dosyası zaten bulunamaz.
    /// </summary>
    private static async Task<IResult> AttachAsync<TEntity>(
        IApplicationDbContext db, CancellationToken ct, Guid fileId,
        Func<Task<TEntity?>> find, Action<TEntity, Guid> attach)
        where TEntity : class
    {
        var entity = await find();
        if (entity is null) return Results.NotFound();

        if (!await db.Files.AnyAsync(f => f.Id == fileId, ct))
            return Results.BadRequest(new { error = "Dosya bulunamadı." });

        attach(entity, fileId);
        await db.SaveChangesAsync(ct);

        return Results.NoContent();
    }
}
