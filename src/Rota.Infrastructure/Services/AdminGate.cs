// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Options;
using Rota.Application.Common.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Rota.Infrastructure.Services;

/// <summary>
/// Yönetici yetkisini, oturum claim'lerine değil kullanıcının veritabanındaki gerçek e-posta
/// adresine bakarak belirler. Böylece kullanıcı adı e-postadan farklı olsa bile yetki doğru
/// çözülür ve claim'lerin nasıl doldurulduğuna bağımlılık kalmaz.
/// </summary>
public sealed class AdminGate(
    ICurrentUserAccessor currentUser,
    IApplicationDbContext db,
    IOptions<AdminOptions> options) : IAdminGate
{
    public async Task<bool> IsAdminAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId;
        if (userId is null) return false;

        var admins = options.Value.Emails;
        if (admins is null || admins.Length == 0) return false;

        var email = await db.Users
            .Where(u => u.Id == userId.Value)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(ct);

        return email is not null && admins.Contains(email, StringComparer.OrdinalIgnoreCase);
    }

    public async Task EnsureAdminAsync(CancellationToken ct = default)
    {
        if (!await IsAdminAsync(ct))
            throw new UnauthorizedAccessException("Bu işlem için yönetici yetkisi gerekir.");
    }
}
