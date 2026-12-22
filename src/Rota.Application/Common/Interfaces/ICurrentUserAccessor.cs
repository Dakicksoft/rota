using System.Security.Claims;

namespace Rota.Application.Common.Services;

/// <summary>
/// Interface to access the current user's session information.
/// </summary>
public interface ICurrentUserAccessor
{
    /// <summary>
    /// Gets the current session information of the user.
    /// </summary>
    ClaimsPrincipal? User { get; }
    Guid? UserId { get; }

    /// <summary>Aktif kullanıcının bağlı olduğu şirket (tenant). Çok-kiracılık kapsamı için kullanılır.</summary>
    Guid? CompanyId { get; }
}
