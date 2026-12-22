using Microsoft.AspNetCore.Identity;

namespace Rota.Domain.Identities;

public class ApplicationUserToken : IdentityUserToken<Guid>
{
    public virtual ApplicationUser User { get; set; } = default!;
}
