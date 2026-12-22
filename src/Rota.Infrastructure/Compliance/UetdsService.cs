using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Common;
using Rota.Domain.Compliance;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Compliance;

/// <summary>U-ETDS servis ayarları (<c>Uetds</c> yapılandırma bölümü).</summary>
public sealed class UetdsSettings
{
    public const string Key = "Uetds";

    /// <summary>KDGM eşya servisinin adresi (e-Devlet G2G ucu).</summary>
    public string ServiceUrl { get; set; } = "";

    /// <summary>U-ETDS kullanıcı adı — yetki belgesi bazında verilir.</summary>
    public string? Username { get; set; }

    public string? Password { get; set; }

    /// <summary>Firmanın yetki belgesi türü (K1, C2, L2…). Bildirim yükümlülüğü buna bakılarak belirlenir.</summary>
    public string? YetkiBelgesiTuru { get; set; }

    /// <summary>Test ortamı — bakanlığın deneme uçlarına gider.</summary>
    public bool Sandbox { get; set; } = true;

    /// <summary>
    /// Kapalıyken bildirim hazırlanır, doğrulanır ve kaydedilir ama dışarı istek gitmez.
    /// Geliştirme varsayılanı: canlı hesap olmadan bakanlığa sahte sefer açılmasın.
    /// </summary>
    public bool Enabled { get; set; }
}

/// <summary>
/// U-ETDS eşya bildirimi.
///
/// <para><b>Durum:</b> bildirim içeriğinin kurulması, doğrulanması, kuyruk ve yeniden deneme
/// yönetimi tamdır ve testlidir. Bakanlık servisine yapılan SOAP çağrısı yapısaldır —
/// canlı U-ETDS hesabı olmadan uçtan uca doğrulanmadı. <c>Enabled=false</c> iken (geliştirme
/// varsayılanı) dışarı istek gitmez; bildirim doğrulanıp kuyrukta bekletilir.</para>
///
/// <para>Bildirim iki adımdır: önce <c>seferEkle</c> ile bakanlıkta sefer açılır ve referans
/// numarası alınır, sonra <c>seferBildirimSonlandir</c> ile bildirim resmîleşir. Araya
/// giren hata ilk adımı boşa çıkarmasın diye ikinci adım aynı kuyruğun sonraki turunda
/// yapılıyor ve referans numarası kayıtta saklanıyor.</para>
/// </summary>
public sealed class UetdsService(
    IApplicationDbContext db,
    HttpClient httpClient,
    IOptions<UetdsSettings> options,
    IDateTime dateTime,
    ILogger<UetdsService> logger) : IUetdsService
{
    private readonly UetdsSettings _settings = options.Value;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public async Task<(UetdsSefer? Sefer, UetdsDogrulama Dogrulama)> PrepareAsync(
        Guid manifestId, CancellationToken ct = default)
    {
        var sefer = await BuildAsync(manifestId, ct);

        return sefer is null
            ? (null, new UetdsDogrulama(["Sefer bulunamadı."]))
            : (sefer, UetdsKurallari.Dogrula(sefer));
    }

    public async Task<UetdsResult> QueueAsync(Guid manifestId, CancellationToken ct = default)
    {
        var manifest = await db.Manifests.FirstOrDefaultAsync(m => m.Id == manifestId, ct);
        if (manifest is null) return UetdsResult.Fail("Sefer bulunamadı.");

        var (sefer, dogrulama) = await PrepareAsync(manifestId, ct);
        if (sefer is null) return UetdsResult.Fail("Sefer bildirimi kurulamadı.");

        var notification = await db.UetdsNotifications
            .FirstOrDefaultAsync(n => n.ManifestId == manifestId, ct);

        if (notification is null)
        {
            notification = UetdsNotification.Create(manifestId, manifest.ScheduledDate);
            notification.CompanyId = manifest.CompanyId;
            db.UetdsNotifications.Add(notification);
        }
        else if (notification.Status is UetdsBildirimDurumu.Gonderildi or UetdsBildirimDurumu.Onaylandi)
        {
            // Bakanlıkta açılmış bildirimin içeriği değiştirilmez; değişiklik iptal + yeniden
            // bildirim gerektirir, bunu kullanıcı bilinçli yapmalı.
            return UetdsResult.Fail("Bildirim bakanlığa gönderilmiş; değiştirmek için önce iptal edin.");
        }

        var soforAdi = sefer.Personel.FirstOrDefault(p => p.Turu == 1) is { } sofor
            ? $"{sofor.Adi} {sofor.Soyadi}".Trim()
            : null;

        notification.Prepare(
            JsonSerializer.Serialize(sefer, Json),
            sefer.AracPlaka, sefer.DorsePlaka, soforAdi,
            sefer.Yukler.Count, sefer.ToplamAgirlikKg, manifest.ScheduledDate,
            dogrulama.Eksikler);

        if (!dogrulama.Gecerli)
        {
            await db.SaveChangesAsync(ct);
            return UetdsResult.Incomplete(dogrulama.Eksikler);
        }

        notification.Queue(dateTime.Now);
        await db.SaveChangesAsync(ct);
        return UetdsResult.Ok;
    }

    public async Task<UetdsRunResult> ProcessDueAsync(int limit = 50, CancellationToken ct = default)
    {
        var now = dateTime.Now;

        var due = await db.UetdsNotifications
            .Where(n => (n.Status == UetdsBildirimDurumu.Kuyrukta
                         || n.Status == UetdsBildirimDurumu.Gonderildi)
                        && n.Attempts < UetdsNotification.MaxAttempts
                        && n.NextAttemptAt != null && n.NextAttemptAt <= now)
            .OrderBy(n => n.NextAttemptAt)
            .Take(Math.Clamp(limit, 1, 200))
            .ToListAsync(ct);

        if (due.Count == 0) return UetdsRunResult.None;

        int sent = 0, confirmed = 0, failed = 0;

        foreach (var notification in due)
        {
            try
            {
                if (notification.SeferReferansNo is null)
                {
                    if (await OpenTripAsync(notification, ct)) sent++;
                    else failed++;
                }
                else
                {
                    if (await FinalizeAsync(notification, ct)) confirmed++;
                    else failed++;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                notification.MarkFailed("U-ETDS servisine ulaşılamadı.", now);
                failed++;
                logger.LogWarning(ex, "U-ETDS çağrısı başarısız: {PublicId}", notification.PublicId);
            }
        }

        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "U-ETDS turu: {Sent} sefer açıldı, {Confirmed} bildirim sonlandırıldı, {Failed} başarısız",
            sent, confirmed, failed);

        return new UetdsRunResult(due.Count, sent, confirmed, failed);
    }

    public async Task<UetdsResult> RequeueAsync(Guid notificationId, CancellationToken ct = default)
    {
        var notification = await db.UetdsNotifications
            .FirstOrDefaultAsync(n => n.Id == notificationId, ct);

        if (notification is null) return UetdsResult.Fail("Bildirim bulunamadı.");

        try { notification.Requeue(dateTime.Now); }
        catch (InvalidOperationException ex) { return UetdsResult.Fail(ex.Message); }

        await db.SaveChangesAsync(ct);
        return UetdsResult.Ok;
    }

    public async Task<UetdsResult> CancelAsync(
        Guid manifestId, string? reason = null, CancellationToken ct = default)
    {
        var notification = await db.UetdsNotifications
            .FirstOrDefaultAsync(n => n.ManifestId == manifestId, ct);

        if (notification is null) return UetdsResult.Fail("Bildirim bulunamadı.");

        if (notification.Status == UetdsBildirimDurumu.IptalEdildi) return UetdsResult.Ok;

        // Bakanlıkta açılmamış bildirimin iptali yereldir; açılmışsa servise de gitmeli,
        // yoksa bakanlıkta yapılmamış bir sefer açık kalır.
        if (notification.SeferReferansNo is { } referans && Live)
        {
            var response = await CallAsync("seferIptal", new Dictionary<string, string?>
            {
                ["uetdsSeferReferansNo"] = referans.ToString(),
                ["iptalAciklamasi"] = reason ?? "Sefer iptal edildi.",
            }, ct);

            if (!response.Success)
                return UetdsResult.Fail($"Bakanlıkta iptal edilemedi: {response.Message}");
        }

        notification.MarkCancelled(reason, dateTime.Now);
        await db.SaveChangesAsync(ct);
        return UetdsResult.Ok;
    }

    public async Task<UetdsNotification?> GetAsync(Guid manifestId, CancellationToken ct = default) =>
        await db.UetdsNotifications.AsNoTracking()
            .FirstOrDefaultAsync(n => n.ManifestId == manifestId, ct);

    // ── Bakanlık çağrıları ──────────────────────────────────────────────────

    private bool Live => _settings.Enabled && !string.IsNullOrWhiteSpace(_settings.ServiceUrl);

    private async Task<bool> OpenTripAsync(UetdsNotification notification, CancellationToken ct)
    {
        var now = dateTime.Now;

        if (!Live)
        {
            // Gönderim kapalı: bildirim kuyrukta bekler. Sahte bir referans numarası
            // üretip "gönderildi" demek, canlıya geçişte bildirilmemiş seferlerin
            // bildirilmiş görünmesi demektir — en tehlikeli sessiz hata bu olurdu.
            notification.MarkFailed(
                "U-ETDS gönderimi kapalı (Uetds:Enabled). Bildirim kuyrukta bekliyor.", now);

            return false;
        }

        var sefer = JsonSerializer.Deserialize<UetdsSefer>(notification.Payload ?? "", Json);
        if (sefer is null)
        {
            notification.MarkFailed("Bildirim içeriği okunamadı.", now, permanent: true);
            return false;
        }

        var response = await CallAsync("seferEkle", SeferAlanlari(sefer), ct);

        if (!response.Success)
        {
            notification.MarkFailed(response.Message, now, response.Permanent);
            return false;
        }

        if (response.ReferenceNumber is not { } referans)
        {
            notification.MarkFailed("Bakanlık referans numarası döndürmedi.", now);
            return false;
        }

        notification.MarkSent(referans, response.TrackingNumber, now);
        return true;
    }

    private async Task<bool> FinalizeAsync(UetdsNotification notification, CancellationToken ct)
    {
        var now = dateTime.Now;

        if (!Live)
        {
            notification.MarkFailed("U-ETDS gönderimi kapalı; bildirim sonlandırılamadı.", now);
            return false;
        }

        var response = await CallAsync("seferBildirimSonlandir", new Dictionary<string, string?>
        {
            ["uetdsSeferReferansNo"] = notification.SeferReferansNo?.ToString(),
        }, ct);

        if (!response.Success)
        {
            notification.MarkFailed(response.Message, now, response.Permanent);
            return false;
        }

        notification.MarkConfirmed(now);
        return true;
    }

    private static Dictionary<string, string?> SeferAlanlari(UetdsSefer sefer) => new()
    {
        ["aracPlaka"] = sefer.AracPlaka,
        ["dorsePlaka"] = sefer.DorsePlaka,
        ["hareketTarihi"] = sefer.HareketTarihi.ToString("yyyy-MM-dd"),
        ["hareketSaati"] = sefer.HareketSaati.ToString("HH:mm"),
        ["baslangicIlKodu"] = sefer.BaslangicIlKodu.ToString(),
        ["baslangicIlceAdi"] = sefer.BaslangicIlce,
        ["bitisIlKodu"] = sefer.BitisIlKodu.ToString(),
        ["bitisIlceAdi"] = sefer.BitisIlce,
        ["seferAciklama"] = sefer.SeferAciklama,
        ["firmaSeferNo"] = sefer.FirmaSeferNo,
    };

    private sealed record UetdsResponse(
        bool Success, string Message, bool Permanent = false,
        long? ReferenceNumber = null, string? TrackingNumber = null);

    /// <summary>
    /// Bakanlık servisine tek bir işlem gönderir. Servis SOAP konuşuyor; zarf burada
    /// kuruluyor, kimlik bilgileri her istekte gövdede gidiyor (servis oturum tutmuyor).
    /// </summary>
    private async Task<UetdsResponse> CallAsync(
        string operation, Dictionary<string, string?> fields, CancellationToken ct)
    {
        var body = string.Concat(fields
            .Where(f => !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => $"<{f.Key}>{System.Security.SecurityElement.Escape(f.Value)}</{f.Key}>"));

        var envelope =
            """<?xml version="1.0" encoding="utf-8"?>"""
            + """<soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/" """
            + """xmlns:ws="http://uetds.udhb.gov.tr/"><soapenv:Body>"""
            + $"<ws:{operation}>"
            + $"<kullaniciAdi>{System.Security.SecurityElement.Escape(_settings.Username ?? "")}</kullaniciAdi>"
            + $"<sifre>{System.Security.SecurityElement.Escape(_settings.Password ?? "")}</sifre>"
            + body
            + $"</ws:{operation}>"
            + "</soapenv:Body></soapenv:Envelope>";

        using var request = new HttpRequestMessage(HttpMethod.Post, _settings.ServiceUrl)
        {
            Content = new StringContent(envelope, System.Text.Encoding.UTF8, "text/xml"),
        };

        request.Headers.TryAddWithoutValidation("SOAPAction", operation);

        using var response = await httpClient.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            // 4xx kimlik/veri hatasıdır, yeniden denemek boşuna; 5xx geçicidir.
            var permanent = (int)response.StatusCode is >= 400 and < 500;
            return new UetdsResponse(false, $"Servis hatası ({(int)response.StatusCode}).", permanent);
        }

        return ParseResponse(text);
    }

    /// <summary>
    /// Servis yanıtını çözer. U-ETDS her yanıtta <c>sonucKodu</c> döndürür; 0 başarıdır,
    /// diğer kodlar <c>sonucMesaji</c> ile birlikte gelir. HTTP 200 dönmesi işlemin
    /// başarılı olduğu anlamına gelmez — en sık atlanan nokta budur.
    /// </summary>
    private static UetdsResponse ParseResponse(string xml)
    {
        var code = Extract(xml, "sonucKodu");
        var message = Extract(xml, "sonucMesaji") ?? "Bilinmeyen yanıt.";

        if (code != "0")
            return new UetdsResponse(false, $"[{code}] {message}", Permanent: code is not null);

        var reference = long.TryParse(Extract(xml, "uetdsSeferReferansNo"), out var value) ? value : (long?)null;

        return new UetdsResponse(true, message, ReferenceNumber: reference,
            TrackingNumber: Extract(xml, "takipNo"));
    }

    private static string? Extract(string xml, string tag)
    {
        var open = xml.IndexOf($"<{tag}>", StringComparison.OrdinalIgnoreCase);
        if (open < 0) return null;

        var start = open + tag.Length + 2;
        var close = xml.IndexOf($"</{tag}>", start, StringComparison.OrdinalIgnoreCase);

        return close < 0 ? null : xml[start..close].Trim();
    }

    // ── Bildirim içeriğinin kurulması ───────────────────────────────────────

    /// <summary>
    /// Seferin bildirim içeriğini Rota kayıtlarından toplar. Eksik alan burada
    /// uydurulmaz — doğrulama eksikleri göstersin ki kullanıcı kaynaktaki veriyi
    /// düzeltsin; uydurulan veri bakanlığa yanlış bildirim olarak gider.
    /// </summary>
    private async Task<UetdsSefer?> BuildAsync(Guid manifestId, CancellationToken ct)
    {
        var manifest = await db.Manifests.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == manifestId, ct);

        if (manifest is null) return null;

        var vehicle = manifest.VehicleId is { } vehicleId
            ? await db.Vehicles.AsNoTracking()
                .Where(v => v.Id == vehicleId)
                .Select(v => new { v.PlateNumber, v.Name })
                .FirstOrDefaultAsync(ct)
            : null;

        var driver = manifest.DriverId is { } driverId
            ? await db.Drivers.AsNoTracking()
                .Where(d => d.Id == driverId)
                .Select(d => new { d.Name, d.NationalId, d.Phone })
                .FirstOrDefaultAsync(ct)
            : null;

        var personel = new List<UetdsPersonel>();
        if (driver is not null)
        {
            var (adi, soyadi) = SplitName(driver.Name);
            personel.Add(new UetdsPersonel(driver.NationalId ?? "", adi, soyadi, 1, driver.Phone));
        }

        var yukler = await BuildLoadsAsync(manifestId, ct);

        var departure = manifest.ScheduledDate ?? manifest.StartedAt ?? dateTime.Now;

        // Sefer başlangıcı ilk yükün yükleme ili, bitişi son yükün boşaltma ilidir.
        // Ayrı bir "sefer güzergâhı" alanı tutulmuyor; parsiyel seferde zaten yükler
        // güzergâhı tanımlıyor.
        var baslangic = yukler.FirstOrDefault()?.YuklemeIlKodu ?? 0;
        var bitis = yukler.LastOrDefault()?.BosaltmaIlKodu ?? 0;

        return new UetdsSefer(
            UetdsKurallari.Temizle(vehicle?.PlateNumber ?? ""),
            DateOnly.FromDateTime(departure),
            TimeOnly.FromDateTime(departure),
            baslangic,
            bitis,
            personel,
            yukler,
            SeferAciklama: manifest.Notes,
            FirmaSeferNo: manifest.InternalId ?? manifest.PublicId);
    }

    private async Task<List<UetdsYuk>> BuildLoadsAsync(Guid manifestId, CancellationToken ct)
    {
        var links = await db.ManifestOrders.AsNoTracking()
            .Where(mo => mo.ManifestId == manifestId)
            .OrderBy(mo => mo.Sequence)
            .Select(mo => new { mo.OrderId, mo.WeightKg })
            .ToListAsync(ct);

        if (links.Count == 0) return [];

        var orderIds = links.Select(l => l.OrderId).ToList();

        var orders = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.PayloadId, o.CustomerId, o.CustomerType, o.InternalId })
            .ToListAsync(ct);

        var payloadIds = orders.Select(o => o.PayloadId).ToList();

        var payloads = await db.Payloads.AsNoTracking()
            .Where(p => payloadIds.Contains(p.Id))
            .Select(p => new { p.Id, p.PickupId, p.DropoffId })
            .ToListAsync(ct);

        var placeIds = payloads
            .SelectMany(p => new[] { p.PickupId, p.DropoffId })
            .Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();

        var places = await db.Places.AsNoTracking()
            .Where(p => placeIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.City, p.Province, p.District })
            .ToDictionaryAsync(p => p.Id, ct);

        var senders = await LoadPartiesAsync(orders.Select(o => (o.CustomerId, o.CustomerType)), ct);

        var loads = new List<UetdsYuk>(links.Count);

        foreach (var link in links)
        {
            var order = orders.FirstOrDefault(o => o.Id == link.OrderId);
            if (order is null) continue;

            var payload = payloads.FirstOrDefault(p => p.Id == order.PayloadId);

            var pickup = payload?.PickupId is { } pu ? places.GetValueOrDefault(pu) : null;
            var dropoff = payload?.DropoffId is { } dr ? places.GetValueOrDefault(dr) : null;

            var sender = order.CustomerId is { } cid ? senders.GetValueOrDefault(cid) : null;

            loads.Add(new UetdsYuk(
                GonderenUnvan: sender?.Name ?? pickup?.Name ?? "",
                GonderenVergiNo: sender?.TaxNumber,
                YuklemeIlKodu: ProvinceCode(pickup?.Province, pickup?.City),
                YuklemeIlce: pickup?.District,
                // Alıcı ayrı bir cari olarak tutulmuyor; teslim noktasının adı alıcı
                // unvanı olarak bildirilir. Bu, matbu irsaliyedeki "teslim alan" ile aynı bilgi.
                AliciUnvan: dropoff?.Name ?? "",
                AliciVergiNo: null,
                BosaltmaIlKodu: ProvinceCode(dropoff?.Province, dropoff?.City),
                BosaltmaIlce: dropoff?.District,
                YukCinsi: "Karma yük",
                AgirlikKg: (decimal)link.WeightKg,
                Aciklama: order.InternalId));
        }

        return loads;
    }

    private sealed record PartySnapshot(string Name, string? TaxNumber);

    private async Task<Dictionary<Guid, PartySnapshot>> LoadPartiesAsync(
        IEnumerable<(Guid? Id, string? Type)> refs, CancellationToken ct)
    {
        var list = refs.Where(r => r.Id is not null).ToList();
        var result = new Dictionary<Guid, PartySnapshot>();

        var vendorIds = list.Where(r => r.Type == "vendor").Select(r => r.Id!.Value).Distinct().ToList();
        var contactIds = list.Where(r => r.Type != "vendor").Select(r => r.Id!.Value).Distinct().ToList();

        if (vendorIds.Count > 0)
        {
            foreach (var v in await db.Vendors.AsNoTracking()
                         .Where(v => vendorIds.Contains(v.Id))
                         .Select(v => new { v.Id, v.Name, v.BusinessId, v.TaxNumber })
                         .ToListAsync(ct))
            {
                result[v.Id] = new PartySnapshot(v.Name, v.BusinessId ?? v.TaxNumber);
            }
        }

        if (contactIds.Count > 0)
        {
            foreach (var c in await db.Contacts.AsNoTracking()
                         .Where(c => contactIds.Contains(c.Id))
                         .Select(c => new { c.Id, c.Name, c.TaxNumber })
                         .ToListAsync(ct))
            {
                result[c.Id] = new PartySnapshot(c.Name, c.TaxNumber);
            }
        }

        return result;
    }

    /// <summary>İl kodu: önce Province alanı, yoksa City. İkisi de çözülemezse 0 (doğrulama yakalar).</summary>
    private static int ProvinceCode(string? province, string? city) =>
        TurkishProvinces.CodeOf(province) ?? TurkishProvinces.CodeOf(city) ?? 0;

    private static (string Adi, string Soyadi) SplitName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return ("", "");

        var parts = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 1
            ? (parts[0], parts[0])
            : (string.Join(' ', parts[..^1]), parts[^1]);
    }
}
