using Microsoft.AspNetCore.Identity;

namespace Rota.Domain.Identities;

public class ApplicationRole : IdentityRole<Guid>
{
    public ApplicationRole()
    {
        RoleClaims = new HashSet<ApplicationRoleClaim>();
        UserRoles = new HashSet<ApplicationUserRole>();
    }

    public ApplicationRole(string roleName) : base(roleName)
    {
        RoleClaims = new HashSet<ApplicationRoleClaim>();
        UserRoles = new HashSet<ApplicationUserRole>();
    }

    /// <summary>İnsan-okur rol adı (UI'da gösterilir); <see cref="IdentityRole{TKey}.Name"/> slug'dır.</summary>
    public string? DisplayName { get; set; }
    public string? Description { get; set; }

    /// <summary>Yerleşik (sistem) rol mü? Öyleyse silinemez/yeniden adlandırılamaz.</summary>
    public bool IsSystem { get; set; }

    public virtual ICollection<ApplicationRoleClaim> RoleClaims { get; set; }
    public virtual ICollection<ApplicationUserRole> UserRoles { get; set; }
}
