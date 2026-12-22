using Rota.Domain.Compliance;
using Rota.Domain.Entities;

namespace Rota.Tests.Compliance;

/// <summary>
/// Yola çıkabilirlik değerlendirmesi. "Belge var mı" sorusu göründüğünden karmaşık:
/// yokluk ile süre dolması ayrı durumlardır, sonucu aynıdır; bazı belgelerin yokluğu
/// ise seferi durdurmaz.
/// </summary>
[TestFixture]
public sealed class DispatchReadinessTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);
    private static readonly Guid VehicleId = Guid.CreateVersion7();

    private static ComplianceDocument VehicleDoc(
        ComplianceDocumentType type, int expiresInDays, Guid? holderId = null) =>
        ComplianceDocument.Create(DocumentHolderType.Vehicle, holderId ?? VehicleId, type,
            Today.AddDays(-365), Today.AddDays(expiresInDays), $"BLG-{(int)type}");

    private static ReadinessCheck Evaluate(
        params ComplianceDocument[] documents) =>
        DispatchReadiness.Evaluate(DocumentHolderType.Vehicle, VehicleId, "34 ABC 123",
            documents, Today);

    /// <summary>Zorunlu araç belgelerinin tamamı geçerli.</summary>
    private static ComplianceDocument[] FullyCompliant() =>
        ComplianceDocument.TypesFor(DocumentHolderType.Vehicle)
            .Where(ComplianceDocument.IsBlocking)
            .Select(t => VehicleDoc(t, 200))
            .ToArray();

    [Test]
    public void Tum_zorunlu_belgeler_gecerliyse_yola_cikabilir()
    {
        var check = Evaluate(FullyCompliant());

        Assert.Multiple(() =>
        {
            Assert.That(check.IsReady, Is.True);
            Assert.That(check.Blocking, Is.Empty);
            Assert.That(check.Reason, Is.Null);
        });
    }

    [Test]
    public void Girilmemis_zorunlu_belge_seferi_durdurur()
    {
        // Hiç belge yoksa hepsi eksik sayılır.
        var check = Evaluate();

        Assert.Multiple(() =>
        {
            Assert.That(check.IsReady, Is.False);
            Assert.That(check.Blocking, Is.Not.Empty);
            Assert.That(check.Documents.All(d => d.State == DocumentState.Missing), Is.True);
        });
    }

    [Test]
    public void Suresi_dolmus_muayene_seferi_durdurur()
    {
        var documents = FullyCompliant().ToList();
        documents.RemoveAll(d => d.Type == ComplianceDocumentType.Inspection);
        documents.Add(VehicleDoc(ComplianceDocumentType.Inspection, -5));

        var check = Evaluate([.. documents]);

        Assert.Multiple(() =>
        {
            Assert.That(check.IsReady, Is.False);
            Assert.That(check.Blocking, Has.Count.EqualTo(1));
            Assert.That(check.Blocking[0].Type, Is.EqualTo(ComplianceDocumentType.Inspection));
            Assert.That(check.Reason, Does.Contain("Araç muayenesi"));
        });
    }

    [Test]
    public void Suresi_yaklasan_belge_durdurmaz_ama_uyarir()
    {
        var documents = FullyCompliant().ToList();
        documents.RemoveAll(d => d.Type == ComplianceDocumentType.TrafficInsurance);
        documents.Add(VehicleDoc(ComplianceDocumentType.TrafficInsurance, 10));

        var check = Evaluate([.. documents]);

        Assert.Multiple(() =>
        {
            Assert.That(check.IsReady, Is.True);
            Assert.That(check.Warnings, Has.Count.EqualTo(1));
            Assert.That(check.Warnings[0].DaysToExpiry, Is.EqualTo(10));
        });
    }

    [Test]
    public void Bugun_dolan_belge_hala_gecerlidir()
    {
        // Geçerlilik sonu dahildir; bir gün erken durdurmak seferi haksız yere iptal eder.
        var documents = FullyCompliant().ToList();
        documents.RemoveAll(d => d.Type == ComplianceDocumentType.Inspection);
        documents.Add(VehicleDoc(ComplianceDocumentType.Inspection, 0));

        var check = Evaluate([.. documents]);

        Assert.That(check.IsReady, Is.True);
    }

    [Test]
    public void Kasko_yoklugu_seferi_durdurmaz()
    {
        // Kasko isteğe bağlıdır; varsayılan değerlendirmeye bile girmez.
        var check = Evaluate(FullyCompliant());

        Assert.That(check.Documents.Any(d => d.Type == ComplianceDocumentType.CascoInsurance),
            Is.False);
    }

    [Test]
    public void Adr_belgesi_yalnizca_istenirse_aranir()
    {
        // Tehlikeli madde taşınmıyorsa ADR sorulmaz; istendiğinde eksikliği görünür.
        var withAdr = DispatchReadiness.Evaluate(
            DocumentHolderType.Vehicle, VehicleId, "34 ABC 123", FullyCompliant(), Today,
            [ComplianceDocumentType.AdrVehicleApproval]);

        Assert.Multiple(() =>
        {
            Assert.That(withAdr.Documents, Has.Count.EqualTo(1));
            Assert.That(withAdr.Documents[0].State, Is.EqualTo(DocumentState.Missing));
            Assert.That(withAdr.IsReady, Is.True, "ADR eksikliği tek başına durdurmaz");
        });
    }

    [Test]
    public void Yenilenen_belgede_en_gec_biten_gecerli_sayilir()
    {
        // Eski belge hâlâ kayıtlıysa değerlendirme yenisine bakmalı.
        var documents = FullyCompliant().ToList();
        documents.Add(VehicleDoc(ComplianceDocumentType.Inspection, 400));

        var check = Evaluate([.. documents]);
        var inspection = check.Documents.Single(d => d.Type == ComplianceDocumentType.Inspection);

        Assert.That(inspection.DaysToExpiry, Is.EqualTo(400));
    }

    [Test]
    public void Arsivlenen_belge_degerlendirmeye_girmez()
    {
        var documents = FullyCompliant().ToList();
        var inspection = documents.Single(d => d.Type == ComplianceDocumentType.Inspection);
        inspection.Archive();

        var check = Evaluate([.. documents]);

        Assert.That(check.Documents.Single(d => d.Type == ComplianceDocumentType.Inspection).State,
            Is.EqualTo(DocumentState.Missing));
    }

    [Test]
    public void Baska_araca_ait_belge_sayilmaz()
    {
        // Kimlik eşleşmesi yoksa belge başka aracın muayenesidir.
        var foreign = VehicleDoc(ComplianceDocumentType.Inspection, 200, Guid.CreateVersion7());

        var check = Evaluate(foreign);

        Assert.That(check.IsReady, Is.False);
    }

    [Test]
    public void Suresiz_belge_daima_gecerlidir()
    {
        var registration = ComplianceDocument.Create(
            DocumentHolderType.Vehicle, VehicleId, ComplianceDocumentType.Registration,
            Today.AddYears(-10));

        Assert.Multiple(() =>
        {
            Assert.That(registration.IsValidOn(Today), Is.True);
            Assert.That(registration.DaysToExpiry(Today), Is.Null);
        });
    }

    [Test]
    public void Arac_ve_surucu_birlikte_degerlendirilir()
    {
        var driverId = Guid.CreateVersion7();

        var vehicle = DispatchReadiness.Evaluate(
            DocumentHolderType.Vehicle, VehicleId, "34 ABC 123", FullyCompliant(), Today);

        var driver = DispatchReadiness.Evaluate(
            DocumentHolderType.Driver, driverId, "Ahmet Yılmaz", [], Today);

        var (isReady, reasons) = DispatchReadiness.Combine(vehicle, driver);

        Assert.Multiple(() =>
        {
            Assert.That(isReady, Is.False, "sürücü uygun değilse sefer başlamaz");
            Assert.That(reasons, Has.Count.EqualTo(1));
            Assert.That(reasons[0], Does.Contain("Ahmet Yılmaz"));
        });
    }

    [Test]
    public void Surucusuz_sefer_yalnizca_araca_bakar()
    {
        var vehicle = DispatchReadiness.Evaluate(
            DocumentHolderType.Vehicle, VehicleId, "34 ABC 123", FullyCompliant(), Today);

        var (isReady, _) = DispatchReadiness.Combine(vehicle, null);

        Assert.That(isReady, Is.True);
    }

    // ── Belge kartı kuralları ───────────────────────────────────────────────────

    [Test]
    public void Surucuye_arac_belgesi_verilemez()
    {
        Assert.Throws<ArgumentException>(() =>
            ComplianceDocument.Create(DocumentHolderType.Driver, Guid.NewGuid(),
                ComplianceDocumentType.Inspection, Today));
    }

    [Test]
    public void Araca_surucu_belgesi_verilemez()
    {
        Assert.Throws<ArgumentException>(() =>
            ComplianceDocument.Create(DocumentHolderType.Vehicle, Guid.NewGuid(),
                ComplianceDocumentType.Src, Today));
    }

    [Test]
    public void Bitis_tarihi_baslangictan_once_olamaz()
    {
        Assert.Throws<ArgumentException>(() =>
            ComplianceDocument.Create(DocumentHolderType.Vehicle, VehicleId,
                ComplianceDocumentType.Inspection, Today, Today.AddDays(-1)));
    }

    [Test]
    public void Zorunluluk_esleme_tablosu_beklendigi_gibi()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ComplianceDocument.IsBlocking(ComplianceDocumentType.Inspection), Is.True);
            Assert.That(ComplianceDocument.IsBlocking(ComplianceDocumentType.Psychotechnical), Is.True);
            Assert.That(ComplianceDocument.IsBlocking(ComplianceDocumentType.CascoInsurance), Is.False);
            Assert.That(ComplianceDocument.IsBlocking(ComplianceDocumentType.GreenCard), Is.False);
        });
    }
}
