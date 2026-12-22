using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;

namespace Rota.Application.Features.Manifests.GetManifests;

public sealed record GetManifestsQuery(int Page = 1, int PageSize = 20, string? Status = null) : IRequest<PaginatedResult<ManifestDto>>;

internal sealed class GetManifestsHandler(IApplicationDbContext db) : IRequestHandler<GetManifestsQuery, PaginatedResult<ManifestDto>>
{
    public async ValueTask<PaginatedResult<ManifestDto>> Handle(GetManifestsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Manifests.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var status = request.Status.Trim().ToLower();
            query = query.Where(m => m.Status == status);
        }

        var ordered = query.OrderByDescending(m => m.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(ManifestProjections.ToDto).ToListAsync(cancellationToken);

        var loading = await LoadPlans.ManifestLoading.ReadAsync(
            db, items.Select(m => m.Id).ToList(), cancellationToken);
        items = items.Select(m => m with { Loading = loading.GetValueOrDefault(m.Id) }).ToList();

        return new PaginatedResult<ManifestDto>(items, total, page, size);
    }
}
