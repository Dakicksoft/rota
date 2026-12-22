using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.EInvoice;

/// <summary>
/// e-İrsaliye üretimi ve GİB gönderimi. XML'i <see cref="UblTrDespatchAdviceBuilder"/> üretir;
/// bu sınıf siparişten belge kurar, mükellef ve taşıma bilgisini toplar, entegratöre iletir.
///
/// <para>Mükellef bilgisi e-Fatura ile aynı yapılandırmadan (<c>EInvoice</c>) okunur — aynı
/// şirket hem fatura hem irsaliye kesiyor, iki yerde VKN tutmanın anlamı yok.</para>
///
/// <para><b>Durum:</b> XML üretimi ve belge akışı tamdır ve testlidir. Entegratör çağrısı
/// yapısaldır — canlı hesap olmadan uçtan uca doğrulanmadı. <c>Enabled=false</c> iken dışarı
/// istek gitmez, belge <c>prepared</c> işaretlenir.</para>
/// </summary>
public sealed class GibDespatchAdviceService(
    IApplicationDbContext db,
    HttpClient httpClient,
    IOptions<EInvoiceSettings> options,
    INumberSequenceService numbers,
    IDateTime dateTime,
    ILogger<GibDespatchAdviceService> logger) : IDespatchAdviceService
{
    private readonly EInvoiceSettings _settings = options.Value;

    public async Task<Guid?> CreateFromOrderAsync(
        Guid orderId, DateTime? despatchedAt = null, CancellationToken ct = default)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null) return null;

        // Aynı sipariş için canlı bir irsaliye varsa yenisini üretme — mükerrer belge
        // GİB tarafında da sorun, muhasebede de.
        var existing = await db.DespatchAdvices
            .Where(d => d.OrderId == orderId && d.Status != DespatchAdviceStatus.Cancelled)
            .Select(d => (Guid?)d.Id)
            .FirstOrDefaultAsync(ct);

        if (existing is not null) return existing;

        if (string.IsNullOrWhiteSpace(_settings.Vkn))
        {
            logger.LogWarning("Mükellef VKN'si yapılandırılmamış; irsaliye üretilemedi ({OrderId})", orderId);
            return null;
        }

        var customer = await LoadCustomerAsync(order, ct);
        if (customer is null)
        {
            logger.LogWarning("Siparişin alıcısı çözümlenemedi; irsaliye üretilemedi ({OrderId})", orderId);
            return null;
        }

        var when = despatchedAt ?? dateTime.Now;
        var number = await NextNumberAsync(when.Year, ct);

        var advice = DespatchAdvice.Create(
            number, when,
            _settings.Title, _settings.Vkn,
            customer.Title, customer.Vkn, customer.Tckn,
            orderId);

        advice.CompanyId = order.CompanyId;
        advice.SetSupplierAddress(_settings.TaxOffice, _settings.Street, _settings.District, _settings.City);
        advice.SetCustomerAddress(null, customer.Street, customer.District, customer.City);

        await ApplyTransportAsync(advice, order, ct);

        db.DespatchAdvices.Add(advice);

        foreach (var (line, index) in (await BuildLinesAsync(order, ct)).Select((l, i) => (l, i + 1)))
        {
            var row = DespatchAdviceLine.Create(
                advice.Id, index, line.Name, line.Quantity, line.Unit, line.Sku, line.ParcelId,
                line.DeclaredValue, line.Description);

            row.CompanyId = order.CompanyId;
            db.DespatchAdviceLines.Add(row);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("e-İrsaliye taslağı üretildi {Number} (sipariş {OrderId})", number, orderId);

        return advice.Id;
    }

    public async Task<string?> BuildXmlAsync(Guid despatchAdviceId, CancellationToken ct = default)
    {
        var advice = await db.DespatchAdvices.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == despatchAdviceId, ct);

        if (advice is null) return null;

        var lines = await db.DespatchAdviceLines.AsNoTracking()
            .Where(l => l.DespatchAdviceId == despatchAdviceId)
            .OrderBy(l => l.Sequence)
            .ToListAsync(ct);

        return UblTrDespatchAdviceBuilder.Build(advice, lines).ToString();
    }

    public async Task<DespatchAdviceResult> SendAsync(Guid despatchAdviceId, CancellationToken ct = default)
    {
        var advice = await db.DespatchAdvices.FirstOrDefaultAsync(d => d.Id == despatchAdviceId, ct);
        if (advice is null) return DespatchAdviceResult.Failure("İrsaliye bulunamadı.");

        if (advice.CanSend() is { } blocker) return DespatchAdviceResult.Failure(blocker);

        if (!TurkishIdentifiers.IsValidVkn(advice.SupplierVkn))
            return DespatchAdviceResult.Failure("Mükellef VKN'si geçersiz.");

        var lines = await db.DespatchAdviceLines
            .Where(l => l.DespatchAdviceId == despatchAdviceId)
            .OrderBy(l => l.Sequence)
            .ToListAsync(ct);

        if (lines.Count == 0) return DespatchAdviceResult.Failure("Kalemsiz irsaliye gönderilemez.");

        var xml = UblTrDespatchAdviceBuilder.Build(advice, lines).ToString();

        // Gönderim kapalıyken belge yalnızca hazırlanır — geliştirme ortamında yanlışlıkla
        // GİB'e belge gitmesini engeller.
        if (!_settings.Enabled || string.IsNullOrWhiteSpace(_settings.BaseUrl))
        {
            advice.MarkPrepared();
            await db.SaveChangesAsync(ct);
            logger.LogInformation("e-İrsaliye gönderimi kapalı; {Number} yalnızca hazırlandı.", advice.Number);
            return new DespatchAdviceResult(true, advice.Ettn, "prepared", xml);
        }

        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                ettn = advice.Ettn.ToString(),
                despatchNumber = advice.Number,
                xml = Convert.ToBase64String(Encoding.UTF8.GetBytes(xml)),
                sandbox = _settings.Sandbox,
            });

            using var request = new HttpRequestMessage(
                HttpMethod.Post, _settings.BaseUrl.TrimEnd('/') + "/despatch-advices")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };

            if (!string.IsNullOrWhiteSpace(_settings.Username))
                request.Headers.TryAddWithoutValidation("Authorization",
                    "Basic " + Convert.ToBase64String(
                        Encoding.UTF8.GetBytes($"{_settings.Username}:{_settings.Password}")));

            using var response = await httpClient.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = $"Entegratör hatası ({(int)response.StatusCode}).";
                advice.MarkRejected(error, "error");
                await db.SaveChangesAsync(ct);
                logger.LogWarning("e-İrsaliye gönderimi başarısız: {Status} {Body}", response.StatusCode, body);
                return DespatchAdviceResult.Failure(error);
            }

            advice.MarkSent(dateTime.Now, "sent");
            await db.SaveChangesAsync(ct);
            return new DespatchAdviceResult(true, advice.Ettn, "sent", xml);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            const string error = "e-İrsaliye entegratörüne ulaşılamadı.";
            advice.MarkRejected(error, "error");
            await db.SaveChangesAsync(ct);
            logger.LogError(ex, "e-İrsaliye entegratör çağrısı başarısız");
            return DespatchAdviceResult.Failure(error);
        }
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Yıl içindeki bir sonraki sıra numarası. Numara GİB biçiminde seri+yıl+sıra olduğu için
    /// sayaç yıl başında sıfırlanır.
    /// </summary>
    private async Task<string> NextNumberAsync(int year, CancellationToken ct) =>
        DespatchAdvice.BuildNumber(
            year,
            (int)await numbers.NextAsync(NumberSequenceKinds.DespatchAdvice, year, ct),
            _settings.DespatchSeries);

    /// <summary>Siparişe atanmış araç ve sürücüden taşıma bilgisini doldurur.</summary>
    private async Task ApplyTransportAsync(DespatchAdvice advice, Order order, CancellationToken ct)
    {
        string? plate = null;
        if (order.VehicleAssignedId is { } vehicleId)
            plate = await db.Vehicles.AsNoTracking()
                .Where(v => v.Id == vehicleId)
                .Select(v => v.PlateNumber)
                .FirstOrDefaultAsync(ct);

        if (order.DriverAssignedId is not { } driverId)
        {
            advice.SetTransport(plate, null, null, null);
            return;
        }

        var driver = await db.Drivers.AsNoTracking()
            .Where(d => d.Id == driverId)
            .Select(d => new { d.Name, d.NationalId, d.VendorId })
            .FirstOrDefaultAsync(ct);

        // Sürücü adı tek alanda tutuluyor; GİB ad ve soyadı ayrı ister. Son kelime soyad
        // sayılır — Türkçe adlarda yaygın kural, çok adlı isimlerde de doğru çalışır.
        var (firstName, lastName) = SplitName(driver?.Name);

        string? carrierVkn = null, carrierTitle = null;
        if (driver?.VendorId is { } vendorId)
        {
            var vendor = await db.Vendors.AsNoTracking()
                .Where(v => v.Id == vendorId)
                .Select(v => new { v.Name, v.BusinessId })
                .FirstOrDefaultAsync(ct);

            carrierVkn = vendor?.BusinessId;
            carrierTitle = vendor?.Name;
        }

        advice.SetTransport(plate, firstName, lastName, driver?.NationalId,
            carrierVkn: carrierVkn, carrierTitle: carrierTitle);
    }

    private static (string? First, string? Last) SplitName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return (null, null);

        var parts = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 1
            ? (parts[0], parts[0])   // tek kelime: GİB iki alanı da dolu ister
            : (string.Join(' ', parts[..^1]), parts[^1]);
    }

    /// <summary>Siparişin kolilerinden irsaliye kalemlerini üretir; koli yoksa tek satırlık özet.</summary>
    private async Task<List<LineDraft>> BuildLinesAsync(Order order, CancellationToken ct)
    {
        var parcels = await db.Parcels.AsNoTracking()
            .Where(p => p.PayloadId == order.PayloadId)
            .Select(p => new LineDraft(
                p.Name, 1m, "adet", p.Sku, p.Id, p.DeclaredValue, p.Description))
            .ToListAsync(ct);

        return parcels.Count > 0
            ? parcels
            : [new LineDraft("Sevk edilen mal", 1m, "adet", null, null, null, null)];
    }

    private async Task<CustomerSnapshot?> LoadCustomerAsync(Order order, CancellationToken ct)
    {
        if (order.CustomerId is not { } customerId) return null;

        if (order.CustomerType == "vendor")
        {
            var vendor = await db.Vendors.AsNoTracking()
                .Where(v => v.Id == customerId)
                .Select(v => new { v.Name, v.BusinessId, v.PlaceId })
                .FirstOrDefaultAsync(ct);

            if (vendor is null) return null;

            var address = vendor.PlaceId is { } vp ? await LoadAddressAsync(vp, ct) : null;
            return new CustomerSnapshot(
                vendor.Name, vendor.BusinessId, null,
                address?.Street, address?.District, address?.City);
        }

        var contact = await db.Contacts.AsNoTracking()
            .Where(c => c.Id == customerId)
            .Select(c => new { c.Name, c.PlaceId })
            .FirstOrDefaultAsync(ct);

        if (contact is null) return null;

        var contactAddress = contact.PlaceId is { } cp ? await LoadAddressAsync(cp, ct) : null;

        // Bireysel alıcının TCKN'si sistemde tutulmuyor; GİB kimliksiz belgeyi reddettiği için
        // bilinmeyen TCKN yerine 11 haneli boş kimlik gönderilir (matbu irsaliye karşılığı).
        return new CustomerSnapshot(
            contact.Name, null, "11111111111",
            contactAddress?.Street, contactAddress?.District, contactAddress?.City);
    }

    private async Task<AddressSnapshot?> LoadAddressAsync(Guid placeId, CancellationToken ct) =>
        await db.Places.AsNoTracking()
            .Where(p => p.Id == placeId)
            .Select(p => new AddressSnapshot(p.Street1, p.District, p.City))
            .FirstOrDefaultAsync(ct);

    private sealed record LineDraft(
        string Name, decimal Quantity, string Unit, string? Sku, Guid? ParcelId,
        long? DeclaredValue, string? Description);

    private sealed record CustomerSnapshot(
        string Title, string? Vkn, string? Tckn, string? Street, string? District, string? City);

    private sealed record AddressSnapshot(string? Street, string? District, string? City);
}
