using System.Linq.Expressions;
using Rota.Domain.Entities;

using Rota.Domain.Common;

namespace Rota.Application.Features.Contacts;

public sealed record ContactDto(
    Guid Id, string PublicId, string Name, string? Title, string? Email, string? Phone,
    string Type, string Status, Guid? PlaceId, string? Notes, DateTime? Created)
{
    public string TypeLabel => StatusLabels.ContactType(Type);
}

internal static class ContactProjections
{
    public static readonly Expression<Func<Contact, ContactDto>> ToDto = c => new ContactDto(
        c.Id, c.PublicId, c.Name, c.Title, c.Email, c.Phone, c.Type, c.Status, c.PlaceId, c.Notes, c.Created);
}
