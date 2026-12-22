using Rota.Domain.Common;
using Rota.Domain.Enums;

namespace Rota.Domain.Entities;

/// <summary>
/// Bir şirkete (tenant) kullanıcı daveti. Şirket kapsamlıdır (<see cref="ICompanyScoped"/>):
/// CompanyId kayıt sırasında TenantInterceptor ile atanır ve okuma global query filter ile
/// aktif şirkete sınırlanır.
/// </summary>
public sealed class Invite : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string Email { get; private set; } = null!;
    public string Role { get; private set; } = "member";
    public string Code { get; private set; } = null!;
    public InviteStatus Status { get; private set; } = InviteStatus.Pending;
    public DateTime ExpiresAt { get; private set; }

    private Invite() { }

    public static Invite Create(string email, string role = "member", TimeSpan? validity = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        return new Invite
        {
            Email = email.Trim().ToLowerInvariant(),
            Role = string.IsNullOrWhiteSpace(role) ? "member" : role.Trim(),
            Code = Guid.CreateVersion7().ToString("N"),
            Status = InviteStatus.Pending,
            ExpiresAt = DateTime.UtcNow.Add(validity ?? TimeSpan.FromDays(7)),
        };
    }

    public bool IsExpired => DateTime.UtcNow > ExpiresAt;

    public void Accept()
    {
        if (Status != InviteStatus.Pending) throw new InvalidOperationException("Yalnızca bekleyen davet kabul edilebilir.");
        Status = InviteStatus.Accepted;
    }

    public void Revoke() => Status = InviteStatus.Revoked;
}
