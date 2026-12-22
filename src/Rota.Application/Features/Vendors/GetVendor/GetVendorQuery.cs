using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Vendors.GetVendor;

public sealed record GetVendorQuery(Guid Id) : IRequest<VendorDto?>;

internal sealed class GetVendorHandler(IApplicationDbContext db) : IRequestHandler<GetVendorQuery, VendorDto?>
{
    public async ValueTask<VendorDto?> Handle(GetVendorQuery request, CancellationToken cancellationToken) =>
        await db.Vendors.AsNoTracking()
            .Where(v => v.Id == request.Id)
            .Select(VendorProjections.ToDto)
            .FirstOrDefaultAsync(cancellationToken);
}
