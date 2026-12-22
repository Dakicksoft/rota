using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Kullanıcı ↔ Şirket üyeliği (Fleetbase'deki <c>CompanyUser</c> pivotu). Bir kullanıcı birden
/// çok şirkete üye olabilir; <see cref="IsDefault"/> giriş sonrası aktif olan şirketi belirler
/// (CompanyId claim'i buradan üretilir). <see cref="Role"/> şimdilik basit metin
/// (owner/admin/member); gerçek RBAC Faz 1c'de gelir.
/// </summary>
public sealed class CompanyUser : BaseAuditableEntity
{
    public Guid UserId { get; private set; }
    public Guid CompanyId { get; private set; }
    public string Role { get; private set; } = "member";
    public bool IsDefault { get; private set; }

    private CompanyUser() { }

    public static CompanyUser Create(Guid userId, Guid companyId, string role = "member", bool isDefault = false) =>
        new()
        {
            UserId = userId,
            CompanyId = companyId,
            // Slug, Role.Name ile birebir eşleşmeli (izin çözümlemesindeki join büyük/küçük harfe duyarlı).
            Role = string.IsNullOrWhiteSpace(role) ? "member" : role.Trim().ToLowerInvariant(),
            IsDefault = isDefault,
        };

    public void SetDefault(bool isDefault) => IsDefault = isDefault;

    public void ChangeRole(string role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        Role = role.Trim().ToLowerInvariant();
    }
}
