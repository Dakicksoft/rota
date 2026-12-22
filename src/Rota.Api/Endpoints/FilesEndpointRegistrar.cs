using Mediator;
using Microsoft.Extensions.Options;
using Rota.Domain.Common;
using Rota.Infrastructure.Configurations;
using Rota.Application.Common.Security;
using Rota.Application.Features.Files;
using Rota.Application.Features.Files.DeleteFile;
using Rota.Application.Features.Files.DownloadFile;
using Rota.Application.Features.Files.GetFiles;
using Rota.Application.Features.Files.UploadFile;

namespace Rota.Api.Endpoints;

/// <summary>
/// Dosya uçları (konsol, cookie kimliği + IAM izni). İçerik <see cref="Rota.Application.Common.Interfaces.IFileStorage"/>
/// arka ucunda (varsayılan: veritabanı); bu uçlar meta veri + yükleme/indirme/silme sağlar.
/// </summary>
public sealed class FilesEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/files").WithTags("files").RequireAuthorization();

        group.MapGet("/", async (ISender sender, string? type) =>
                TypedResults.Ok(await sender.Send(new GetFilesQuery(type))))
            .RequireAuthorization(Permissions.FilesListFile)
            .Produces<IReadOnlyList<FileDto>>()
            .WithSummary("Dosyaları listele")
            .WithDescription("Aktif şirketin dosyalarını (opsiyonel ?type= ile filtreli) döner.");

        group.MapPost("/", async (
                IFormFile? file, string? type, ISender sender,
                IOptions<FileStorageSettings> storage, CancellationToken ct) =>
            {
                if (file is null || file.Length == 0)
                    return Results.BadRequest(new { error = "Dosya gerekli ('file' alanı)." });

                var limit = storage.Value.MaxUploadBytes;

                // Bildirilen boyut zaten aşıyorsa baytları hiç okumaya gerek yok. Depo
                // katmanı ayrıca okurken de sayar — istemcinin bildirdiği uzunluk bir
                // iddiadır, sınırın kendisi orada uygulanır.
                if (file.Length > limit)
                    return Results.BadRequest(new
                    {
                        error = $"Dosya boyutu sınırı {limit / (1024 * 1024)} MB.",
                    });

                // Tür uzantıdan belirlenir; istemcinin bildirdiği Content-Type'a güvenmek,
                // yüklenen bir dosyanın uygulamanın alan adı üzerinden script olarak
                // sunulmasına kapı açardı.
                var contentType = UploadContentTypes.Resolve(file.FileName);

                if (contentType is null)
                    return Results.BadRequest(new
                    {
                        error = "Bu dosya türü kabul edilmiyor. "
                                + $"İzin verilenler: {string.Join(", ", UploadContentTypes.AllowedExtensions)}",
                    });

                await using var stream = file.OpenReadStream();
                var dto = await sender.Send(
                    new UploadFileCommand(stream, file.FileName, contentType, file.Length, type), ct);
                return Results.Ok(dto);
            })
            .RequireAuthorization(Permissions.FilesUploadFile)
            .DisableAntiforgery()
            .Produces<FileDto>()
            .WithSummary("Dosya yükle")
            .WithDescription("multipart/form-data; alan adı 'file', opsiyonel 'type' query parametresi.");

        group.MapGet("/{id:guid}/download", async (Guid id, ISender sender, CancellationToken ct) =>
            {
                var download = await sender.Send(new DownloadFileQuery(id), ct);
                return download is null
                    ? Results.NotFound()
                    : Results.File(download.Stream, download.ContentType, download.FileName);
            })
            .RequireAuthorization(Permissions.FilesListFile)
            .WithSummary("Dosya indir")
            .WithDescription("Kimlik-doğrulamalı, şirket-kapsamlı akış indirme.");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteFileCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FilesDeleteFile)
            .WithSummary("Dosya sil")
            .WithDescription("Entity soft-delete + fiziksel içerik depodan kaldırılır.");
    }
}
