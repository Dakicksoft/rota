
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using CleanArchitecture.Blazor.Infrastructure.Extensions;
using Rota.Application.Common.Services;

namespace Rota.Infrastructure.Services;

/// <summary>
/// Provides access to the current user's session information.
/// </summary>
public class CurrentUserAccessor : ICurrentUserAccessor
{
    private readonly ICurrentUserContext _currentUserContext;

    /// <summary>
    /// Initializes a new instance of the <see cref="CurrentUserAccessor"/> class.
    /// </summary>
    /// <param name="currentUserContext">The current user context.</param>
    public CurrentUserAccessor(ICurrentUserContext currentUserContext)
    {
        _currentUserContext = currentUserContext;
    }

    /// <summary>
    /// Gets the session information of the current user.
    /// </summary>
    public ClaimsPrincipal? User => _currentUserContext.GetCurrentUser();

    /// <summary>
    /// Oturumu açan <b>uygulama kullanıcısı</b>. Makine ve müşteri şemalarında null.
    ///
    /// <para>Mağaza anahtarı, API anahtarı ve portal anahtarı şemaları <c>NameIdentifier</c>
    /// talebine kendi kimliklerini (mağaza, anahtar, müşteri) yazıyor. Bunları kullanıcı
    /// saymak yalnızca yanlış değil, doğrudan hataya yol açıyordu: <c>audit_trails.user_id</c>
    /// sütunu <c>users</c> tablosuna bağlı olduğu için vitrinden verilen her sipariş
    /// "23503 foreign key violation" ile düşüyordu.</para>
    ///
    /// <para>Liste <b>izin veren</b> yönde: sonradan eklenen bir makine şeması, listeye
    /// yazılmadığı sürece kendiliğinden kullanıcı sayılmıyor.</para>
    /// </summary>
    public Guid? UserId =>
        IsApplicationUser(User) && Guid.TryParse(User?.GetUserId(), out var userId) ? userId : null;

    /// <summary>Yalnızca ASP.NET Identity çerezleriyle gelen kimlikler gerçek kullanıcı.</summary>
    private static bool IsApplicationUser(ClaimsPrincipal? user) =>
        user?.Identity?.AuthenticationType is { } scheme
        && (scheme == IdentityConstants.ApplicationScheme
            || scheme == IdentityConstants.ExternalScheme
            || scheme == IdentityConstants.TwoFactorUserIdScheme
            || scheme == IdentityConstants.TwoFactorRememberMeScheme
            // Konsol bugün yalnızca çerez kullanıyor (istemci useCookies/useSessionCookies'ten
            // birini hep true gönderiyor), ama MapIdentityApi jeton modunu da sunuyor:
            // listede olmasaydı jetona geçildiği gün denetim kayıtları sessizce kullanıcısız kalırdı.
            || scheme == IdentityConstants.BearerScheme);

    public Guid? CompanyId => Guid.TryParse(User?.GetCompanyId(), out var companyId) ? companyId : null;
}

