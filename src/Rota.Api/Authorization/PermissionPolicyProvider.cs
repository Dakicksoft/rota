using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Rota.Api.Authorization;

/// <summary>
/// İzin adı (<c>service:action:resource</c> — <c>':'</c> içerir) taşıyan policy isimlerini dinamik
/// olarak <see cref="PermissionRequirement"/>'a çevirir; diğer policy'leri varsayılan sağlayıcıya
/// devreder. Böylece endpoint'ler herhangi bir izni önceden policy tanımlamadan
/// <c>.RequireAuthorization("fleet-ops:create:vehicle")</c> ile kullanabilir.
/// </summary>
public sealed class PermissionPolicyProvider : IAuthorizationPolicyProvider
{
    private readonly DefaultAuthorizationPolicyProvider _fallback;

    public PermissionPolicyProvider(IOptions<AuthorizationOptions> options)
        => _fallback = new DefaultAuthorizationPolicyProvider(options);

    public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => _fallback.GetDefaultPolicyAsync();

    public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => _fallback.GetFallbackPolicyAsync();

    public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (IsPermissionPolicy(policyName))
        {
            var policy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(policyName))
                .Build();
            return Task.FromResult<AuthorizationPolicy?>(policy);
        }

        return _fallback.GetPolicyAsync(policyName);
    }

    private static bool IsPermissionPolicy(string policyName) =>
        policyName.Contains(':') || policyName == "*";
}
