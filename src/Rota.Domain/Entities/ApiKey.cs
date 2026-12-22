using Rota.Domain.Common;
using Rota.Domain.Enums;

namespace Rota.Domain.Entities;

/// <summary>
/// Makine-istemci kimlik doğrulaması için API anahtarı (Fleetbase <c>flb_live_</c>/<c>flb_test_</c>
/// karşılığı; Rota'da <c>rota_live_</c>/<c>rota_test_</c>). Şirkete bağlıdır (<see cref="ICompanyScoped"/>)
/// ve bir IAM <see cref="Role"/> slug'ıyla davranır — böylece izinler kullanıcı girişleriyle aynı
/// modeli (rol → Permission claim'leri) kullanır. Yalnızca <see cref="KeyHash"/> saklanır; tam anahtar
/// oluşturma anında bir kez gösterilir.
/// </summary>
public sealed class ApiKey : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }

    public string Name { get; private set; } = null!;

    /// <summary>Tanıma için gösterilen ön ek (ör. <c>rota_test_A1b2C3</c>); tam anahtar saklanmaz.</summary>
    public string Prefix { get; private set; } = null!;

    public ApiKeyEnvironment Environment { get; private set; }

    /// <summary>Tam anahtarın SHA-256 özeti (ikili). Kimlik doğrulama araması bunun üzerinden yapılır.</summary>
    public byte[] KeyHash { get; private set; } = null!;

    /// <summary>Anahtarın davrandığı IAM rol slug'ı — izinler bu rolden çözülür.</summary>
    public string Role { get; private set; } = null!;

    public DateTime? LastUsedAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }
    public bool IsActive { get; private set; } = true;

    private ApiKey() { }

    public static ApiKey Create(
        string name, ApiKeyEnvironment environment, string role, string prefix, byte[] keyHash, DateTime? expiresAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        ArgumentNullException.ThrowIfNull(keyHash);

        return new ApiKey
        {
            Name = name.Trim(),
            Environment = environment,
            Role = role.Trim().ToLowerInvariant(),
            Prefix = prefix,
            KeyHash = keyHash,
            ExpiresAt = expiresAt,
            IsActive = true,
        };
    }

    public void Revoke() => IsActive = false;

    public void MarkUsed(DateTime at) => LastUsedAt = at;

    /// <summary>Anahtar şu an kullanılabilir mi (aktif, silinmemiş, süresi geçmemiş)?</summary>
    public bool IsUsable(DateTime now) =>
        IsActive && Deleted is null && (ExpiresAt is null || ExpiresAt > now);
}
