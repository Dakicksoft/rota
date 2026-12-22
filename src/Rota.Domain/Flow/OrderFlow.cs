using System.Text.Json;

namespace Rota.Domain.Flow;

/// <summary>Bir sipariş aktivitesi (durum-makinesi düğümü).</summary>
public sealed record OrderActivity(string Code, string Status, int Sequence, IReadOnlyList<string> Next, bool Complete, bool Canceled);

/// <summary>
/// Sipariş durum akışı (Fleetbase <c>OrderConfig.flow</c> karşılığı) — <b>yapılandırılabilir durum
/// makinesi</b>. Durum sabit enum DEĞİLDİR; her sipariş tipi kendi akışını tanımlar; geçişler activity
/// graph'ıyla doğrulanır. Rota-tasarımı JSON şeması:
/// <c>{ "activities": [{ code, status, sequence, next[], complete?, canceled? }] }</c>.
/// </summary>
public sealed class OrderFlow
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly IReadOnlyList<OrderActivity> DefaultActivities =
    [
        new("created", "Oluşturuldu", 1, ["dispatched", "canceled"], false, false),
        new("dispatched", "Sevk edildi", 2, ["started", "canceled"], false, false),
        new("started", "Yola çıktı", 3, ["completed", "canceled"], false, false),
        new("completed", "Teslim edildi", 4, [], true, false),
        new("canceled", "İptal edildi", 99, [], false, true),
    ];

    /// <summary>
    /// Mağaza (storefront) sipariş akışı — Fleetbase'in storefront <c>OrderConfig</c> akışının Rota
    /// karşılığı. Teslimat öncesi hazırlık aşamalarını (kabul → hazırlanıyor → hazır) içerir; her
    /// aşamadan iptal edilebilir.
    /// </summary>
    private static readonly IReadOnlyList<OrderActivity> StorefrontActivities =
    [
        new("created", "Sipariş alındı", 1, ["accepted", "canceled"], false, false),
        new("accepted", "Onaylandı", 2, ["preparing", "canceled"], false, false),
        new("preparing", "Hazırlanıyor", 3, ["ready", "canceled"], false, false),
        new("ready", "Hazır", 4, ["dispatched", "picked_up", "canceled"], false, false),
        new("dispatched", "Kuryeye verildi", 5, ["started", "canceled"], false, false),
        new("started", "Yolda", 6, ["completed", "canceled"], false, false),
        new("picked_up", "Müşteri teslim aldı", 7, [], true, false),
        new("completed", "Teslim edildi", 8, [], true, false),
        new("canceled", "İptal edildi", 99, [], false, true),
    ];

    private readonly Dictionary<string, OrderActivity> _byCode;

    public IReadOnlyList<OrderActivity> Activities { get; }

    private OrderFlow(IReadOnlyList<OrderActivity> activities)
    {
        Activities = activities;
        _byCode = activities.ToDictionary(a => a.Code, StringComparer.OrdinalIgnoreCase);
    }

    public OrderActivity? Get(string? code) =>
        !string.IsNullOrWhiteSpace(code) && _byCode.TryGetValue(code, out var a) ? a : null;

    /// <summary><paramref name="fromCode"/> → <paramref name="toCode"/> geçişine akış izin veriyor mu?</summary>
    public bool CanTransition(string? fromCode, string toCode)
    {
        var from = Get(fromCode);
        return from is not null && Get(toCode) is not null &&
               from.Next.Any(n => string.Equals(n, toCode, StringComparison.OrdinalIgnoreCase));
    }

    public static OrderFlow Default() => new(DefaultActivities);

    /// <summary>
    /// Durum kodunun kullanıcıya gösterilecek Türkçe karşılığı.
    ///
    /// <para>Karşılıklar akış tanımlarının içinde zaten duruyor; arayüz onları
    /// kullanmayıp ham kodu bastığı için ekranda <c>dispatched</c>, <c>completed</c>
    /// gibi değerler görünüyordu. Kodun kendisini göstermek kullanıcıya hiçbir şey
    /// anlatmaz ve İngilizce bilmeyeni tamamen dışarıda bırakır.</para>
    ///
    /// <para>Önce varsayılan taşıma akışına, sonra mağaza akışına bakılır: iki akışta
    /// aynı kodun farklı karşılığı olabilir (<c>dispatched</c> taşımada "Sevk edildi",
    /// mağazada "Kuryeye verildi") ve taşıma asıl iştir. Tanınmayan kod olduğu gibi
    /// döner — uydurma bir çeviri, yanlış bir çeviridir.</para>
    /// </summary>
    /// <param name="type">
    /// Siparişin tipi. Verilirse doğru akışın sözlüğü kullanılıyor — aynı kod iki akışta
    /// başka şey anlatıyor: <c>created</c>, taşımada "Oluşturuldu" ama mağaza siparişinde
    /// "Sipariş alındı". Tip bilinmiyorsa önce taşıma akışına, sonra mağaza akışına bakılıyor.
    /// </param>
    public static string Label(string? code, string? type = null)
    {
        if (string.IsNullOrWhiteSpace(code)) return "";

        var normalized = code.Trim().ToLowerInvariant();

        var activities = IsStorefront(type)
            ? new[] { StorefrontActivities, DefaultActivities }
            : [DefaultActivities, StorefrontActivities];

        foreach (var set in activities)
            if (set.FirstOrDefault(a => a.Code == normalized)?.Status is { } status)
                return status;

        return code;
    }

    private static bool IsStorefront(string? type) =>
        string.Equals(type?.Trim(), "storefront", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sipariş tipinin Türkçe karşılığı.</summary>
    public static string TypeLabel(string? type) => type?.Trim().ToLowerInvariant() switch
    {
        // Sipariş tipi verilmediğinde CreateOrder bunu yazıyor; karşılığı olmadığı için
        // listelerde ham "transport" görünüyordu — üstelik elle açılan her siparişin
        // varsayılanı bu.
        "transport" => "Taşıma",
        "delivery" => "Teslimat",
        "pickup" => "Alım",
        "return" => "İade",
        "transfer" => "Transfer",
        "exchange" => "Değişim",
        // Ödeme akışı siparişi bu tiple açıyor; çevrilmezse müşteri kendi sipariş
        // listesinde ham "storefront" kelimesini görüyordu.
        "storefront" => "Mağaza siparişi",
        null or "" => "",
        _ => type!,
    };

    /// <summary>Mağaza siparişleri için hazırlık aşamalı akış.</summary>
    public static OrderFlow Storefront() => new(StorefrontActivities);

    /// <summary>Config'in flow JSON'unu ayrıştırır; boş/geçersizse varsayılan akışa düşer.</summary>
    public static OrderFlow Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Default();

        try
        {
            var dto = JsonSerializer.Deserialize<FlowJson>(json, JsonOpts);
            if (dto?.Activities is not { Count: > 0 })
                return Default();

            var activities = dto.Activities
                .Where(a => !string.IsNullOrWhiteSpace(a.Code))
                .Select(a => new OrderActivity(
                    a.Code!.Trim().ToLowerInvariant(),
                    string.IsNullOrWhiteSpace(a.Status) ? a.Code!.Trim() : a.Status!.Trim(),
                    a.Sequence,
                    (a.Next ?? []).Select(n => n.Trim().ToLowerInvariant()).ToList(),
                    a.Complete, a.Canceled))
                .ToList();

            return activities.Count > 0 ? new OrderFlow(activities) : Default();
        }
        catch (JsonException)
        {
            return Default();
        }
    }

    /// <summary>Varsayılan akışın JSON gösterimi (seed için).</summary>
    public static string DefaultJson() => ToJson(DefaultActivities);

    /// <summary>Mağaza akışının JSON gösterimi (storefront OrderConfig seed'i için).</summary>
    public static string StorefrontJson() => ToJson(StorefrontActivities);

    private static string ToJson(IReadOnlyList<OrderActivity> activities)
    {
        var dto = new FlowJson
        {
            Activities = activities.Select(a => new ActivityJson
            {
                Code = a.Code, Status = a.Status, Sequence = a.Sequence,
                Next = a.Next.ToList(), Complete = a.Complete, Canceled = a.Canceled,
            }).ToList(),
        };
        return JsonSerializer.Serialize(dto, JsonOpts);
    }

    private sealed class FlowJson
    {
        public List<ActivityJson>? Activities { get; set; }
    }

    private sealed class ActivityJson
    {
        public string? Code { get; set; }
        public string? Status { get; set; }
        public int Sequence { get; set; }
        public List<string>? Next { get; set; }
        public bool Complete { get; set; }
        public bool Canceled { get; set; }
    }
}
