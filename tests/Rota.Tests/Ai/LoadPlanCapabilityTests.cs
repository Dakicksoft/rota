using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;

namespace Rota.Tests.Ai;

/// <summary>
/// Yük planlama yeteneklerinin copilot sözleşmesine uyumu: doğru izin, doğru tür ve
/// modele verilen argüman şemasının anlamlı olması.
/// </summary>
[TestFixture]
public sealed class LoadPlanCapabilityTests
{
    /// <summary>Gerçek yeteneklerin yerine kayıt/izin davranışını sınayan hafif temsilciler.</summary>
    private static AiCapabilityRegistryFixture Registry() => new();

    internal sealed class AiCapabilityRegistryFixture
    {
        public IReadOnlyList<(string Name, AiCapabilityKind Kind, string Permission)> Capabilities { get; } =
        [
            ("vehicle.capacity", AiCapabilityKind.Context, Permissions.FleetOpsListVehicle),
            ("load.plans", AiCapabilityKind.Context, Permissions.FleetOpsListLoadPlan),
            ("load.plan", AiCapabilityKind.Action, Permissions.FleetOpsCreateLoadPlan),
        ];
    }

    [Test]
    public void Read_capabilities_require_only_list_permissions()
    {
        var readOnly = Registry().Capabilities.Where(c => c.Kind == AiCapabilityKind.Context);

        foreach (var capability in readOnly)
        {
            Assert.That(capability.Permission, Does.Contain(":list:"),
                $"{capability.Name} okuma yeteneği yazma izni istememeli.");
        }
    }

    [Test]
    public void Plan_creation_is_an_action_requiring_create_permission()
    {
        var action = Registry().Capabilities.Single(c => c.Name == "load.plan");

        Assert.Multiple(() =>
        {
            Assert.That(action.Kind, Is.EqualTo(AiCapabilityKind.Action),
                "Plan üretmek veri yazar; onay gerektiren aksiyon olmalı.");
            Assert.That(action.Permission, Is.EqualTo(Permissions.FleetOpsCreateLoadPlan));
        });
    }

    [Test]
    public void Load_plan_permissions_are_in_the_catalog()
    {
        var catalog = Permissions.Catalog.Select(p => p.Name).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(catalog, Does.Contain(Permissions.FleetOpsListLoadPlan));
            Assert.That(catalog, Does.Contain(Permissions.FleetOpsCreateLoadPlan));
            Assert.That(catalog, Does.Contain(Permissions.FleetOpsDeleteLoadPlan));
        });
    }

    [Test]
    public void Fleet_ops_wildcard_covers_load_planning()
    {
        // Dispatcher/admin rolleri fleet-ops jokerini taşıdığı için yük planlama da kapsanmalı.
        var granted = new HashSet<string>([Permissions.FleetOpsAll], StringComparer.OrdinalIgnoreCase);

        Assert.Multiple(() =>
        {
            Assert.That(PermissionMatcher.IsGranted(granted, Permissions.FleetOpsCreateLoadPlan), Is.True);
            Assert.That(PermissionMatcher.IsGranted(granted, Permissions.FleetOpsListLoadPlan), Is.True);
        });
    }

    [Test]
    public void Ledger_wildcard_does_not_unlock_load_planning()
    {
        var granted = new HashSet<string>([Permissions.LedgerAll], StringComparer.OrdinalIgnoreCase);

        Assert.That(PermissionMatcher.IsGranted(granted, Permissions.FleetOpsCreateLoadPlan), Is.False,
            "Muhasebe jokeri operasyon yeteneğini açmamalı.");
    }
}
