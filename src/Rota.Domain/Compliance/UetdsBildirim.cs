using Rota.Domain.Common;

namespace Rota.Domain.Compliance;

/// <summary>Seferde görevli personel — U-ETDS her görevliyi TCKN'siyle ister.</summary>
/// <param name="Turu">1 şoför, 2 yardımcı şoför, 3 hostes/muavin.</param>
public sealed record UetdsPersonel(
    string Tckn, string Adi, string Soyadi, int Turu = 1, string? Telefon = null, string? Adres = null);

/// <summary>
/// Bir yük bildirimi satırı — U-ETDS eşya servisinde "sefer yük" kaydına karşılık gelir.
/// Gönderici ve alıcı ayrı ayrı bildirilir; ikisinden biri eksikse bildirim reddedilir.
/// </summary>
public sealed record UetdsYuk(
    string GonderenUnvan, string? GonderenVergiNo,
    int YuklemeIlKodu, string? YuklemeIlce,
    string AliciUnvan, string? AliciVergiNo,
    int BosaltmaIlKodu, string? BosaltmaIlce,
    string YukCinsi, decimal AgirlikKg,
    long TasimaBedeliKurus = 0, bool Adr = false, string? Aciklama = null);

/// <summary>
/// U-ETDS sefer bildirimi — tek bir seferin bakanlığa gönderilecek tam içeriği.
///
/// <para>Bildirim aracın hareketinden <b>önce</b> yapılmalıdır. Rota bildirimi sefer
/// başlatılırken kuyruğa alır; hareket ettikten sonra kuyruğa girmiş bildirim
/// <see cref="UetdsBildirimDurumu"/> tarafında gecikmiş olarak işaretlenir çünkü
/// geç bildirim de bildirmemek kadar cezalıdır.</para>
/// </summary>
public sealed record UetdsSefer(
    string AracPlaka,
    DateOnly HareketTarihi,
    TimeOnly HareketSaati,
    int BaslangicIlKodu,
    int BitisIlKodu,
    IReadOnlyList<UetdsPersonel> Personel,
    IReadOnlyList<UetdsYuk> Yukler,
    string? DorsePlaka = null,
    string? BaslangicIlce = null,
    string? BitisIlce = null,
    string? SeferAciklama = null,
    string? FirmaSeferNo = null)
{
    public decimal ToplamAgirlikKg => Yukler.Sum(y => y.AgirlikKg);
}

/// <summary>Bir bildirimin doğrulama sonucu; eksikler kullanıcıya tek listede gösterilir.</summary>
public sealed record UetdsDogrulama(IReadOnlyList<string> Eksikler)
{
    public bool Gecerli => Eksikler.Count == 0;

    public static UetdsDogrulama Ok { get; } = new([]);
}

/// <summary>
/// U-ETDS bildirim kurallarının tek yeri: hangi seferin bildirilmesi gerektiği ve
/// bildirimin hangi alanları taşıması gerektiği.
///
/// <para><b>Neden ayrı bir saf sınıf:</b> bildirim reddi çoğunlukla eksik veriden doğar
/// ve reddi servis çağrısından sonra öğrenmek geç olur — araç çoktan yola çıkmıştır.
/// Doğrulama burada, gönderimden bağımsız olarak çalıştırılabiliyor; sefer ekranı
/// "bildirime hazır değil" uyarısını hareket öncesinde verebiliyor.</para>
/// </summary>
public static class UetdsKurallari
{
    /// <summary>Plaka en az bu kadar karakter olmalı (ör. "34ABC01").</summary>
    private const int MinPlakaUzunlugu = 5;

    private const int MaxPlakaUzunlugu = 9;

    /// <summary>
    /// Bildirimi zorunlu kılan yetki belgeleri. Yurt içi ticari eşya taşımacılığı yapan
    /// her yetki belgesi sahibi bildirimle yükümlüdür; belge tipi listede yoksa
    /// (ör. yalnızca özel taşıma) bildirim gerekmez.
    /// </summary>
    private static readonly string[] BildirimGerektirenBelgeler =
        ["K1", "K3", "L1", "L2", "C2", "C3", "M1", "M2", "N1", "N2", "R1", "R2"];

    /// <summary>Yetki belgesi numarasına göre bildirim yükümlülüğü.</summary>
    public static bool BildirimGerekli(string? yetkiBelgesiTuru)
    {
        if (string.IsNullOrWhiteSpace(yetkiBelgesiTuru)) return false;

        var normalized = yetkiBelgesiTuru.Trim().ToUpperInvariant().Replace(" ", "");
        return BildirimGerektirenBelgeler.Any(normalized.StartsWith);
    }

    /// <summary>
    /// Bildirimi gönderime hazır hâle getirmeden önce eksikleri toplar. Liste boş
    /// dönerse bildirim yapısal olarak geçerlidir — bakanlığın iş kuralları ayrıca
    /// reddedebilir, ama en sık görülen ret sebepleri burada yakalanır.
    /// </summary>
    public static UetdsDogrulama Dogrula(UetdsSefer sefer)
    {
        var eksikler = new List<string>();

        if (!PlakaGecerli(sefer.AracPlaka))
            eksikler.Add("Araç plakası eksik ya da geçersiz.");

        if (sefer.DorsePlaka is { } dorse && !string.IsNullOrWhiteSpace(dorse) && !PlakaGecerli(dorse))
            eksikler.Add("Dorse plakası geçersiz.");

        if (TurkishProvinces.NameOf(sefer.BaslangicIlKodu) is null)
            eksikler.Add("Hareket ili çözümlenemedi; adres kaydında il bilgisi eksik olabilir.");

        if (TurkishProvinces.NameOf(sefer.BitisIlKodu) is null)
            eksikler.Add("Varış ili çözümlenemedi; adres kaydında il bilgisi eksik olabilir.");

        // Şoför bildirimi zorunlu: sefer personelsiz bildirilemez.
        var soforler = sefer.Personel.Where(p => p.Turu == 1).ToList();
        if (soforler.Count == 0) eksikler.Add("Seferde şoför tanımlı değil.");

        foreach (var personel in sefer.Personel)
        {
            if (!TurkishIdentifiers.IsValidTckn(personel.Tckn))
                eksikler.Add($"{Ad(personel)}: TC kimlik numarası eksik ya da geçersiz.");

            if (string.IsNullOrWhiteSpace(personel.Adi) || string.IsNullOrWhiteSpace(personel.Soyadi))
                eksikler.Add("Personelin adı ve soyadı ayrı ayrı gerekli.");
        }

        if (sefer.Yukler.Count == 0)
            eksikler.Add("Seferde bildirilecek yük yok.");

        for (var i = 0; i < sefer.Yukler.Count; i++)
        {
            var yuk = sefer.Yukler[i];
            var etiket = $"{i + 1}. yük";

            if (string.IsNullOrWhiteSpace(yuk.GonderenUnvan))
                eksikler.Add($"{etiket}: gönderici unvanı eksik.");

            if (string.IsNullOrWhiteSpace(yuk.AliciUnvan))
                eksikler.Add($"{etiket}: alıcı unvanı eksik.");

            if (TurkishProvinces.NameOf(yuk.YuklemeIlKodu) is null)
                eksikler.Add($"{etiket}: yükleme ili çözümlenemedi.");

            if (TurkishProvinces.NameOf(yuk.BosaltmaIlKodu) is null)
                eksikler.Add($"{etiket}: boşaltma ili çözümlenemedi.");

            if (yuk.AgirlikKg <= 0)
                eksikler.Add($"{etiket}: ağırlık bildirilmemiş.");

            if (string.IsNullOrWhiteSpace(yuk.YukCinsi))
                eksikler.Add($"{etiket}: yük cinsi eksik.");

            // Vergi/kimlik numarası zorunlu değil (bireysel gönderici olabilir), ama
            // girilmişse geçerli olmalı — hatalı numara bildirimin tamamını reddettirir.
            if (!string.IsNullOrWhiteSpace(yuk.GonderenVergiNo) && !KimlikGecerli(yuk.GonderenVergiNo))
                eksikler.Add($"{etiket}: gönderici VKN/TCKN geçersiz.");

            if (!string.IsNullOrWhiteSpace(yuk.AliciVergiNo) && !KimlikGecerli(yuk.AliciVergiNo))
                eksikler.Add($"{etiket}: alıcı VKN/TCKN geçersiz.");
        }

        return eksikler.Count == 0 ? UetdsDogrulama.Ok : new UetdsDogrulama(eksikler);
    }

    /// <summary>
    /// Bildirim hareketten önce yapılmalı. Araç yola çıkmışsa bildirim hâlâ yapılmalıdır
    /// (yapılmaması daha ağır), ama gecikmiş sayılır ve ekranda ayrı işaretlenir.
    /// </summary>
    public static bool Gecikmis(DateTime? hareketZamani, DateTime? bildirimZamani, DateTime simdi)
    {
        if (hareketZamani is not { } hareket) return false;

        var referans = bildirimZamani ?? simdi;
        return referans > hareket;
    }

    public static bool PlakaGecerli(string? plaka)
    {
        if (string.IsNullOrWhiteSpace(plaka)) return false;

        var temiz = Temizle(plaka);
        if (temiz.Length is < MinPlakaUzunlugu or > MaxPlakaUzunlugu) return false;

        // Plaka il kodu ile başlar: 01–81.
        if (!int.TryParse(temiz.AsSpan(0, 2), out var il) || il is < 1 or > 81) return false;

        return temiz.Skip(2).Any(char.IsLetter) && temiz.Skip(2).Any(char.IsDigit);
    }

    /// <summary>Plakayı servisin beklediği biçime getirir: boşluksuz, tiresiz, büyük harf.</summary>
    public static string Temizle(string plaka) =>
        new(plaka.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static bool KimlikGecerli(string value) =>
        TurkishIdentifiers.IsValidVkn(value) || TurkishIdentifiers.IsValidTckn(value);

    private static string Ad(UetdsPersonel personel) =>
        string.IsNullOrWhiteSpace(personel.Adi) ? "Personel" : $"{personel.Adi} {personel.Soyadi}".Trim();
}
