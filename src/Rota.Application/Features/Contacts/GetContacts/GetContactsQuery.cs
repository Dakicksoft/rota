using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;

namespace Rota.Application.Features.Contacts.GetContacts;

/// <summary>Aktif şirketin kişileri (opsiyonel tür + ad/e-posta araması), sayfalı.</summary>
public sealed record GetContactsQuery(int Page = 1, int PageSize = 20, string? Type = null, string? Search = null)
    : IRequest<PaginatedResult<ContactDto>>;

internal sealed class GetContactsHandler(IApplicationDbContext db)
    : IRequestHandler<GetContactsQuery, PaginatedResult<ContactDto>>
{
    public async ValueTask<PaginatedResult<ContactDto>> Handle(GetContactsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Contacts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.Type))
        {
            var type = request.Type.Trim().ToLower();
            query = query.Where(c => c.Type == type);
        }
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim().ToLower();
            query = query.Where(c => c.Name.ToLower().Contains(s) || (c.Email != null && c.Email.ToLower().Contains(s)));
        }

        var ordered = query.OrderByDescending(c => c.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered
            .Skip((page - 1) * size).Take(size)
            .Select(ContactProjections.ToDto)
            .ToListAsync(cancellationToken);

        return new PaginatedResult<ContactDto>(items, total, page, size);
    }
}
