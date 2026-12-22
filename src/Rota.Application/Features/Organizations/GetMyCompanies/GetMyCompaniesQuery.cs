using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;

namespace Rota.Application.Features.Organizations.GetMyCompanies;

public sealed record CompanySummaryDto(Guid Id, string Name, string PublicId, string Role, bool IsDefault);

/// <summary>Giriş yapan kullanıcının üye olduğu şirketler (org switcher'ın veri kaynağı).</summary>
public sealed record GetMyCompaniesQuery : IRequest<IReadOnlyList<CompanySummaryDto>>;

internal sealed class GetMyCompaniesHandler(IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<GetMyCompaniesQuery, IReadOnlyList<CompanySummaryDto>>
{
    public async ValueTask<IReadOnlyList<CompanySummaryDto>> Handle(GetMyCompaniesQuery request, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId is null) return [];

        return await db.CompanyUsers
            .Where(cu => cu.UserId == userId)
            .Join(db.Companies,
                cu => cu.CompanyId,
                c => c.Id,
                (cu, c) => new CompanySummaryDto(c.Id, c.Name, c.PublicId, cu.Role, cu.IsDefault))
            .OrderByDescending(x => x.IsDefault)
            .ToListAsync(cancellationToken);
    }
}
