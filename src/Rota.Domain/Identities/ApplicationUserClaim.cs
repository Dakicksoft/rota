using Microsoft.AspNetCore.Identity;

namespace Rota.Domain.Identities;

public class ApplicationUserClaim : IdentityUserClaim<Guid>
{
    public string? Description { get; set; }
    public virtual ApplicationUser User { get; set; } = default!;
}
