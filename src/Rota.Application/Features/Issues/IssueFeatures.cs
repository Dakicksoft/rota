using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

using Rota.Domain.Common;

namespace Rota.Application.Features.Issues;

public sealed record IssueDto(
    Guid Id, string PublicId, string Title, string? Category, string? Type, string Priority, string Status,
    Guid? VehicleId, Guid? DriverId, Guid? OrderId, DateTime? ResolvedAt, DateTime? Created,
    string? Report = null)
{
    public string StatusLabel => StatusLabels.Issue(Status);
}

// ── Bildir ───────────────────────────────────────────────────────────────────
public sealed record CreateIssueCommand(
    string Title, string? Category, string? Type, string? Priority, string? Report,
    Guid? VehicleId, Guid? DriverId, Guid? OrderId, double? Longitude, double? Latitude) : IRequest<Guid>;

internal sealed class CreateIssueHandler(IApplicationDbContext db) : IRequestHandler<CreateIssueCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateIssueCommand request, CancellationToken cancellationToken)
    {
        var issue = Issue.Create(
            request.Title, request.Category, request.Type, request.Priority ?? "medium", request.Report,
            request.VehicleId, request.DriverId, request.OrderId, request.Longitude, request.Latitude);
        db.Issues.Add(issue);
        await db.SaveChangesAsync(cancellationToken);
        return issue.Id;
    }
}

// ── Listele ──────────────────────────────────────────────────────────────────
public sealed record GetIssuesQuery(int Page = 1, int PageSize = 20, string? Status = null, Guid? VehicleId = null)
    : IRequest<PaginatedResult<IssueDto>>;

internal sealed class GetIssuesHandler(IApplicationDbContext db) : IRequestHandler<GetIssuesQuery, PaginatedResult<IssueDto>>
{
    public async ValueTask<PaginatedResult<IssueDto>> Handle(GetIssuesQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Issues.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var status = request.Status.Trim().ToLower();
            query = query.Where(i => i.Status == status);
        }
        if (request.VehicleId is { } vehicleId)
            query = query.Where(i => i.VehicleId == vehicleId);

        var ordered = query.OrderByDescending(i => i.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(i => new IssueDto(
                i.Id, i.PublicId, i.Title, i.Category, i.Type, i.Priority, i.Status,
                i.VehicleId, i.DriverId, i.OrderId, i.ResolvedAt, i.Created, i.Report))
            .ToListAsync(cancellationToken);

        return new PaginatedResult<IssueDto>(items, total, page, size);
    }
}

// ── Durum güncelle / çöz ─────────────────────────────────────────────────────
public sealed record UpdateIssueStatusCommand(Guid Id, string Status) : IRequest<bool>;

internal sealed class UpdateIssueStatusHandler(IApplicationDbContext db, IDateTime dateTime) : IRequestHandler<UpdateIssueStatusCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateIssueStatusCommand request, CancellationToken cancellationToken)
    {
        var issue = await db.Issues.FirstOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (issue is null) return false;

        if (string.Equals(request.Status, "resolved", StringComparison.OrdinalIgnoreCase))
            issue.Resolve(dateTime.Now);
        else
            issue.SetStatus(request.Status);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Düzenle ──────────────────────────────────────────────────────────────────

/// <summary>
/// Bildirim içeriğini düzeltir.
///
/// <para>Durum ve çözüm zamanı burada yok: ikisini de <c>UpdateIssueStatusCommand</c>
/// yürütüyor. Aynı uca konsaydı başlığı düzelten kullanıcı kapanmış bir arızayı yeniden
/// açabilirdi.</para>
/// </summary>
public sealed record UpdateIssueCommand(
    Guid Id, string Title, string? Category, string? Type, string? Priority, string? Report,
    Guid? VehicleId, Guid? DriverId) : IRequest<bool>;

internal sealed class UpdateIssueHandler(IApplicationDbContext db) : IRequestHandler<UpdateIssueCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateIssueCommand request, CancellationToken cancellationToken)
    {
        var issue = await db.Issues.FirstOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (issue is null) return false;

        issue.Update(
            request.Title, request.Category, request.Type, request.Priority ?? issue.Priority,
            request.Report, request.VehicleId, request.DriverId);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Sil ──────────────────────────────────────────────────────────────────────

/// <summary>
/// Arıza kaydını siler (soft-delete).
///
/// <para>Diğer varlıkların aksine burada geçmiş koruması yok: arızaya hiçbir kayıt
/// referans vermiyor, dolayısıyla silmek başka bir şeyi sahipsiz bırakmıyor. Yanlış
/// bildirilen arızayı temizlemek sık bir ihtiyaç.</para>
/// </summary>
public sealed record DeleteIssueCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteIssueHandler(IApplicationDbContext db) : IRequestHandler<DeleteIssueCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteIssueCommand request, CancellationToken cancellationToken)
    {
        var issue = await db.Issues.FirstOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (issue is null) return false;

        db.Issues.Remove(issue);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
