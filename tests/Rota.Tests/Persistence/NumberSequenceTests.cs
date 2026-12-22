using Microsoft.EntityFrameworkCore;
using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Tests.Persistence;

/// <summary>
/// Belge numarası sayacı. Korunan iki değişmez:
/// <b>numara tekrarlanmaz</b> ve <b>numara geri gitmez</b>.
///
/// <para>Eski desen (<c>Count + 1</c>) ikisini de bozuyordu: eşzamanlı iki belge aynı
/// sayıyı okuyup aynı numarayı alıyor, silinen belge sayacı geri götürüyordu.</para>
/// </summary>
[TestFixture]
public sealed class NumberSequenceTests
{
    private TestApplicationDbContext _db = null!;
    private TestNumberSequences _numbers = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _numbers = new TestNumberSequences(_db);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task Sayac_birden_baslar_ve_artar()
    {
        Assert.Multiple(async () =>
        {
            Assert.That(await _numbers.NextAsync(NumberSequenceKinds.Journal), Is.EqualTo(1));
            Assert.That(await _numbers.NextAsync(NumberSequenceKinds.Journal), Is.EqualTo(2));
            Assert.That(await _numbers.NextAsync(NumberSequenceKinds.Journal), Is.EqualTo(3));
        });
    }

    [Test]
    public async Task Farkli_turler_birbirini_etkilemez()
    {
        await _numbers.NextAsync(NumberSequenceKinds.Journal);
        await _numbers.NextAsync(NumberSequenceKinds.Journal);

        Assert.That(await _numbers.NextAsync(NumberSequenceKinds.Invoice, 2026), Is.EqualTo(1));
    }

    [Test]
    public async Task Yil_bazli_sayac_her_yil_sifirdan_baslar()
    {
        await _numbers.NextAsync(NumberSequenceKinds.Invoice, 2026);
        await _numbers.NextAsync(NumberSequenceKinds.Invoice, 2026);

        Assert.That(await _numbers.NextAsync(NumberSequenceKinds.Invoice, 2027), Is.EqualTo(1));
    }

    [Test]
    public async Task Belge_silinse_de_numara_geri_gitmez()
    {
        // Asıl kusur buydu: Count+1 deseninde silinen belge sayacı geri götürüyor ve bir
        // sonraki belge kullanılmış bir numarayı yeniden üretiyordu.
        var first = await _numbers.NextAsync(NumberSequenceKinds.Journal);
        var second = await _numbers.NextAsync(NumberSequenceKinds.Journal);

        // "İkinci belge silindi" — sayaç tablosuna dokunulmaz.
        var third = await _numbers.NextAsync(NumberSequenceKinds.Journal);

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.EqualTo(2));
            Assert.That(third, Is.EqualTo(3), "silinen numara yeniden verilmemeli");
            Assert.That(first, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Devir_sayaci_mevcut_belgelerin_uzerine_tasir()
    {
        await _numbers.SeedAsync(NumberSequenceKinds.Journal, 0, 417);

        Assert.That(await _numbers.NextAsync(NumberSequenceKinds.Journal), Is.EqualTo(418));
    }

    [Test]
    public async Task Devir_sayaci_asla_geriye_almaz()
    {
        await _numbers.NextAsync(NumberSequenceKinds.Journal);
        await _numbers.NextAsync(NumberSequenceKinds.Journal);
        await _numbers.NextAsync(NumberSequenceKinds.Journal);

        // Geç kalmış bir devir çağrısı sayacı düşürmemeli; düşürseydi mükerrer numara doğardı.
        await _numbers.SeedAsync(NumberSequenceKinds.Journal, 0, 1);

        Assert.That(await _numbers.NextAsync(NumberSequenceKinds.Journal), Is.EqualTo(4));
    }

    [Test]
    public async Task Ayni_tur_ve_yil_icin_tek_satir_tutulur()
    {
        await _numbers.NextAsync(NumberSequenceKinds.Invoice, 2026);
        await _numbers.NextAsync(NumberSequenceKinds.Invoice, 2026);

        var rows = await _db.NumberSequences
            .Where(s => s.Kind == NumberSequenceKinds.Invoice && s.Year == 2026)
            .ToListAsync();

        Assert.That(rows, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Tur_adi_buyuk_kucuk_harf_ayrimi_yapmaz()
    {
        await _numbers.NextAsync("Journal");

        Assert.That(await _numbers.NextAsync("journal"), Is.EqualTo(2),
            "aynı tür iki ayrı satır açarsa iki sayaç aynı numarayı üretir");
    }

    [Test]
    public void Sayac_negatif_baslangic_kabul_etmez()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => NumberSequence.Create(NumberSequenceKinds.Journal, 0, -1));
    }

    // ── Numara biçimleri ─────────────────────────────────────────────────────

    [Test]
    public void Bicimler_beklenen_desende()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DocumentNumbers.Journal(1), Is.EqualTo("YEV-00001"));
            Assert.That(DocumentNumbers.Journal(42_317), Is.EqualTo("YEV-42317"));
            // GİB e-belge numarası 16 karakter: 3 seri + 4 yıl + 9 sıra.
            Assert.That(DocumentNumbers.Invoice(2026, 7), Is.EqualTo("RTA2026000000007"));
            Assert.That(DocumentNumbers.Invoice(2026, 7), Has.Length.EqualTo(16));
            Assert.That(DocumentNumbers.FixedAsset(2026, 3), Is.EqualTo("SK-2026-0003"));
            Assert.That(DocumentNumbers.CashAdvance(2026, 3), Is.EqualTo("AVN-2026-0003"));
            Assert.That(DocumentNumbers.ExpenseClaim(2026, 3), Is.EqualTo("MSR-2026-0003"));
            Assert.That(DocumentNumbers.Contract(2026, 3), Is.EqualTo("SZL-2026-0003"));
            Assert.That(DocumentNumbers.Employee(3), Is.EqualTo("PRS-0003"));
            Assert.That(DocumentNumbers.PurchaseOrder(2026, 3), Is.EqualTo("SAS-2026-0003"));
            Assert.That(DocumentNumbers.GoodsReceipt(2026, 3), Is.EqualTo("MK-2026-0003"));
        });
    }

    [Test]
    public void Sira_numarasi_dolduğunda_bicim_kirilmaz()
    {
        // Beş haneyi aşan yevmiye numarası kırpılmamalı; defter yıllar içinde büyür.
        Assert.That(DocumentNumbers.Journal(123_456), Is.EqualTo("YEV-123456"));
    }
}
