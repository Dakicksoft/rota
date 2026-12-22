using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>U-ETDS bildiriminin yaşam döngüsü.</summary>
public enum UetdsBildirimDurumu
{
    /// <summary>Hazırlandı, henüz kuyruğa alınmadı — eksikleri giderilebilir.</summary>
    Taslak = 0,

    /// <summary>Kuyrukta; arka plan işi sıradaki turda gönderecek.</summary>
    Kuyrukta = 1,

    /// <summary>
    /// Sefer bakanlıkta açıldı ve referans numarası alındı, ama bildirim henüz
    /// sonlandırılmadı. Bu aşamada bildirim resmen tamamlanmış sayılmaz.
    /// </summary>
    Gonderildi = 2,

    /// <summary>Bildirim sonlandırıldı — resmî yükümlülük yerine getirildi.</summary>
    Onaylandi = 3,

    /// <summary>Kalıcı hata ya da deneme hakkı bitti; elle müdahale gerekir.</summary>
    Basarisiz = 4,

    /// <summary>Sefer iptal edildi ve bildirim bakanlıkta da iptal edildi.</summary>
    IptalEdildi = 5,
}

/// <summary>
/// Bir seferin U-ETDS bildirimi.
///
/// <para><b>Neden ayrı varlık:</b> bildirim seferin bir alanı değil, kendi yaşam döngüsü
/// olan bir dış yükümlülük. Bakanlığın referans numarası, kaç kez denendiği, hangi
/// hatayla reddedildiği ve ne zaman sonlandırıldığı denetimde tek tek sorulur; bunları
/// sefer satırına sıkıştırmak izlenemez hâle getirirdi.</para>
///
/// <para>Gönderilen içerik <see cref="Payload"/> alanında dondurulur. Sefer sonradan
/// değişse bile bakanlığa <i>ne bildirildiği</i> değişmez; denetimde karşılaştırılan
/// budur.</para>
/// </summary>
public sealed class UetdsNotification : BaseAuditableEntity, ICompanyScoped
{
    /// <summary>Geçici hatada kaç kez denenir. Bildirim gecikmemeli, ama servis de kısa süreli düşer.</summary>
    public const int MaxAttempts = 6;

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid ManifestId { get; private set; }

    public UetdsBildirimDurumu Status { get; private set; } = UetdsBildirimDurumu.Taslak;

    /// <summary>Bakanlığın verdiği sefer referans numarası — iptal ve sonlandırma bununla yapılır.</summary>
    public long? SeferReferansNo { get; private set; }

    /// <summary>Bakanlığın verdiği takip numarası; müşteriye bildirilebilir.</summary>
    public string? TakipNo { get; private set; }

    /// <summary>Gönderilen bildirimin dondurulmuş içeriği (JSON).</summary>
    public string? Payload { get; private set; }

    public int Attempts { get; private set; }
    public DateTime? NextAttemptAt { get; private set; }
    public string? Error { get; private set; }

    /// <summary>Gönderim öncesi yakalanan eksikler (satır başına bir madde).</summary>
    public string? ValidationErrors { get; private set; }

    public DateTime? SentAt { get; private set; }
    public DateTime? ConfirmedAt { get; private set; }
    public DateTime? CancelledAt { get; private set; }
    public string? CancelReason { get; private set; }

    /// <summary>
    /// Aracın planlanan hareket zamanı. Bildirimin gecikip gecikmediği buna göre ölçülür;
    /// sefer sonradan değişse bile bildirimin ölçüldüğü an sabit kalsın diye kopyalanır.
    /// </summary>
    public DateTime? DepartureAt { get; private set; }

    // ── Liste ekranı için kopyalanan alanlar ────────────────────────────────
    // Sefer/araç/sürücü kayıtlarına gitmeden liste çizilebilsin diye tutuluyor;
    // bildirim dondurulmuş bir belge olduğu için bu kopyalar eskimez, tam tersine
    // bildirim anındaki gerçeği saklar.

    public string? PlateNumber { get; private set; }
    public string? TrailerPlate { get; private set; }
    public string? DriverName { get; private set; }
    public int LoadCount { get; private set; }
    public decimal TotalWeightKg { get; private set; }

    private UetdsNotification() { }

    public static UetdsNotification Create(Guid manifestId, DateTime? departureAt)
    {
        if (manifestId == Guid.Empty)
            throw new ArgumentException("Sefer kimliği zorunlu.", nameof(manifestId));

        return new UetdsNotification
        {
            PublicId = PublicIdGenerator.New("uetds"),
            ManifestId = manifestId,
            DepartureAt = departureAt,
        };
    }

    /// <summary>Bildirim içeriğini tazeler. Yalnızca henüz gönderilmemiş bildirimde geçerlidir.</summary>
    public void Prepare(
        string payload, string? plate, string? trailerPlate, string? driverName,
        int loadCount, decimal totalWeightKg, DateTime? departureAt, IReadOnlyList<string> validationErrors)
    {
        if (Status is UetdsBildirimDurumu.Gonderildi or UetdsBildirimDurumu.Onaylandi)
            throw new InvalidOperationException(
                "Bakanlığa gönderilmiş bildirimin içeriği değiştirilemez; iptal edip yeniden bildirin.");

        Payload = payload;
        PlateNumber = plate;
        TrailerPlate = trailerPlate;
        DriverName = driverName;
        LoadCount = loadCount;
        TotalWeightKg = totalWeightKg;
        DepartureAt = departureAt;
        ValidationErrors = validationErrors.Count == 0 ? null : string.Join('\n', validationErrors);
    }

    /// <summary>Kuyruğa alır. Eksiği olan bildirim kuyruğa girmez — gönderim boşuna denenir.</summary>
    public void Queue(DateTime utcNow)
    {
        if (ValidationErrors is not null)
            throw new InvalidOperationException("Eksikleri giderilmemiş bildirim kuyruğa alınamaz.");

        if (Status is UetdsBildirimDurumu.Onaylandi)
            throw new InvalidOperationException("Bildirim zaten onaylanmış.");

        Status = UetdsBildirimDurumu.Kuyrukta;
        NextAttemptAt = utcNow;
        Error = null;
    }

    /// <summary>Sefer bakanlıkta açıldı; referans numarası alındı.</summary>
    public void MarkSent(long seferReferansNo, string? takipNo, DateTime utcNow)
    {
        Attempts++;
        Status = UetdsBildirimDurumu.Gonderildi;
        SeferReferansNo = seferReferansNo;
        TakipNo = takipNo;
        SentAt = utcNow;
        NextAttemptAt = utcNow; // Sonlandırma aynı kuyruğun bir sonraki turunda yapılır.
        Error = null;
    }

    /// <summary>Bildirim sonlandırıldı — resmî yükümlülük tamamlandı.</summary>
    public void MarkConfirmed(DateTime utcNow)
    {
        Status = UetdsBildirimDurumu.Onaylandi;
        ConfirmedAt = utcNow;
        NextAttemptAt = null;
        Error = null;
    }

    /// <summary>
    /// Başarısız denemeyi işler. Kalıcı hatada (eksik/yanlış veri, yetkisiz kullanıcı)
    /// yeniden denemek anlamsızdır; geçici hatada üstel gecikmeyle kuyruğa döner.
    /// </summary>
    public void MarkFailed(string error, DateTime utcNow, bool permanent = false)
    {
        Attempts++;
        Error = Truncate(error, 1000);

        if (permanent || Attempts >= MaxAttempts)
        {
            Status = UetdsBildirimDurumu.Basarisiz;
            NextAttemptAt = null;
            return;
        }

        // Gönderilmiş bildirim başarısız denemede kuyrukta kalır: sefer açılmış ama
        // sonlandırılmamış bir bildirim, hiç açılmamış bildirimden daha acildir.
        if (Status != UetdsBildirimDurumu.Gonderildi) Status = UetdsBildirimDurumu.Kuyrukta;

        NextAttemptAt = utcNow + BackoffFor(Attempts);
    }

    /// <summary>Elle yeniden deneme: başarısız bildirimi kuyruğa geri alır.</summary>
    public void Requeue(DateTime utcNow)
    {
        if (Status == UetdsBildirimDurumu.Onaylandi)
            throw new InvalidOperationException("Onaylanmış bildirim yeniden gönderilemez.");

        Status = SeferReferansNo is null ? UetdsBildirimDurumu.Kuyrukta : UetdsBildirimDurumu.Gonderildi;
        Attempts = 0;
        NextAttemptAt = utcNow;
        Error = null;
    }

    public void MarkCancelled(string? reason, DateTime utcNow)
    {
        Status = UetdsBildirimDurumu.IptalEdildi;
        CancelReason = Truncate(reason, 512);
        CancelledAt = utcNow;
        NextAttemptAt = null;
    }

    /// <summary>Bildirim aracın hareketinden sonra mı tamamlandı (ya da hâlâ tamamlanmadı).</summary>
    public bool IsLate(DateTime utcNow) =>
        DepartureAt is { } departure
        && (ConfirmedAt ?? SentAt ?? utcNow) > departure;

    /// <summary>Denenecek gecikme: 1 dk, 5 dk, 15 dk, 1 sa, 3 sa, 6 sa.</summary>
    private static TimeSpan BackoffFor(int attempt) => attempt switch
    {
        1 => TimeSpan.FromMinutes(1),
        2 => TimeSpan.FromMinutes(5),
        3 => TimeSpan.FromMinutes(15),
        4 => TimeSpan.FromHours(1),
        5 => TimeSpan.FromHours(3),
        _ => TimeSpan.FromHours(6),
    };

    private static string? Truncate(string? value, int max) =>
        value is null ? null : value.Length <= max ? value : value[..max];

    public static string Label(UetdsBildirimDurumu status) => status switch
    {
        UetdsBildirimDurumu.Taslak => "Taslak",
        UetdsBildirimDurumu.Kuyrukta => "Kuyrukta",
        UetdsBildirimDurumu.Gonderildi => "Gönderildi",
        UetdsBildirimDurumu.Onaylandi => "Onaylandı",
        UetdsBildirimDurumu.Basarisiz => "Başarısız",
        UetdsBildirimDurumu.IptalEdildi => "İptal edildi",
        _ => status.ToString(),
    };
}
