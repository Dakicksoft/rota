namespace Rota.Mobile.Services;

/// <summary>Sürücünün kendi kaydı (<c>GET /driver/v1/me</c>).</summary>
/// <param name="MustChangePassword">
/// Hesap yöneticinin ürettiği geçici parolayla açıldı. Sürücü kendi parolasını kurana kadar
/// görev listesi açılmıyor; sunucu da diğer uçları reddediyor, yani ekranı atlamak işe yaramaz.
/// </param>
public sealed record DriverProfile(
    Guid Id, string PublicId, string Name, string? Phone, string Status, string StatusLabel,
    Guid? VehicleId, string? VehicleName, Guid? CurrentJobId, bool MustChangePassword = false);

/// <summary>
/// Sürücüye atanmış bir iş.
///
/// <para><see cref="NextActivities"/> sunucudan geliyor: hangi geçişlerin mümkün olduğunu
/// siparişin akışı belirliyor ve telefon o akışı bilmiyor. Buradan gelmeyen bir düğmeyi
/// göstermek, sürücüyü teslimat kapısında sunucunun reddettiği bir eylemle bırakırdı.</para>
/// </summary>
public sealed record DriverTask(
    Guid Id, string PublicId, string Status, string StatusLabel, string Type,
    DateTime? ScheduledAt, bool PodRequired, string? Notes, string? TrackingCode,
    string? PickupAddress, string? DropoffAddress, string? CustomerName, string? CustomerPhone,
    double? DropoffLongitude, double? DropoffLatitude,
    int ParcelCount, IReadOnlyList<string> NextActivities,
    double? PickupLongitude = null, double? PickupLatitude = null,
    Guid? ManifestId = null, string? ManifestPublicId = null, int? StopSequence = null)
{
    public bool HasDropoffLocation => DropoffLongitude is not null && DropoffLatitude is not null;

    public bool HasPickupLocation => PickupLongitude is not null && PickupLatitude is not null;

    public bool HasCustomerPhone => !string.IsNullOrWhiteSpace(CustomerPhone);

    /// <summary>
    /// Sipariş numarası olarak gösterilen değer: takip kodu, yoksa sistem kimliği. Konsol
    /// siparişi aynı kuralla gösteriyor; dispeç telefonda bir numara okuduğunda sürücü
    /// ekranında aynı numarayı görmeli.
    /// </summary>
    public string DisplayNumber => string.IsNullOrWhiteSpace(TrackingCode) ? PublicId : TrackingCode;

    /// <summary>Planlanan zaman — yoksa boş satır göstermek yerine tire.</summary>
    public string ScheduleLabel =>
        ScheduledAt is { } at ? at.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : "Zaman verilmedi";

    public string ParcelLabel => ParcelCount > 0 ? $"{ParcelCount} parça" : "Parça bilgisi yok";

    /// <summary>Sefer planındaki durak numarası; sefere bağlı olmayan işte madde imi gösterilir.</summary>
    public string StopLabel => StopSequence is { } sequence ? sequence.ToString() : "•";

    /// <summary>İş bir sefer planının parçası mı — sıra numarası ancak o zaman anlamlı.</summary>
    public bool IsPlanned => StopSequence is not null;
}

/// <summary>
/// Sürücünün rotasındaki tek durak (<c>GET /driver/v1/manifest</c>).
///
/// <para>Görev listesi siparişleri gösterir; burada <b>alım</b> durakları da var. Bir depodan
/// çok teslimat yapılan seferde alım durağı hiçbir siparişe bağlı değildir ve iş listesinde
/// temsil edilemez — sürücü de yükü nereden alacağını göremezdi.</para>
/// </summary>
public sealed record DriverStop(
    Guid Id, int Sequence, string StopType, string Status, string? Label,
    double? Longitude, double? Latitude, Guid? OrderId, string? OrderPublicId)
{
    public bool IsPickup => string.Equals(StopType, "pickup", StringComparison.OrdinalIgnoreCase);

    public bool HasLocation => Longitude is not null && Latitude is not null;

    /// <summary>Uğranmış durak — listede soluk gösteriliyor, kalan iş öne çıksın.</summary>
    public bool IsVisited => Status is "completed" or "skipped";

    public string KindLabel => IsPickup ? "Alım" : "Teslim";

    public string StopStatusLabel => Status switch
    {
        "pending" => "Bekliyor",
        "arrived" => "Varıldı",
        "completed" => "Tamamlandı",
        "skipped" => "Atlandı",
        _ => Status,
    };

    /// <summary>Başlık satırı: adres adı yoksa hiç değilse işin numarası görünsün.</summary>
    public string Title => Label ?? OrderPublicId ?? $"{Sequence}. durak";

    public string Subtitle => OrderPublicId is { Length: > 0 } order
        ? $"{KindLabel} · {order} · {StopStatusLabel}"
        : $"{KindLabel} · {StopStatusLabel}";

    public string SequenceLabel => Sequence.ToString();
}

/// <summary>Sürücünün güncel seferi ve sıralı durakları.</summary>
public sealed record DriverManifest(
    Guid Id, string PublicId, string Status, IReadOnlyList<DriverStop> Stops)
{
    /// <summary>Sürücünün gideceği ilk uğranmamış durak — ekranın tepesinde vurgulanıyor.</summary>
    public DriverStop? NextStop => Stops.FirstOrDefault(s => !s.IsVisited);

    public string StatusLabel => Status switch
    {
        "draft" => "Planlandı",
        "in_progress" => "Yolda",
        _ => Status,
    };
}

/// <summary>
/// Sohbetteki tek mesaj (<c>GET /driver/v1/messages</c>).
///
/// <para><see cref="Author"/> <b>metin</b>: sunucu <c>JsonStringEnumConverter</c> kullanıyor ve
/// <c>ChatAuthor</c> tele "Operations" / "Driver" / "System" olarak çıkıyor. Bir dönem burada
/// <c>int</c> yazıyordu; çözümleme sessizce patlıyor ve ekran bunu "bağlantı yok" sanıyordu —
/// sunucu cevabı vermiş olmasına rağmen.</para>
///
/// <para>Ayrım <see cref="AuthorLabel"/> üzerinden yapılmıyor: o alan Türkçe ve kullanıcıya
/// gösterilecek metin, çeviri değiştiği gün baloncuklar taraf değiştirirdi.</para>
/// </summary>
public sealed record ChatMessage(
    Guid Id, string Author, string AuthorLabel, string Body, DateTime SentAt)
{
    /// <summary>Sürücünün kendi mesajı — sağa yaslanıyor.</summary>
    public bool IsMine => string.Equals(Author, "Driver", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sistem mesajı; ortada ve soluk gösteriliyor.</summary>
    public bool IsSystem => string.Equals(Author, "System", StringComparison.OrdinalIgnoreCase);

    public string TimeLabel => SentAt.ToLocalTime().ToString("dd.MM HH:mm");
}

/// <summary>Sürücünün konuşması. Hiç mesajlaşılmadıysa <see cref="ConversationId"/> boş.</summary>
public sealed record DriverChat(
    Guid? ConversationId, bool IsClosed, int Unread, IReadOnlyList<ChatMessage> Messages);

/// <summary>Durum geçişi sonucu.</summary>
public sealed record ActivityResult(bool Success, string Status, string? Error);

/// <summary>Barkod okutma sonucu.</summary>
public sealed record ScanResult(
    string Result, string ResultLabel, string Message, int ScannedCount, int ExpectedCount);

/// <summary>Kimlik jetonu (<c>POST /login</c>).</summary>
public sealed record TokenResponse(
    string TokenType, string AccessToken, int ExpiresIn, string RefreshToken);

/// <summary>
/// Seferin yükleme planı (<c>GET /driver/v1/load-plan</c>): rampada sırayla yüklenecek adımlar
/// ve hangilerinin kasaya konduğu. Sıra sunucudan gelir; telefon yeniden sıralamaz.
/// </summary>
public sealed record DriverLoadPlan(
    Guid PlanId, string PublicId, string Name, int LoadedCount, int TotalCount,
    int? NextSequence, IReadOnlyList<DriverLoadingStep> Steps)
{
    public string ProgressLabel => LoadedCount == TotalCount
        ? $"Yükleme tamamlandı · {TotalCount} kalem"
        : $"Yüklenen {LoadedCount} / {TotalCount}";

    public double Progress => TotalCount == 0 ? 0 : (double)LoadedCount / TotalCount;

    /// <summary>Tamamlanmamış ilk adım — ekranın tepesinde gösterilir.</summary>
    public DriverLoadingStep? NextStep => Steps.FirstOrDefault(s => !s.IsLoaded);
}

/// <summary>Art arda yüklenen aynı kalemler; tek dokunuşla hepsi işaretlenir.</summary>
public sealed record DriverLoadingStep(
    int Number, string Label, int Count, string Location, int? DeliverySequence,
    int FirstSequence, int LastSequence, IReadOnlyList<Guid> ItemIds, int LoadedCount)
{
    public bool IsLoaded => LoadedCount == Count;

    public string Title => $"{Count} × {Label}";

    public string Subtitle =>
        (FirstSequence == LastSequence ? $"#{FirstSequence}" : $"#{FirstSequence}–{LastSequence}")
        + $" · {Location}"
        + (DeliverySequence is { } stop ? $" · {stop}. durak" : "")
        + (LoadedCount > 0 && !IsLoaded ? $" · {LoadedCount}/{Count} yüklendi" : "");

    public string ActionText => IsLoaded ? "Geri al" : "Yüklendi";

    public string NumberLabel => Number.ToString();
}

/// <summary>Bir işlemin sonucu — hata mesajı kullanıcıya gösterilecek metin.</summary>
public sealed record Outcome(bool Ok, string? Error = null)
{
    public static readonly Outcome Success = new(true);
    public static Outcome Fail(string error) => new(false, error);
}

/// <summary>
/// Sürücünün kendi çalışma-dinlenme durumu (<c>GET /driver/v1/hours</c>).
///
/// <para><b>Neden sürücüde:</b> takograf ya da entegrasyon yokken süreyi üreten kişi
/// sürücünün kendisi. Ne kadar kaldığını göremezse beyanı körlemesine yapar, sınırı
/// ancak aştıktan sonra öğrenir — ve ceza kendisine kesilir.</para>
///
/// <para>Sunucudaki alanların yalnızca ekranda kullanılanları alınıyor; geri kalanı
/// çözümlemede sessizce atlanıyor.</para>
/// </summary>
public sealed record DriverHours(
    int ContinuousDrivingMinutes, int ShiftDrivingMinutes, int DailyLimitMinutes,
    int WeeklyDrivingMinutes, int DutyWindowMinutes,
    bool BreakDue, bool DailyRestDue, bool CanDrive,
    int MinutesUntilBreak, int MinutesRemaining,
    int RestingMinutes, int MinutesUntilBreakEnds, string? BlockReason)
{
    /// <summary>Süreyi "4s 30dk" biçiminde yazar.</summary>
    public static string Format(int minutes) =>
        minutes >= 60 ? $"{minutes / 60}s {minutes % 60:00}dk" : $"{minutes}dk";

    /// <summary>Sürücünün molası işliyor mu.</summary>
    public bool IsResting => RestingMinutes > 0;

    /// <summary>
    /// Durum satırının başlığı — sürücünün tek bakışta okuması gereken şey.
    ///
    /// <para>Molada olan sürücüye "sürüşe devam edilemez" demek doğru ama işe yaramaz:
    /// molaya geçtikten sonra ekranda hiçbir şey değişmediği için sürücü, molasının
    /// başlamadığını sanıyordu. Başlık artık geri sayımı gösteriyor.</para>
    /// </summary>
    public string Headline => CanDrive
        ? $"{Format(MinutesRemaining)} sürebilirsiniz"
        : IsResting && BreakDue
            ? $"Molada · {Format(MinutesUntilBreakEnds)} kaldı"
            : "Sürüşe devam edilemez";

    /// <summary>Gerekçe ya da en yakın sınır.</summary>
    public string Detail => IsResting && BreakDue
        ? $"Mola {Format(RestingMinutes)} önce başladı. Süre dolunca sürüşe devam edebilirsiniz."
        : BlockReason
          ?? $"Molaya {Format(MinutesUntilBreak)} · bugün "
             + $"{Format(ShiftDrivingMinutes)} / {Format(DailyLimitMinutes)}";

    /// <summary>Kırmızı gösterilecek mi — sürücünün durması gerekiyor.</summary>
    public bool IsBlocking => !CanDrive;

    /// <summary>
    /// Amber mi kırmızı mı: mola işlerken engel kırmızı olmamalı. Kırmızı "bir şey ters
    /// gitti" demek; molada olan sürücü tam da yapması gerekeni yapıyor.
    /// </summary>
    public bool IsResolving => IsBlocking && IsResting && BreakDue;

    /// <summary>
    /// Sarı uyarı eşiği: mola dolmadan yarım saat önce. Sürücü uyarıyı ancak durabileceği
    /// bir yer varken görmeli; sınır dolduğu anda haber vermek, onu otoyol ortasında
    /// bırakırdı.
    /// </summary>
    public bool IsWarning => CanDrive && MinutesRemaining <= 30;
}

/// <summary>Sürücü akışında kullanılan aktivite kodlarının Türkçe karşılıkları.</summary>
public static class ActivityLabels
{
    /// <summary>
    /// Düğme üstünde görünecek metin. Bilinmeyen kod olduğu gibi gösteriliyor: uydurulmuş
    /// bir etiket, sürücünün yanlış düğmeye basmasına yol açardı.
    /// </summary>
    public static string For(string code) => code switch
    {
        "dispatched" => "Sevk edildi",
        "started" => "Yola çıktım",
        "completed" => "Teslim ettim",
        "canceled" => "İptal et",
        "accepted" => "Onayla",
        "preparing" => "Hazırlanıyor",
        "ready" => "Hazır",
        "picked_up" => "Müşteri teslim aldı",
        _ => code,
    };

    /// <summary>Bu geçiş işi bitiriyor mu — teslim kanıtı yalnızca burada isteniyor.</summary>
    public static bool IsCompletion(string code) => code is "completed" or "picked_up";

    public static bool IsCancellation(string code) => code is "canceled";
}
