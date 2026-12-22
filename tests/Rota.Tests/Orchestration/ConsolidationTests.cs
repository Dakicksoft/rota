using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Tests.Orchestration;

/// <summary>
/// Parsiyel konsolidasyon: desi hesabı ve sefer maliyetinin siparişlere paylaştırılması.
/// Bu sayılar doğrudan faturaya gittiği için kuruş toplamının tutması şart.
/// </summary>
[TestFixture]
public sealed class ConsolidationTests
{
    private static ManifestOrder Link(
        double weightKg, double desi = 0, double volumeM3 = 0, int stopCount = 2) =>
        ManifestOrder.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), 1,
            weightKg, volumeM3, desi, stopCount);

    // ── Desi ve ücretlendirilebilir ağırlık ─────────────────────────────────────

    [Test]
    public void Desi_divides_volume_by_three_thousand()
    {
        // 100 × 60 × 50 cm = 300.000 cm³ → 100 desi
        Assert.That(CargoUnits.Desi(100, 60, 50, "cm"), Is.EqualTo(100).Within(0.001));
    }

    [Test]
    public void Desi_honours_the_dimension_unit()
    {
        // Aynı kutu metre cinsinden verilince de aynı desi çıkmalı.
        Assert.That(CargoUnits.Desi(1.0, 0.6, 0.5, "m"), Is.EqualTo(100).Within(0.001));
    }

    [Test]
    public void Chargeable_weight_takes_the_greater_of_actual_and_desi()
    {
        Assert.Multiple(() =>
        {
            // Hafif ama hacimli yük: desi ücretlendirilir.
            Assert.That(CargoUnits.ChargeableWeight(12, 100), Is.EqualTo(100));
            // Ağır ve yoğun yük: gerçek ağırlık ücretlendirilir.
            Assert.That(CargoUnits.ChargeableWeight(900, 100), Is.EqualTo(900));
        });
    }

    [Test]
    public void Manifest_order_freezes_chargeable_weight_on_create()
    {
        var link = Link(weightKg: 12, desi: 100);

        // Girdi ağırlığı 12 kg olsa da faturalanacak ölçü 100.
        Assert.That(link.ChargeableWeightKg, Is.EqualTo(100));
    }

    // ── Maliyet paylaştırma ─────────────────────────────────────────────────────

    [Test]
    public void Cost_is_split_by_chargeable_weight()
    {
        List<ManifestOrder> orders = [Link(weightKg: 300, desi: 0), Link(weightKg: 100, desi: 0)];

        var allocations = CostAllocator.Allocate(orders, 400_00, CostAllocationBasis.ChargeableWeight);

        Assert.Multiple(() =>
        {
            // 300/400 ve 100/400 oranında: 300 TL ve 100 TL.
            Assert.That(allocations[0].Amount, Is.EqualTo(300_00));
            Assert.That(allocations[1].Amount, Is.EqualTo(100_00));
            Assert.That(allocations[0].Percent, Is.EqualTo(75m));
        });
    }

    [Test]
    public void Rounding_remainder_goes_to_the_last_line()
    {
        // 100,00 TL üçe bölününce 33,33 + 33,33 + 33,34 olmalı — toplam tutmalı.
        List<ManifestOrder> orders = [Link(10), Link(10), Link(10)];

        var allocations = CostAllocator.Allocate(orders, 100_00, CostAllocationBasis.Equal);

        Assert.Multiple(() =>
        {
            Assert.That(allocations.Sum(a => a.Amount), Is.EqualTo(100_00),
                "kuruş kaybı olursa faturaların toplamı sefer maliyetini tutmaz");
            Assert.That(allocations[^1].Amount, Is.EqualTo(3334));
        });
    }

    [Test]
    public void Allocation_falls_back_to_equal_when_basis_is_missing()
    {
        // Hiçbir siparişin ağırlığı girilmemiş: maliyeti tek satıra yıkmaktansa eşit böl.
        List<ManifestOrder> orders = [Link(0), Link(0)];

        var allocations = CostAllocator.Allocate(orders, 200_00, CostAllocationBasis.Weight);

        Assert.Multiple(() =>
        {
            Assert.That(allocations[0].Amount, Is.EqualTo(100_00));
            Assert.That(allocations[1].Amount, Is.EqualTo(100_00));
        });
    }

    [Test]
    public void Volume_basis_uses_cubic_metres()
    {
        List<ManifestOrder> orders =
        [
            Link(weightKg: 1000, volumeM3: 2),   // ağır ama küçük
            Link(weightKg: 100, volumeM3: 8),    // hafif ama hacimli
        ];

        var allocations = CostAllocator.Allocate(orders, 1_000_00, CostAllocationBasis.Volume);

        // Hacim ölçüsünde hafif-hacimli yük maliyetin çoğunu üstlenir.
        Assert.Multiple(() =>
        {
            Assert.That(allocations[0].Amount, Is.EqualTo(200_00));
            Assert.That(allocations[1].Amount, Is.EqualTo(800_00));
        });
    }

    [Test]
    public void Manual_basis_keeps_existing_shares()
    {
        var first = Link(100);
        var second = Link(100);
        first.SetShare(700_00, 70m);
        second.SetShare(300_00, 30m);

        var allocations = CostAllocator.Allocate([first, second], 1_000_00, CostAllocationBasis.Manual);

        // Elle paylaştırmada hesaplayıcı operatörün girdiği tutarlara dokunmaz.
        Assert.Multiple(() =>
        {
            Assert.That(allocations[0].Amount, Is.EqualTo(700_00));
            Assert.That(allocations[1].Amount, Is.EqualTo(300_00));
        });
    }

    [Test]
    public void Empty_or_zero_cost_yields_no_allocation()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CostAllocator.Allocate([], 100_00, CostAllocationBasis.Equal), Is.Empty);
            Assert.That(CostAllocator.Allocate([Link(10)], 0, CostAllocationBasis.Equal), Is.Empty);
        });
    }

    [Test]
    public void Invoiced_share_cannot_be_reallocated()
    {
        var link = Link(100);
        link.SetShare(500_00, 50m);
        link.AttachInvoice(Guid.CreateVersion7());

        // Faturalanmış pay sabittir; servis bu satırı süzer, entity de kendini korur.
        Assert.That(() => link.SetShare(600_00, 60m), Throws.InvalidOperationException);
    }

    // ── Sefer durumu ────────────────────────────────────────────────────────────

    [Test]
    public void Mode_follows_the_order_count()
    {
        var manifest = Manifest.Create(null, null);

        manifest.SetLoadTotals(1000, 5, 1000, orderCount: 1);
        Assert.That(manifest.Mode, Is.EqualTo(TransportMode.Full), "tek sipariş komple");

        manifest.SetLoadTotals(1500, 8, 1500, orderCount: 3);
        Assert.That(manifest.Mode, Is.EqualTo(TransportMode.Partial), "çok sipariş parsiyel");
    }

    [Test]
    public void Explicit_mode_survives_total_updates()
    {
        var manifest = Manifest.Create(null, null);
        manifest.SetMode(TransportMode.Drayage);

        manifest.SetLoadTotals(1000, 5, 1000, orderCount: 3);

        // Operatörün seçtiği özel mod (liman çekişi) sipariş sayısıyla ezilmemeli.
        Assert.That(manifest.Mode, Is.EqualTo(TransportMode.Drayage));
    }

    [Test]
    public void Completed_manifest_stops_accepting_orders()
    {
        var manifest = Manifest.Create(null, null);
        Assert.That(manifest.AcceptsOrders, Is.True);

        // Durum makinesi doğrudan draft→completed geçişine izin vermez; yasal yol izlenir.
        manifest.Start(DateTime.UtcNow);
        Assert.That(manifest.AcceptsOrders, Is.True, "yoldaki sefere sipariş eklenebilir");

        manifest.Complete(DateTime.UtcNow);
        Assert.That(manifest.AcceptsOrders, Is.False);
    }

    [Test]
    public void Negative_linehaul_cost_is_rejected()
    {
        var manifest = Manifest.Create(null, null);

        Assert.Throws<ArgumentException>(() =>
            manifest.SetCosting(-1, CostAllocationBasis.Equal));
    }
}
