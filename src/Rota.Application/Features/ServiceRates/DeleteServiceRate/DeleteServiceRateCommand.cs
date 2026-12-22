using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.ServiceRates.DeleteServiceRate;

public sealed record DeleteServiceRateCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteServiceRateHandler(IApplicationDbContext db) : IRequestHandler<DeleteServiceRateCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteServiceRateCommand request, CancellationToken cancellationToken)
    {
        var rate = await db.ServiceRates.FirstOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (rate is null)
            return false;

        db.ServiceRates.Remove(rate);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
