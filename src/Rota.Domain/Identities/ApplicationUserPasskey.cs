// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

using Microsoft.AspNetCore.Identity;

namespace Rota.Domain.Identities;

public class ApplicationUserPasskey : IdentityUserPasskey<Guid>
{
    public virtual ApplicationUser User { get; set; } = default!;
}
