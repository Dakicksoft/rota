using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Contacts.GetContact;

public sealed record GetContactQuery(Guid Id) : IRequest<ContactDto?>;

internal sealed class GetContactHandler(IApplicationDbContext db) : IRequestHandler<GetContactQuery, ContactDto?>
{
    public async ValueTask<ContactDto?> Handle(GetContactQuery request, CancellationToken cancellationToken) =>
        await db.Contacts.AsNoTracking()
            .Where(c => c.Id == request.Id)
            .Select(ContactProjections.ToDto)
            .FirstOrDefaultAsync(cancellationToken);
}
