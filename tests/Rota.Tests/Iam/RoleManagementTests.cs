using Rota.Application.Common.Security;

namespace Rota.Tests.Iam;

/// <summary>
/// Departman rolleri ve izin kümeleri.
///
/// <para>Roller lojistik firmalarının olağan departmanlarına göre kurulu. Testler
/// kümelerin <b>tam içeriğini</b> sabitlemiyor — o, firmadan firmaya değişir ve ekrandan
/// düzenlenebilir. Sabitlenen şey, bir rolün <i>görmemesi gereken</i> yeri görmemesi:
/// yanlış tarafa açılan bir izin, kimsenin fark etmediği bir veri sızıntısıdır.</para>
/// </summary>
[TestFixture]
public sealed class RoleCatalogTests
{
    private static IReadOnlyList<string> Permissions(string role) =>
        SystemRoles.All.Single(r => r.Name == role).Permissions;

    [Test]
    public void Lojistik_departmanlarinin_tamami_karsilaniyor()
    {
        string[] expected =
        [
            SystemRoles.Owner, SystemRoles.Admin, SystemRoles.Dispatcher, SystemRoles.Driver,
            SystemRoles.Accountant, SystemRoles.CallCenter, SystemRoles.Sales,
            SystemRoles.Warehouse, SystemRoles.Purchasing, SystemRoles.HumanResources,
            SystemRoles.FleetMaintenance, SystemRoles.Compliance, SystemRoles.Member,
        ];

        Assert.That(SystemRoles.All.Select(r => r.Name), Is.EquivalentTo(expected));
    }

    [Test]
    public void Her_rolun_gorunen_adi_ve_acikamasi_var()
    {
        // Rol seçim kutusunda slug görmek kullanıcıyı "call-center nedir" sorusuna bırakır.
        Assert.Multiple(() =>
        {
            foreach (var role in SystemRoles.All)
            {
                Assert.That(role.DisplayName, Is.Not.Empty, role.Name);
                Assert.That(role.Description, Is.Not.Empty, role.Name);
            }
        });
    }

    [Test]
    public void Butun_izinler_katalogda_tanimli()
    {
        var catalog = Rota.Application.Common.Security.Permissions.Catalog;
        var known = catalog.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var services = catalog.Select(p => p.Service).ToHashSet(StringComparer.Ordinal);

        // Joker izin (ledger:*:*) katalogda birebir yoktur; servis adının tanınması yeter.
        bool Tanimli(string permission)
        {
            if (known.Contains(permission)) return true;

            var parts = permission.Split(':');
            return parts.Length == 3 && parts.Contains("*")
                   && (parts[0] == "*" || services.Contains(parts[0]));
        }

        var unknown = SystemRoles.All
            .SelectMany(r => r.Permissions.Select(p => (r.Name, Permission: p)))
            .Where(x => !Tanimli(x.Permission))
            .ToList();

        // Tanınmayan izin hiçbir uca karşılık gelmez; rol sessizce yetkisiz kalır.
        Assert.That(unknown, Is.Empty,
            string.Join(", ", unknown.Select(x => $"{x.Name}: {x.Permission}")));
    }

    [Test]
    public void Yalnizca_sahip_her_seye_yetkili()
    {
        var wildcard = SystemRoles.All
            .Where(r => r.Permissions.Contains(Rota.Application.Common.Security.Permissions.All))
            .Select(r => r.Name);

        Assert.That(wildcard, Is.EquivalentTo(new[] { SystemRoles.Owner }));
    }

    [Test]
    public void Cagri_merkezi_mali_veriye_erisemez()
    {
        // Telefondaki kişinin defter, bordro ve maliyet görmesi için sebep yok; veri
        // sızıntısının en sık kaynağı bu masadır.
        var permissions = Permissions(SystemRoles.CallCenter);

        Assert.Multiple(() =>
        {
            Assert.That(permissions, Has.None.StartsWith("ledger:"));
            Assert.That(permissions, Has.None.StartsWith("hr:"));
            Assert.That(permissions, Has.None.StartsWith("profit:"));
            Assert.That(permissions, Has.None.StartsWith("iam:"));
        });
    }

    [Test]
    public void Depo_ve_surucu_defter_gormez()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Permissions(SystemRoles.Warehouse), Has.None.StartsWith("ledger:"));
            Assert.That(Permissions(SystemRoles.Driver), Has.None.StartsWith("ledger:"));
            Assert.That(Permissions(SystemRoles.Driver), Has.None.StartsWith("hr:"));
        });
    }

    [Test]
    public void Muhasebe_sefer_planlayamaz_ama_siparisi_gorur()
    {
        var permissions = Permissions(SystemRoles.Accountant);

        Assert.Multiple(() =>
        {
            // Faturayı kesebilmek için neyin taşındığını görmek gerekir.
            Assert.That(permissions, Does.Contain(
                Rota.Application.Common.Security.Permissions.FleetOpsViewOrder));

            // Ama sefere müdahale etmez.
            Assert.That(permissions, Has.None.EqualTo(
                Rota.Application.Common.Security.Permissions.FleetOpsDispatchOrder));
            Assert.That(permissions, Has.None.EqualTo(
                Rota.Application.Common.Security.Permissions.FleetOpsCreateOrder));
        });
    }

    [Test]
    public void Kullanici_ve_rol_yonetimi_yalnizca_sahip_ve_yoneticide()
    {
        var manage = SystemRoles.All
            .Where(r => r.Permissions.Contains(
                            Rota.Application.Common.Security.Permissions.IamManageUser)
                        || r.Permissions.Contains(
                            Rota.Application.Common.Security.Permissions.All))
            .Select(r => r.Name);

        Assert.That(manage, Is.EquivalentTo(new[] { SystemRoles.Owner, SystemRoles.Admin }));
    }
}
