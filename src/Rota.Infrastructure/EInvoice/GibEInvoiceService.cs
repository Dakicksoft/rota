using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.EInvoice;

/// <summary>e-Fatura entegratör ayarları (<c>EInvoice</c> yapılandırma bölümü).</summary>
public sealed class EInvoiceSettings
{
    public const string Key = "EInvoice";

    /// <summary>Entegratörün API kökü (ör. bir GİB özel entegratörü).</summary>
    public string BaseUrl { get; set; } = "";

    public string? Username { get; set; }
    public string? Password { get; set; }

    /// <summary>Test ortamı — GİB test/preprod uçlarına gider.</summary>
    public bool Sandbox { get; set; } = true;

    /// <summary>Gönderim kapalıysa yalnızca XML üretilir, dışarı çıkılmaz (geliştirme varsayılanı).</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Faturanın GİB'e bildirilen seri kodu (3 karakter). Mükellefe özeldir; yanlış seri
    /// belgeyi şema kontrolünden döndürür.
    /// </summary>
    public string InvoiceSeries { get; set; } = GibDocumentNumber.DefaultInvoiceSeries;

    /// <summary>e-İrsaliye seri kodu (3 karakter).</summary>
    public string DespatchSeries { get; set; } = GibDocumentNumber.DefaultDespatchSeries;

    // ── Mükellef (satıcı) bilgileri ─────────────────────────────────────────────
    public string Vkn { get; set; } = "";
    public string Title { get; set; } = "";
    public string? TaxOffice { get; set; }
    public string? Street { get; set; }
    public string? District { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
}

/// <summary>
/// GİB e-Fatura / e-Arşiv gönderimi. UBL-TR 1.2 XML'i <see cref="UblTrInvoiceBuilder"/> üretir;
/// bu sınıf senaryoyu belirler (alıcı mükellef mi), müşteri bilgilerini Fleet-Ops kayıtlarından
/// toplar ve entegratöre iletir.
///
/// <para><b>Durum:</b> XML üretimi ve senaryo seçimi tamdır ve testlidir. Entegratör çağrısı
/// yapısaldır — canlı GİB/entegratör hesabı olmadan uçtan uca doğrulanmadı. <c>Enabled=false</c>
/// iken (geliştirme varsayılanı) dışarı istek gitmez, fatura <c>prepared</c> olarak işaretlenir.</para>
/// </summary>
public sealed class GibEInvoiceService(
    IApplicationDbContext db,
    HttpClient httpClient,
    IEInvoiceIntegrator integrator,
    IOptions<EInvoiceSettings> options,
    IDateTime dateTime,
    ILogger<GibEInvoiceService> logger) : IEInvoiceService
{
    private readonly EInvoiceSettings _settings = options.Value;

    public async Task<string?> BuildXmlAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        var context = await LoadAsync(invoiceId, cancellationToken);
        if (context is null) return null;

        var (invoice, items, customer, scenario) = context.Value;
        var ettn = invoice.Ettn ?? Guid.CreateVersion7();

        return UblTrInvoiceBuilder
            .Build(invoice, items, BuildSupplier(), customer, scenario, ettn)
            .ToString();
    }

    public async Task<EInvoiceResult> SendAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        var context = await LoadAsync(invoiceId, cancellationToken);
        if (context is null) return EInvoiceResult.Failure("Fatura bulunamadı.");

        var (invoice, items, customer, scenario) = context.Value;

        if (invoice.Total <= 0)
            return EInvoiceResult.Failure("Sıfır tutarlı fatura gönderilemez.");

        if (string.IsNullOrWhiteSpace(_settings.Vkn))
            return EInvoiceResult.Failure("Mükellef VKN'si yapılandırılmamış (EInvoice:Vkn).");

        if (!TurkishIdentifiers.IsValidVkn(_settings.Vkn))
            return EInvoiceResult.Failure("Yapılandırılan mükellef VKN'si geçersiz.");

        // Biçim kontrolü gönderimden önce: 16 karakter olmayan numara GİB şemasından
        // döner ve hata ancak entegratör yanıtında görülür — yani fatura kesildikten sonra.
        if (!GibDocumentNumber.IsValid(invoice.Number))
            return EInvoiceResult.Failure(
                $"Fatura numarası GİB biçiminde değil: '{invoice.Number}'. "
                + "Beklenen 16 karakter (3 seri + 4 yıl + 9 sıra).");

        var ettn = invoice.Ettn ?? Guid.CreateVersion7();
        var xml = UblTrInvoiceBuilder.Build(invoice, items, BuildSupplier(), customer, scenario, ettn).ToString();
        var scenarioName = scenario == EInvoiceScenario.EFatura ? "efatura" : "earsiv";

        // Gönderim taşıma katmanına devredilir: UBL-TR üretimi ve senaryo seçimi mevzuata
        // bağlıdır ve her entegratörde aynıdır, gönderim ise seçilen entegratörün kendi
        // sözleşmesine bağlı. Bağlı entegratör yoksa belge hazırlanmış kalır — sahte bir
        // "gönderildi" durumu üretilmez.
        var response = await integrator.SendAsync(
            new EDocumentEnvelope("invoice", scenarioName, invoice.Number, ettn, xml), cancellationToken);

        if (!response.Accepted)
        {
            invoice.SetEInvoice(ettn, scenarioName, "error", dateTime.Now, response.Error);
            await db.SaveChangesAsync(cancellationToken);
            return EInvoiceResult.Failure(response.Error ?? "Gönderim başarısız.");
        }

        invoice.SetEInvoice(
            ettn, scenarioName, response.Status, response.Delivered ? dateTime.Now : null);

        await db.SaveChangesAsync(cancellationToken);

        if (!response.Delivered)
            logger.LogInformation(
                "{Number} hazırlandı; bağlı entegratör yok ({Integrator}).",
                invoice.Number, integrator.Name);

        return new EInvoiceResult(true, ettn, response.Status, xml);
    }

    public async Task<bool> IsRegisteredTaxpayerAsync(string vkn, CancellationToken cancellationToken = default)
    {
        if (!TurkishIdentifiers.IsValidVkn(vkn)) return false;

        // Mükellef listesi sorgusu entegratör üzerinden yapılır; kapalıyken kayıtlı sayılmaz
        // (fatura e-Arşiv'e düşer — mükellefe e-Arşiv göndermek, mükellef olmayana e-Fatura
        // göndermekten daha az sorunludur).
        if (!_settings.Enabled || string.IsNullOrWhiteSpace(_settings.BaseUrl)) return false;

        try
        {
            using var response = await httpClient.GetAsync(
                $"{_settings.BaseUrl.TrimEnd('/')}/taxpayers/{vkn}", cancellationToken);

            if (!response.IsSuccessStatusCode) return false;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return doc.RootElement.TryGetProperty("registered", out var registered) && registered.GetBoolean();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Mükellef sorgusu başarısız: {Vkn}", vkn);
            return false;
        }
    }

    private EInvoiceSupplier BuildSupplier() => new(
        _settings.Vkn, _settings.Title, _settings.TaxOffice, _settings.Street, _settings.District,
        _settings.City, _settings.PostalCode, _settings.Phone, _settings.Email);

    /// <summary>
    /// Faturayı, kalemlerini ve alıcı bilgilerini toplar; alıcının VKN'sine göre senaryoyu belirler.
    /// Alıcı Fleet-Ops <see cref="Vendor"/> ise VKN oradan gelir; <see cref="Contact"/> ise bireysel
    /// kabul edilip e-Arşiv'e yönlendirilir.
    /// </summary>
    private async Task<(LedgerInvoice Invoice, List<LedgerInvoiceItem> Items, EInvoiceCustomer Customer,
        EInvoiceScenario Scenario)?> LoadAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        var invoice = await db.LedgerInvoices.FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return null;

        var items = await db.LedgerInvoiceItems
            .Where(i => i.InvoiceId == invoiceId)
            .OrderBy(i => i.Sequence)
            .ToListAsync(cancellationToken);

        if (items.Count == 0) return null;

        EInvoiceCustomer customer;
        var scenario = EInvoiceScenario.EArsiv;

        if (invoice.CustomerType == "vendor" && invoice.CustomerId is { } vendorId)
        {
            var vendor = await db.Vendors.AsNoTracking()
                .Where(v => v.Id == vendorId)
                .Select(v => new { v.Name, v.BusinessId, v.Email, v.PlaceId })
                .FirstOrDefaultAsync(cancellationToken);

            var address = vendor?.PlaceId is { } placeId ? await LoadAddressAsync(placeId, cancellationToken) : null;

            customer = new EInvoiceCustomer(
                vendor?.Name ?? "Müşteri", vendor?.BusinessId, null, null,
                address?.Street, address?.District, address?.City, address?.PostalCode, vendor?.Email);

            // VKN geçerliyse ve mükellef kayıtlıysa e-Fatura; aksi hâlde e-Arşiv.
            if (!string.IsNullOrWhiteSpace(vendor?.BusinessId)
                && await IsRegisteredTaxpayerAsync(vendor.BusinessId, cancellationToken))
                scenario = EInvoiceScenario.EFatura;
        }
        else if (invoice.CustomerId is { } contactId)
        {
            var contact = await db.Contacts.AsNoTracking()
                .Where(c => c.Id == contactId)
                .Select(c => new { c.Name, c.Email, c.PlaceId })
                .FirstOrDefaultAsync(cancellationToken);

            var address = contact?.PlaceId is { } placeId ? await LoadAddressAsync(placeId, cancellationToken) : null;

            customer = new EInvoiceCustomer(
                contact?.Name ?? "Müşteri", null, null, null,
                address?.Street, address?.District, address?.City, address?.PostalCode, contact?.Email);
        }
        else
        {
            customer = new EInvoiceCustomer("Nihai Tüketici");
        }

        return (invoice, items, customer, scenario);
    }

    private async Task<AddressSnapshot?> LoadAddressAsync(Guid placeId, CancellationToken cancellationToken) =>
        await db.Places.AsNoTracking()
            .Where(p => p.Id == placeId)
            .Select(p => new AddressSnapshot(p.Street1, p.District, p.City, p.PostalCode))
            .FirstOrDefaultAsync(cancellationToken);

    private sealed record AddressSnapshot(string? Street, string? District, string? City, string? PostalCode);
}
