using Rota.Application.Common.Reporting;

namespace Rota.Application.Common.Interfaces;

/// <summary>
/// Anlamsal katalog — hangi veri kümesinin hangi boyut ve ölçüleri var.
///
/// <para>Bu katalog aynı anda üç işi görür: modele "neyi sorabilirsin" listesini verir,
/// gelen tarifi doğrular ve UI'da alan seçicisini besler. Üçü tek kaynaktan beslendiği için
/// modele tanıtılan bir alanın çalıştırılamaması ya da UI'da olmayan bir alanın modele
/// sızması mümkün değil.</para>
/// </summary>
public interface IReportCatalog
{
    /// <summary>Tüm veri kümeleri (izin süzgeci uygulanmaz).</summary>
    IReadOnlyList<ReportDatasetInfo> All { get; }

    /// <summary>Kullanıcının izinlerine göre erişilebilen kümeler.</summary>
    IReadOnlyList<ReportDatasetInfo> AvailableFor(IEnumerable<string> permissions);

    /// <summary>Kümeyi anahtarıyla bulur (izin kontrolü yapmaz).</summary>
    ReportDatasetInfo? Find(string key);
}

/// <summary>
/// Rapor motoru — doğrulanmış tarifi çalıştırır.
///
/// <para><b>Yetkilendirme burada zorlanır:</b> kümenin izni yoksa sorgu hiç kurulmaz.
/// Kiracı ayrımı EF global query filter'dan gelir; motor ham SQL kullanmaz, bu yüzden
/// filtreyi atlaması mümkün değildir.</para>
/// </summary>
public interface IReportEngine
{
    Task<ReportResult> RunAsync(ReportSpec spec, CancellationToken cancellationToken = default);
}

/// <summary>Doğal dil sorusunu tarife çeviren planlayıcı.</summary>
/// <param name="Success">Tarif üretilebildi mi?</param>
/// <param name="Spec">Üretilen tarif.</param>
/// <param name="Explanation">Modelin ne anladığının bir cümlelik özeti — kullanıcı doğrulasın diye.</param>
/// <param name="Clarification">Soru anlaşılmadıysa kullanıcıya sorulacak netleştirme.</param>
public sealed record ReportPlan(
    bool Success,
    ReportSpec? Spec = null,
    string? Explanation = null,
    string? Clarification = null,
    string? Model = null,
    int InputTokens = 0,
    int OutputTokens = 0,
    string? ErrorMessage = null)
{
    public static ReportPlan Failure(string message) => new(false, ErrorMessage: message);

    /// <summary>Model soruyu anlamadı; kullanıcıdan netleştirme istiyor.</summary>
    public static ReportPlan NeedsClarification(string question) =>
        new(false, Clarification: question);
}

/// <summary>
/// Doğal dil sorusunu rapor tarifine çevirir.
///
/// <para>Model yalnızca <b>tarif</b> üretir; veriyi görmez ve sorguyu kendisi çalıştırmaz.
/// Böylece yanlış bir tarif en fazla boş ya da alakasız bir tablo döndürür — kiracı verisi
/// sızdıramaz, kayıt değiştiremez.</para>
/// </summary>
public interface IReportPlanner
{
    Task<ReportPlan> PlanAsync(
        string question, IReadOnlyList<ReportDatasetInfo> available, CancellationToken cancellationToken = default);

    /// <summary>Sonucu bir paragraf Türkçe yoruma çevirir. Model yoksa sayısal özet döner.</summary>
    Task<string> NarrateAsync(
        string question, ReportResult result, CancellationToken cancellationToken = default);
}

/// <summary>
/// Tur içinde çalışan raporun sonucunu taşıyan tampon.
///
/// <para><b>Neden var:</b> asistan paneli de rapor sorabiliyor ve sonucu tablo/grafik olarak
/// göstermesi gerekiyor. Yetenekler modele düz metin döndürdüğü için yapılandırılmış sonuç
/// o yoldan geri gelmiyor. Tampon istek kapsamında (scoped) yaşıyor: yeteneği çalıştıran da
/// sonucu okuyan da aynı isteğin içinde.</para>
/// </summary>
public interface IReportResultBuffer
{
    ReportResult? Latest { get; }

    /// <summary>Son çalışan raporun tarifi (JSON) — "tam ekranda aç" bunu kullanır.</summary>
    string? LatestSpecJson { get; }

    void Set(ReportSpec spec, ReportResult result);
}
