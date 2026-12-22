using Rota.Domain.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Eşleştirme motorunun karar sınırları. Buradaki asıl risk yanlış eşleşmedir: yanlış
/// faturayı kapatmak müşterinin cari hesabını bozar ve elle düzeltilir.
/// </summary>
[TestFixture]
public sealed class BankStatementMatcherTests
{
    private static readonly DateOnly Today = new(2026, 5, 20);

    private static MatchCandidate Invoice(
        string number, string party, long amount, DateOnly? due = null) =>
        new(Guid.NewGuid(), "invoice", number, party, amount, due);

    private static BankLine Line(string description, long amount, string? reference = null) =>
        new(Today, description, amount, reference);

    [Test]
    public void Belge_numarasi_aciklamada_gecerse_otomatik_eslesir()
    {
        var candidate = Invoice("FTR-2026-0042", "Anadolu Nakliyat Ltd. Şti.", 150_000);

        var suggestion = BankStatementMatcher.Suggest(
            Line("HAVALE FTR-2026-0042 ODEMESI", 150_000), [candidate]);

        Assert.That(suggestion, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(suggestion!.IsConfident, Is.True);
            Assert.That(suggestion.Candidate.DocumentNo, Is.EqualTo("FTR-2026-0042"));
            Assert.That(suggestion.Reason, Does.Contain("belge no"));
        });
    }

    [Test]
    public void Belge_numarasi_noktalama_farkina_takilmaz()
    {
        // Banka açıklamada tireleri atabilir; karşılaştırma sadeleştirilmiş metinle yapılır.
        var suggestion = BankStatementMatcher.Suggest(
            Line("EFT FTR20260042", 150_000), [Invoice("FTR-2026-0042", "Anadolu", 150_000)]);

        Assert.That(suggestion?.IsConfident, Is.True);
    }

    [Test]
    public void Yalniz_tutar_tutuyorsa_otomatik_eslesmez()
    {
        // 30 puan — eşiğin altında. Aynı tutarlı iki fatura olabilir.
        var suggestion = BankStatementMatcher.Suggest(
            Line("GELEN HAVALE", 150_000), [Invoice("FTR-1", "Anadolu", 150_000)]);

        Assert.That(suggestion, Is.Not.Null);
        Assert.That(suggestion!.IsConfident, Is.False);
    }

    [Test]
    public void Cari_adi_ve_tutar_birlikte_de_onay_ister()
    {
        // 30 + 20 = 50; hâlâ eşiğin altında, kullanıcı onaylamalı.
        var suggestion = BankStatementMatcher.Suggest(
            Line("ANADOLU LOJISTIK HAVALE", 150_000), [Invoice("FTR-1", "Anadolu Lojistik", 150_000)]);

        Assert.That(suggestion?.Score, Is.EqualTo(50));
        Assert.That(suggestion!.IsConfident, Is.False);
    }

    [Test]
    public void Unvan_eki_tek_basina_cari_adi_saymaz()
    {
        // "LOJİSTİK" yüzlerce firmada geçer; eşleşme işareti değildir.
        var suggestion = BankStatementMatcher.Suggest(
            Line("YILDIZ LOJISTIK ODEME", 150_000), [Invoice("FTR-1", "Anadolu Lojistik", 150_000)]);

        Assert.That(suggestion?.Score, Is.EqualTo(30), "yalnızca tutar puanı kalmalı");
    }

    [Test]
    public void Iki_aday_yakinsa_otomatik_eslesme_onaya_duser()
    {
        var line = Line("HAVALE FTR-2026-0042", 150_000);

        var suggestion = BankStatementMatcher.Suggest(line, [
            Invoice("FTR-2026-0042", "Anadolu", 150_000),
            Invoice("FTR-2026-0042", "Beta", 150_000),
        ]);

        Assert.That(suggestion, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(suggestion!.IsConfident, Is.False, "belirsizken muhasebeleşmemeli");
            Assert.That(suggestion.Reason, Does.Contain("onay gerekir"));
        });
    }

    [Test]
    public void Aciklamada_belge_no_olan_aday_ayni_tutarli_digerini_geride_birakir()
    {
        var withNumber = Invoice("FTR-2026-0042", "Anadolu", 150_000);
        var withoutNumber = Invoice("FTR-2026-0099", "Beta", 150_000);

        var ranked = BankStatementMatcher.Rank(
            Line("HAVALE FTR-2026-0042", 150_000), [withoutNumber, withNumber]);

        Assert.That(ranked, Has.Count.EqualTo(2));
        Assert.That(ranked[0].Candidate.DocumentNo, Is.EqualTo("FTR-2026-0042"));
        Assert.That(ranked[0].Score - ranked[1].Score,
            Is.GreaterThanOrEqualTo(BankStatementMatcher.AmbiguityMargin));
    }

    [Test]
    public void Yakin_tutar_birebir_tutardan_dusuk_puan_alir()
    {
        var exact = BankStatementMatcher.Rank(Line("ODEME", 100_000), [Invoice("A", "X", 100_000)])[0];
        var close = BankStatementMatcher.Rank(Line("ODEME", 100_500), [Invoice("A", "X", 100_000)])[0];

        Assert.That(close.Score, Is.LessThan(exact.Score));
    }

    [Test]
    public void Tolerans_disindaki_tutar_puan_almaz()
    {
        // %1'in ötesi başka bir ödemedir; "yakın" saymak yanlış eşleşme üretir.
        var ranked = BankStatementMatcher.Rank(Line("ODEME", 120_000), [Invoice("A", "X", 100_000)]);

        Assert.That(ranked, Is.Empty);
    }

    [Test]
    public void Giden_odemede_isaret_yok_sayilir()
    {
        // Ekstrede ödeme eksi yazılır; aday tutarı pozitiftir.
        var suggestion = BankStatementMatcher.Suggest(
            Line("HAKEDIS HK-2026-7 ODEMESI", -85_000), [
                new MatchCandidate(Guid.NewGuid(), "settlement", "HK-2026-7", "Beta Taşımacılık", 85_000, null)]);

        Assert.That(suggestion?.IsConfident, Is.True);
    }

    [Test]
    public void Vade_yakinligi_tek_basina_eslestirmez()
    {
        // Puanı olmayan adaya vade bonusu eklenmemeli, yoksa alakasız belge listeye girer.
        var ranked = BankStatementMatcher.Rank(
            Line("BANKA MASRAFI", 500), [Invoice("FTR-9", "Anadolu", 150_000, Today)]);

        Assert.That(ranked, Is.Empty);
    }

    [Test]
    public void Turkce_karakter_farki_eslesmeyi_bozmaz()
    {
        // Banka "ÇİĞDEM" yerine "CIGDEM" yazar; iki yazım da aynı anahtara inmeli.
        var suggestion = BankStatementMatcher.Suggest(
            Line("CIGDEM TASIMACILIK HAVALE", 150_000),
            [Invoice("FTR-1", "Çiğdem Taşımacılık", 150_000)]);

        Assert.That(suggestion?.Reason, Does.Contain("cari adı"));
    }

    [Test]
    public void Kisa_belge_numarasi_rastgele_eslesme_uretmez()
    {
        // "12" gibi kısa bir numara her açıklamada bulunur; en az 4 karakter aranır.
        var ranked = BankStatementMatcher.Rank(
            Line("DEKONT 123456 GELEN HAVALE", 99_999), [Invoice("12", "X", 150_000)]);

        Assert.That(ranked, Is.Empty);
    }

    [Test]
    public void Aday_yoksa_oneri_uretilmez()
    {
        Assert.That(BankStatementMatcher.Suggest(Line("HAVALE", 1000), []), Is.Null);
    }
}
