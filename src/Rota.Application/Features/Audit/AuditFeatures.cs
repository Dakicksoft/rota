using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Audit;

public sealed record AuditFieldChangeDto(string Field, string? OldValue, string? NewValue);

public sealed record AuditTrailDto(
    Guid Id, AuditType AuditType, string AuditTypeLabel, string? TableName,
    Guid? UserId, string? UserName, DateTime DateTime,
    string? RecordId, int ChangedFieldCount, IReadOnlyList<string> AffectedColumns);

public sealed record AuditTrailDetailDto(
    AuditTrailDto Summary, IReadOnlyList<AuditFieldChangeDto> Changes, string? ErrorMessage);

// ── Liste ────────────────────────────────────────────────────────────────────
public sealed record GetAuditTrailsQuery(
    string? TableName = null, AuditType? AuditType = null, Guid? UserId = null,
    DateTime? From = null, DateTime? To = null, int Page = 1, int PageSize = 25)
    : IRequest<PaginatedResult<AuditTrailDto>>;

internal sealed class GetAuditTrailsHandler(IApplicationDbContext db)
    : IRequestHandler<GetAuditTrailsQuery, PaginatedResult<AuditTrailDto>>
{
    public async ValueTask<PaginatedResult<AuditTrailDto>> Handle(
        GetAuditTrailsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.AuditTrails.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.TableName))
            query = query.Where(a => a.TableName == request.TableName);

        if (request.AuditType is { } type) query = query.Where(a => a.AuditType == type);
        if (request.UserId is { } userId) query = query.Where(a => a.UserId == userId);
        if (request.From is { } from) query = query.Where(a => a.DateTime >= from);
        if (request.To is { } to) query = query.Where(a => a.DateTime <= to);

        var ordered = query.OrderByDescending(a => a.DateTime);
        var total = await ordered.CountAsync(cancellationToken);

        var items = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);

        return new PaginatedResult<AuditTrailDto>(
            items.Select(Map).ToList(), total, page, size);
    }

    internal static AuditTrailDto Map(AuditTrail a) => new(
        a.Id, a.AuditType, Label(a.AuditType), a.TableName, a.UserId,
        a.Owner?.UserName ?? a.Owner?.Email,
        a.DateTime, FormatKey(a.PrimaryKey),
        a.AffectedColumns?.Count ?? (a.NewValues?.Count ?? a.OldValues?.Count ?? 0),
        a.AffectedColumns ?? []);

    internal static string Label(AuditType type) => type switch
    {
        AuditType.Create => "Oluşturma",
        AuditType.Update => "Güncelleme",
        AuditType.Delete => "Silme",
        _ => "—",
    };

    /// <summary>Birleşik anahtarlar da olabildiği için sözlük tek metne indirgenir.</summary>
    internal static string? FormatKey(Dictionary<string, object>? primaryKey) =>
        primaryKey is null || primaryKey.Count == 0
            ? null
            : string.Join(", ", primaryKey.Select(kv => kv.Value?.ToString()));
}

// ── Detay ────────────────────────────────────────────────────────────────────
public sealed record GetAuditTrailQuery(Guid Id) : IRequest<AuditTrailDetailDto?>;

internal sealed class GetAuditTrailHandler(IApplicationDbContext db)
    : IRequestHandler<GetAuditTrailQuery, AuditTrailDetailDto?>
{
    public async ValueTask<AuditTrailDetailDto?> Handle(
        GetAuditTrailQuery request, CancellationToken cancellationToken)
    {
        var trail = await db.AuditTrails.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == request.Id, cancellationToken);

        if (trail is null) return null;

        // Değişen alanlar: güncellemede AffectedColumns, oluşturma/silmede yazılan
        // ya da silinen değerlerin tamamı.
        var fields = trail.AffectedColumns is { Count: > 0 }
            ? trail.AffectedColumns
            : (trail.NewValues?.Keys ?? trail.OldValues?.Keys ?? Enumerable.Empty<string>()).ToList();

        var changes = fields
            .Select(field => new AuditFieldChangeDto(
                field,
                Stringify(trail.OldValues?.GetValueOrDefault(field)),
                Stringify(trail.NewValues?.GetValueOrDefault(field))))
            .OrderBy(c => c.Field)
            .ToList();

        return new AuditTrailDetailDto(
            GetAuditTrailsHandler.Map(trail), changes, trail.ErrorMessage);
    }

    /// <summary>
    /// Değerler jsonb'den <c>JsonElement</c> olarak geldiği için doğrudan ToString()
    /// tip adı basar; metne çevirme burada yapılır.
    /// </summary>
    private static string? Stringify(object? value) => value switch
    {
        null => null,
        System.Text.Json.JsonElement element =>
            element.ValueKind == System.Text.Json.JsonValueKind.String
                ? element.GetString()
                : element.ToString(),
        _ => value.ToString(),
    };
}

/// <summary>Filtre kutularını doldurmak için: hangi kayıt tiplerinde iz var.</summary>
public sealed record GetAuditTablesQuery : IRequest<IReadOnlyList<string>>;

internal sealed class GetAuditTablesHandler(IApplicationDbContext db)
    : IRequestHandler<GetAuditTablesQuery, IReadOnlyList<string>>
{
    public async ValueTask<IReadOnlyList<string>> Handle(
        GetAuditTablesQuery request, CancellationToken cancellationToken) =>
        await db.AuditTrails.AsNoTracking()
            .Where(a => a.TableName != null)
            .Select(a => a.TableName!)
            .Distinct()
            .OrderBy(t => t)
            .ToListAsync(cancellationToken);
}
