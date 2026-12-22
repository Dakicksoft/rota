using System.Linq.Expressions;
using Rota.Domain.Entities;

namespace Rota.Application.Features.OrderConfigs;

public sealed record OrderConfigDto(
    Guid Id, string PublicId, string Name, string Key, string? Namespace, string Status, int Version,
    bool CoreService, string? Flow, string? Entities, string? Tags, DateTime? Created);

internal static class OrderConfigProjections
{
    public static readonly Expression<Func<OrderConfig, OrderConfigDto>> ToDto = c => new OrderConfigDto(
        c.Id, c.PublicId, c.Name, c.Key, c.Namespace, c.Status, c.Version, c.CoreService,
        c.Flow, c.Entities, c.Tags, c.Created);
}
