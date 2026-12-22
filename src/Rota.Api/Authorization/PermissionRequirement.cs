using Microsoft.AspNetCore.Authorization;

namespace Rota.Api.Authorization;

/// <summary>İstenen izni (<c>service:action:resource</c>) taşıyan authorization gereksinimi.</summary>
public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}
