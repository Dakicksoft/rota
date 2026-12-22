using FluentValidation;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;

namespace Rota.Application.Features.OrderConfigs.CreateOrderConfig;

/// <summary>Sipariş yapılandırması (tip + durum akışı) oluşturur. CompanyId otomatik atanır.</summary>
public sealed record CreateOrderConfigCommand(
    string Name, string Key, string? Namespace, string? Flow, string? Entities, string? Tags)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateOrderConfigValidator : AbstractValidator<CreateOrderConfigCommand>
{
    public CreateOrderConfigValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Ad zorunludur.").MaximumLength(256);
        RuleFor(x => x.Key).NotEmpty().WithMessage("Anahtar zorunludur.").MaximumLength(128);
    }
}

internal sealed class CreateOrderConfigHandler(IApplicationDbContext db) : IRequestHandler<CreateOrderConfigCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateOrderConfigCommand request, CancellationToken cancellationToken)
    {
        var config = OrderConfig.Create(request.Name, request.Key, request.Namespace, request.Flow, request.Entities, request.Tags);
        db.OrderConfigs.Add(config);
        await db.SaveChangesAsync(cancellationToken);
        return config.Id;
    }
}
