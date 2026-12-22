using Rota.Domain.Entities;
using Rota.Domain.Scanning;

namespace Rota.Tests.Orders;

[TestFixture]
public sealed class BarcodeNormalizationTests
{
    [TestCase("TR 1234 5678", "TR12345678")]
    [TestCase("tr-1234-5678", "TR12345678")]
    [TestCase("TR12345678", "TR12345678")]
    [TestCase("  tr12345678  ", "TR12345678")]
    public void Reader_Formatting_Does_Not_Change_The_Key(string input, string expected)
    {
        // Okuyucular aynı etiketi kimi zaman boşluklu, kimi zaman tireli döndürür.
        Assert.That(ParcelScan.NormalizeBarcode(input), Is.EqualTo(expected));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("---")]
    public void Unreadable_Barcode_Yields_An_Empty_Key(string? input)
    {
        Assert.That(ParcelScan.NormalizeBarcode(input), Is.Empty);
    }
}

[TestFixture]
public sealed class ScanVerifierTests
{
    private static readonly Guid StopA = Guid.CreateVersion7();
    private static readonly Guid StopB = Guid.CreateVersion7();

    private static readonly ScannableParcel BoxForA =
        new(Guid.CreateVersion7(), "TR-1001", null, StopA, "Koli 1");

    private static readonly ScannableParcel BoxForB =
        new(Guid.CreateVersion7(), "TR-1002", null, StopB, "Koli 2");

    private static readonly ScannableParcel BoxWithoutDestination =
        new(Guid.CreateVersion7(), "TR-1003", null, null, "Koli 3");

    private static readonly ScannableParcel BoxWithQr =
        new(Guid.CreateVersion7(), null, "QR-9001", StopA, "Koli 4");

    private static readonly List<ScannableParcel> Parcels =
        [BoxForA, BoxForB, BoxWithoutDestination, BoxWithQr];

    [Test]
    public void Right_Box_At_The_Right_Stop_Is_Matched()
    {
        var result = ScanVerifier.Verify("TR-1001", Parcels, StopA);

        Assert.Multiple(() =>
        {
            Assert.That(result.Result, Is.EqualTo(ParcelScanResult.Matched));
            Assert.That(result.ParcelId, Is.EqualTo(BoxForA.Id));
            Assert.That(result.ParcelName, Is.EqualTo("Koli 1"));
        });
    }

    [Test]
    public void Barcode_Matching_Ignores_Formatting()
    {
        Assert.That(ScanVerifier.Verify("tr 1001", Parcels, StopA).Result,
            Is.EqualTo(ParcelScanResult.Matched));
    }

    [Test]
    public void Qr_Code_Is_Accepted_Too()
    {
        // Etiketin barkodu okunmuyorsa sürücü QR'ı okutur; ikisi de aynı koliyi bulmalı.
        var result = ScanVerifier.Verify("QR9001", Parcels, StopA);

        Assert.That(result.ParcelId, Is.EqualTo(BoxWithQr.Id));
    }

    [Test]
    public void Box_For_Another_Stop_Is_Flagged()
    {
        var result = ScanVerifier.Verify("TR-1002", Parcels, StopA);

        Assert.Multiple(() =>
        {
            Assert.That(result.Result, Is.EqualTo(ParcelScanResult.WrongStop));
            Assert.That(result.ParcelId, Is.EqualTo(BoxForB.Id), "koli tanınmalı, sadece durak yanlış");
            Assert.That(result.Message, Does.Contain("bu durağa ait değil"));
        });
    }

    [Test]
    public void Box_Without_A_Destination_Fits_Any_Stop()
    {
        // Varış adresi belirtilmemiş koli siparişin genel varışına gider.
        Assert.That(ScanVerifier.Verify("TR-1003", Parcels, StopB).Result,
            Is.EqualTo(ParcelScanResult.Matched));
    }

    [Test]
    public void Loading_Scan_Does_Not_Check_The_Stop()
    {
        // Yükleme sırasında koli henüz hiçbir durağa ait değildir.
        Assert.That(ScanVerifier.Verify("TR-1002", Parcels, waypointPlaceId: null).Result,
            Is.EqualTo(ParcelScanResult.Matched));
    }

    [Test]
    public void Unknown_Barcode_Is_Reported()
    {
        var result = ScanVerifier.Verify("XX-9999", Parcels, StopA);

        Assert.Multiple(() =>
        {
            Assert.That(result.Result, Is.EqualTo(ParcelScanResult.UnknownBarcode));
            Assert.That(result.ParcelId, Is.Null);
        });
    }

    [Test]
    public void Empty_Scan_Is_Not_A_Match()
    {
        Assert.That(ScanVerifier.Verify("   ", Parcels, StopA).Result,
            Is.EqualTo(ParcelScanResult.UnknownBarcode));
    }

    [Test]
    public void Second_Scan_Of_The_Same_Box_Is_A_Duplicate()
    {
        var result = ScanVerifier.Verify("TR-1001", Parcels, StopA, new HashSet<Guid> { BoxForA.Id });

        Assert.Multiple(() =>
        {
            Assert.That(result.Result, Is.EqualTo(ParcelScanResult.Duplicate));
            Assert.That(result.Message, Does.Contain("zaten okutulmuş"));
        });
    }

    [Test]
    public void Duplicate_Is_Reported_Before_Wrong_Stop()
    {
        // Sürücü ikinci kez okuttuysa asıl söylenmesi gereken budur.
        var result = ScanVerifier.Verify("TR-1002", Parcels, StopA, new HashSet<Guid> { BoxForB.Id });

        Assert.That(result.Result, Is.EqualTo(ParcelScanResult.Duplicate));
    }
}

[TestFixture]
public sealed class ScanReconciliationTests
{
    private static readonly Guid StopA = Guid.CreateVersion7();
    private static readonly Guid StopB = Guid.CreateVersion7();

    private static readonly ScannableParcel First = new(Guid.CreateVersion7(), "A1", null, StopA, "Koli 1");
    private static readonly ScannableParcel Second = new(Guid.CreateVersion7(), "A2", null, StopA, "Koli 2");
    private static readonly ScannableParcel Elsewhere = new(Guid.CreateVersion7(), "B1", null, StopB, "Koli 3");
    private static readonly ScannableParcel Unassigned = new(Guid.CreateVersion7(), "C1", null, null, "Koli 4");

    private static readonly List<ScannableParcel> Parcels = [First, Second, Elsewhere, Unassigned];

    [Test]
    public void Only_Boxes_For_This_Stop_Are_Expected()
    {
        var result = ScanVerifier.Reconcile(Parcels, StopA, new HashSet<Guid>());

        Assert.Multiple(() =>
        {
            // Adresi olmayan koli her durakta beklenir.
            Assert.That(result.ExpectedCount, Is.EqualTo(3));
            Assert.That(result.Expected, Does.Not.Contain(Elsewhere));
        });
    }

    [Test]
    public void Loading_Expects_The_Whole_Order()
    {
        var result = ScanVerifier.Reconcile(Parcels, waypointPlaceId: null, new HashSet<Guid>());

        Assert.That(result.ExpectedCount, Is.EqualTo(4));
    }

    [Test]
    public void Unscanned_Boxes_Are_Reported_As_Missing()
    {
        // Araçta unutulan yükü ancak bu liste gösterir.
        var result = ScanVerifier.Reconcile(Parcels, StopA, new HashSet<Guid> { First.Id });

        Assert.Multiple(() =>
        {
            Assert.That(result.ScannedCount, Is.EqualTo(1));
            Assert.That(result.Missing.Select(p => p.Name), Is.EquivalentTo(new[] { "Koli 2", "Koli 4" }));
            Assert.That(result.IsComplete, Is.False);
        });
    }

    [Test]
    public void Fully_Scanned_Stop_Is_Complete()
    {
        var result = ScanVerifier.Reconcile(
            Parcels, StopA, new HashSet<Guid> { First.Id, Second.Id, Unassigned.Id });

        Assert.Multiple(() =>
        {
            Assert.That(result.Missing, Is.Empty);
            Assert.That(result.IsComplete, Is.True);
        });
    }

    [Test]
    public void Unknown_Barcodes_Surface_As_Extra_Load()
    {
        var result = ScanVerifier.Reconcile(
            Parcels, StopA, new HashSet<Guid> { First.Id, Second.Id, Unassigned.Id },
            ["ZZ-1", "zz 1", "ZZ-2"]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Extra, Is.EquivalentTo(new[] { "ZZ1", "ZZ2" }), "aynı etiket iki kez sayılmamalı");
            Assert.That(result.IsComplete, Is.False, "fazla yük de mutabakatı bozar");
        });
    }

    [Test]
    public void Boxes_Scanned_For_Another_Stop_Do_Not_Count_Here()
    {
        var result = ScanVerifier.Reconcile(Parcels, StopA, new HashSet<Guid> { Elsewhere.Id });

        Assert.That(result.ScannedCount, Is.Zero);
    }
}
