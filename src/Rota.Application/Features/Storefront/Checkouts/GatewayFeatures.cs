using System.Linq.Expressions;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.Storefront.Checkouts;

/// <summary>Geçit özeti — <c>Config</c> (sağlayıcı sırları) bilinçli olarak dışarı verilmez.</summary>
public sealed record GatewayDto(
    Guid Id, string PublicId, Guid StoreId, string Name, string? Description, string Code,
    GatewayType Type, bool Sandbox, bool IsActive, bool HasConfig);

internal static class GatewayProjections
{
    // HasConfig yalnızca null'a bakıyor. Sütun jsonb ve boş dizeyle karşılaştırma,
    // PostgreSQL'e jsonb parametresi olarak '' gönderiyordu — '' geçerli JSON olmadığı
    // için sorgu 22P02 ile patlıyor ve ödeme yöntemleri listesi hem vitrinde hem
    // konsolda 500 dönüyordu. Boş dize zaten sütuna hiç yazılamıyor, yani o karşılaştırma
    // baştan ölü bir daldı.
    public static readonly Expression<Func<Gateway, GatewayDto>> ToDto = g => new GatewayDto(
        g.Id, g.PublicId, g.StoreId, g.Name, g.Description, g.Code, g.Type, g.Sandbox, g.IsActive,
        g.Config != null);
}

public sealed record CreateGatewayCommand(
    Guid StoreId, string Name, string Code, GatewayType Type, bool Sandbox = true,
    string? Description = null, string? ConfigJson = null, string? ReturnUrl = null, string? CallbackUrl = null)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateGatewayValidator : AbstractValidator<CreateGatewayCommand>
{
    public CreateGatewayValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty().WithMessage("Mağaza zorunludur.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Geçit adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Code).NotEmpty().WithMessage("Geçit kodu zorunludur.").MaximumLength(64);
    }
}

internal sealed class CreateGatewayHandler(IApplicationDbContext db) : IRequestHandler<CreateGatewayCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateGatewayCommand request, CancellationToken cancellationToken)
    {
        var gateway = Gateway.Create(
            request.StoreId, request.Name, request.Code, request.Type, request.Sandbox,
            request.Description, request.ConfigJson, request.ReturnUrl, request.CallbackUrl);

        db.Gateways.Add(gateway);
        await db.SaveChangesAsync(cancellationToken);
        return gateway.Id;
    }
}

public sealed record UpdateGatewayCommand(
    Guid Id, string Name, string? Description, bool Sandbox, bool IsActive,
    string? ConfigJson = null, string? ReturnUrl = null, string? CallbackUrl = null)
    : IRequest<bool>;

internal sealed class UpdateGatewayHandler(IApplicationDbContext db) : IRequestHandler<UpdateGatewayCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateGatewayCommand request, CancellationToken cancellationToken)
    {
        var gateway = await db.Gateways.FirstOrDefaultAsync(g => g.Id == request.Id, cancellationToken);
        if (gateway is null) return false;

        gateway.Update(request.Name, request.Description, request.Sandbox, request.IsActive);

        // Boş gönderim mevcut sırları silmesin — yalnızca dolu bir değer yapılandırmayı değiştirir.
        if (!string.IsNullOrWhiteSpace(request.ConfigJson)) gateway.SetConfig(request.ConfigJson);
        gateway.SetUrls(request.ReturnUrl, request.CallbackUrl);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteGatewayCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteGatewayHandler(IApplicationDbContext db) : IRequestHandler<DeleteGatewayCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteGatewayCommand request, CancellationToken cancellationToken)
    {
        var gateway = await db.Gateways.FirstOrDefaultAsync(g => g.Id == request.Id, cancellationToken);
        if (gateway is null) return false;

        db.Gateways.Remove(gateway);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record GetGatewaysQuery(Guid? StoreId = null, bool ActiveOnly = false) : IRequest<IReadOnlyList<GatewayDto>>;

internal sealed class GetGatewaysHandler(IApplicationDbContext db)
    : IRequestHandler<GetGatewaysQuery, IReadOnlyList<GatewayDto>>
{
    public async ValueTask<IReadOnlyList<GatewayDto>> Handle(GetGatewaysQuery request, CancellationToken cancellationToken)
    {
        var query = db.Gateways.AsNoTracking();
        if (request.StoreId is { } storeId) query = query.Where(g => g.StoreId == storeId);
        if (request.ActiveOnly) query = query.Where(g => g.IsActive);

        return await query.OrderBy(g => g.Name).Select(GatewayProjections.ToDto).ToListAsync(cancellationToken);
    }
}
