using Rota.Application.Common.Security;

namespace Rota.Tests.Security;

[TestFixture]
public sealed class PermissionMatcherTests
{
    private static IReadOnlySet<string> Set(params string[] items) =>
        items.ToHashSet(StringComparer.OrdinalIgnoreCase);

    [Test]
    public void Exact_match_grants()
    {
        Assert.That(PermissionMatcher.IsGranted(Set("fleet-ops:create:vehicle"), "fleet-ops:create:vehicle"), Is.True);
    }

    [Test]
    public void Different_service_denies()
    {
        Assert.That(PermissionMatcher.IsGranted(Set("iam:list:role"), "fleet-ops:create:vehicle"), Is.False);
    }

    [Test]
    public void Service_wildcard_grants_any_action_and_resource_within_service()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PermissionMatcher.IsGranted(Set("fleet-ops:*:*"), "fleet-ops:create:vehicle"), Is.True);
            Assert.That(PermissionMatcher.IsGranted(Set("fleet-ops:*:*"), "iam:list:role"), Is.False);
        });
    }

    [Test]
    public void Action_wildcard_grants_only_matching_resource()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PermissionMatcher.IsGranted(Set("fleet-ops:*:vehicle"), "fleet-ops:delete:vehicle"), Is.True);
            Assert.That(PermissionMatcher.IsGranted(Set("fleet-ops:*:vehicle"), "fleet-ops:delete:order"), Is.False);
        });
    }

    [Test]
    public void Superadmin_grants_everything()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PermissionMatcher.IsGranted(Set("*:*:*"), "fleet-ops:create:vehicle"), Is.True);
            Assert.That(PermissionMatcher.IsGranted(Set("*"), "iam:manage:user"), Is.True);
        });
    }

    [Test]
    public void Empty_granted_denies()
    {
        Assert.That(PermissionMatcher.IsGranted(Set(), "fleet-ops:create:vehicle"), Is.False);
    }

    [Test]
    public void Matching_is_case_insensitive()
    {
        Assert.That(PermissionMatcher.IsGranted(Set("Fleet-Ops:Create:Vehicle"), "fleet-ops:create:vehicle"), Is.True);
    }
}

[TestFixture]
public sealed class IamCatalogTests
{
    /// <summary>Seed güvencesi: her sistem rolünün her izni katalogda tanımlı olmalı.</summary>
    [Test]
    public void Every_system_role_permission_exists_in_catalog()
    {
        var catalog = Permissions.Catalog.Select(p => p.Name).ToHashSet();

        foreach (var role in SystemRoles.All)
        foreach (var perm in role.Permissions)
        {
            // Joker izinler (ör. "fleet-ops:*:*") matcher ile doğrulanır; somut katalog girişi
            // gerektirmezler. Yalnızca somut izinlerin katalogda tanımlı olması beklenir.
            if (perm.Contains('*'))
                continue;

            Assert.That(catalog, Does.Contain(perm),
                $"'{role.Name}' rolündeki '{perm}' izni katalogda tanımlı değil.");
        }
    }

    [Test]
    public void Catalog_names_are_unique()
    {
        var names = Permissions.Catalog.Select(p => p.Name).ToList();
        Assert.That(names, Is.Unique);
    }

    [Test]
    public void Well_known_permission_constants_are_in_catalog()
    {
        var catalog = Permissions.Catalog.Select(p => p.Name).ToHashSet();
        Assert.Multiple(() =>
        {
            Assert.That(catalog, Does.Contain(Permissions.All));
            Assert.That(catalog, Does.Contain(Permissions.IamListRole));
            Assert.That(catalog, Does.Contain(Permissions.FleetOpsCreateVehicle));
        });
    }
}
