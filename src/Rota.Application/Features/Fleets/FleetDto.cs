using System.Linq.Expressions;
using Rota.Domain.Entities;

using Rota.Domain.Common;

namespace Rota.Application.Features.Fleets;

public sealed record FleetDto(
    Guid Id, string PublicId, string Name, string? Task, string Status, string? Color,
    Guid? ServiceAreaId, Guid? ZoneId, Guid? VendorId, Guid? ParentFleetId, DateTime? Created)
{
    public string StatusLabel => StatusLabels.Fleet(Status);
}

internal static class FleetProjections
{
    public static readonly Expression<Func<Fleet, FleetDto>> ToDto = f => new FleetDto(
        f.Id, f.PublicId, f.Name, f.Task, f.Status, f.Color,
        f.ServiceAreaId, f.ZoneId, f.VendorId, f.ParentFleetId, f.Created);
}
