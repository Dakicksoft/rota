using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Files.DownloadFile;

/// <summary>İndirilecek dosyanın akışı + sunum meta verisi.</summary>
public sealed record FileDownload(Stream Stream, string ContentType, string FileName);

/// <summary>
/// Kimlik doğrulamalı, şirket kapsamlı dosya indirme. Yoksa/silinmişse <c>null</c>.
///
/// <para><b>Tek indirme yolu budur.</b> Yüklenen dosyalar public statik yoldan
/// sunulmuyor; sürücü sağlık raporu ve psikoteknik belgesi gibi özel nitelikli KVKK
/// verileri de bu tabloda duruyor ve linke sahip olan herkesin erişebilmesi kabul
/// edilemez.</para>
/// </summary>
public sealed record DownloadFileQuery(Guid Id) : IRequest<FileDownload?>;

internal sealed class DownloadFileHandler(
    IApplicationDbContext db,
    IFileStorageRegistry storages,
    ICurrentUserAccessor currentUser,
    IDateTime dateTime)
    : IRequestHandler<DownloadFileQuery, FileDownload?>
{
    /// <summary>
    /// Erişimi denetim izine yazılan belge türleri. Her indirmeyi kaydetmek izi
    /// gürültüye boğar ve asıl aranan kayıt kaybolur; özel nitelikli veride ise
    /// "kim ne zaman indirdi" sorusunun cevabı olmak zorunda.
    /// </summary>
    private static readonly string[] SensitiveTypes =
        ["compliance-document", "health-report", "payroll", "employee", "identity", "contract"];

    public async ValueTask<FileDownload?> Handle(
        DownloadFileQuery request, CancellationToken cancellationToken)
    {
        // Global şirket süzgeci burada devrede: başka şirketin dosyası hiç bulunamaz.
        var file = await db.Files.AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == request.Id, cancellationToken);

        if (file is null) return null;

        // Aktif depodan değil, dosyanın yazıldığı depodan: arka uç değişimi
        // geçmişteki dosyaları erişilemez kılmamalı.
        var stream = await storages.For(file.Disk).OpenReadAsync(file.StorageKey, cancellationToken);
        if (stream is null) return null;

        await LogAccessAsync(file, cancellationToken);

        return new FileDownload(stream, file.ContentType, file.OriginalName);
    }

    private async Task LogAccessAsync(StoredFile file, CancellationToken cancellationToken)
    {
        if (!IsSensitive(file.Type)) return;

        db.AuditTrails.Add(new AuditTrail
        {
            CompanyId = file.CompanyId,
            UserId = currentUser.UserId,
            AuditType = AuditType.Access,
            TableName = nameof(StoredFile),
            DateTime = dateTime.Now,
            PrimaryKey = new Dictionary<string, object> { ["Id"] = file.Id },
            NewValues = new Dictionary<string, object?>
            {
                ["OriginalName"] = file.OriginalName,
                ["Type"] = file.Type,
            },
        });

        await db.SaveChangesAsync(cancellationToken);
    }

    private static bool IsSensitive(string? type) =>
        !string.IsNullOrWhiteSpace(type)
        && SensitiveTypes.Contains(type.Trim().ToLowerInvariant());
}
