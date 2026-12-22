using Microsoft.AspNetCore.Identity;

namespace Rota.Domain.Identities;

public class ApplicationUserLogin : IdentityUserLogin<Guid>
{
    public virtual ApplicationUser User { get; set; } = default!;
}
