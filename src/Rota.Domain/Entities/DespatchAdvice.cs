using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>İrsaliyenin GİB'e bildirilme durumu.</summary>
public enum DespatchAdviceStatus
{
    /// <summary>Hazırlanıyor — henüz XML üretilmedi, düzenlenebilir.</summary>
    Draft = 0,

    /// <summary>UBL-TR XML üretildi ama gönderim kapalı (<c>EInvoice:Enabled=false</c>) ya da bekliyor.</summary>
    Prepared = 1,

    /// <summary>Entegratöre/GİB'e iletildi.</summary>
    Sent = 2,

    /// <summary>Alıcı tarafından kabul edildi.</summary>
    Accepted = 3,

    /// <summary>Reddedildi veya GİB hata döndürdü — <see cref="DespatchAdvice.GibMessage"/> sebebi taşır.</summary>
    Rejected = 4,

    /// <summary>İptal edildi (henüz gönderilmemiş irsaliye).</summary>
    Cancelled = 5,
}

/// <summary>
/// e-İrsaliye türü (GİB <c>DespatchAdviceTypeCode</c>).
/// </summary>
public enum DespatchAdviceType
{
    /// <summary>Normal sevk irsaliyesi.</summary>
    Sevk = 0,

    /// <summary>Matbu (kâğıt) irsaliye yerine düzenlenen elektronik belge.</summary>
    Matbudan = 1,
}

/// <summary>
/// e-İrsaliye (GİB <c>DespatchAdvice</c>, UBL-TR 1.2 <c>TEMELIRSALIYE</c> profili). Malın fiilen
/// sevk edildiğini belgeler; faturadan bağımsızdır ve <b>malla birlikte yola çıkmak zorundadır</b>.
///
/// <para><b>Neden alanlar dondurulur:</b> gönderen/alıcı unvanı, VKN, adres ve taşıma bilgisi
/// belge üretildiği anda kopyalanır. Şirket adı ya da müşteri adresi sonradan değişse bile
/// GİB'e gidenle sistemdeki kayıt aynı kalmalı — belge yasal bir anlık görüntüdür.</para>
///
/// <para><b>Taşıma bilgisi zorunlu:</b> karayolu sevkiyatında GİB plaka ve şoför bilgisi
/// (ad + TCKN) ister; <see cref="CanSend"/> bunu gönderim öncesi denetler.</para>
/// </summary>
public sealed class DespatchAdvice : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>İrsaliye numarası — 3 harf seri + 4 hane yıl + 9 hane sıra (ör. <c>RTI2026000000001</c>).</summary>
    public string Number { get; private set; } = null!;

    /// <summary>Evrensel tekil belge kimliği; GİB mükerrer gönderimi bununla engeller.</summary>
    public Guid Ettn { get; private set; }

    public DespatchAdviceType Type { get; private set; }
    public DespatchAdviceStatus Status { get; private set; } = DespatchAdviceStatus.Draft;

    /// <summary>Kaynak sipariş — irsaliye bir siparişten üretildiyse dolu.</summary>
    public Guid? OrderId { get; private set; }

    /// <summary>İrsaliyenin faturalandığı belge; henüz faturalanmadıysa null.</summary>
    public Guid? InvoiceId { get; private set; }

    /// <summary>Fiili sevk anı — malın yola çıktığı tarih ve saat. GİB ikisini de ister.</summary>
    public DateTime DespatchedAt { get; private set; }

    // ── Gönderen (dondurulmuş) ──────────────────────────────────────────────
    public string SupplierTitle { get; private set; } = null!;
    public string SupplierVkn { get; private set; } = null!;
    public string? SupplierTaxOffice { get; private set; }
    public string? SupplierAddress { get; private set; }
    public string? SupplierDistrict { get; private set; }
    public string? SupplierCity { get; private set; }

    // ── Alıcı (dondurulmuş) ─────────────────────────────────────────────────
    public string CustomerTitle { get; private set; } = null!;

    /// <summary>Kurumsal alıcının VKN'si; bireysel alıcıda null.</summary>
    public string? CustomerVkn { get; private set; }

    /// <summary>Bireysel alıcının TCKN'si; kurumsal alıcıda null.</summary>
    public string? CustomerTckn { get; private set; }

    public string? CustomerTaxOffice { get; private set; }
    public string? CustomerAddress { get; private set; }
    public string? CustomerDistrict { get; private set; }
    public string? CustomerCity { get; private set; }

    // ── Taşıma ──────────────────────────────────────────────────────────────
    public string? VehiclePlate { get; private set; }

    /// <summary>Dorse/römork plakası — tır sevkiyatında ayrıca bildirilir.</summary>
    public string? TrailerPlate { get; private set; }

    public string? DriverFirstName { get; private set; }
    public string? DriverLastName { get; private set; }
    public string? DriverTckn { get; private set; }

    /// <summary>Taşıyıcı firma VKN'si — sevkiyat taşerona verildiyse.</summary>
    public string? CarrierVkn { get; private set; }
    public string? CarrierTitle { get; private set; }

    // ── GİB durumu ──────────────────────────────────────────────────────────
    public DateTime? SentAt { get; private set; }

    /// <summary>Entegratörün döndürdüğü durum kodu.</summary>
    public string? GibStatus { get; private set; }

    /// <summary>Hata veya ret sebebi — konsolda gösterilir.</summary>
    public string? GibMessage { get; private set; }

    public string? Notes { get; private set; }

    private DespatchAdvice() { }

    public static DespatchAdvice Create(
        string number, DateTime despatchedAt,
        string supplierTitle, string supplierVkn,
        string customerTitle, string? customerVkn = null, string? customerTckn = null,
        Guid? orderId = null, DespatchAdviceType type = DespatchAdviceType.Sevk,
        string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(supplierTitle);
        ArgumentException.ThrowIfNullOrWhiteSpace(supplierVkn);
        ArgumentException.ThrowIfNullOrWhiteSpace(customerTitle);

        // Alıcı ya VKN ya TCKN ile tanımlı olmalı — GİB kimliksiz belgeyi reddeder.
        if (string.IsNullOrWhiteSpace(customerVkn) && string.IsNullOrWhiteSpace(customerTckn))
            throw new ArgumentException("Alıcının VKN veya TCKN bilgisi gerekli.", nameof(customerVkn));

        return new DespatchAdvice
        {
            PublicId = PublicIdGenerator.New("desp"),
            Number = number.Trim().ToUpperInvariant(),
            Ettn = Guid.CreateVersion7(),
            Type = type,
            OrderId = orderId,
            DespatchedAt = despatchedAt,
            SupplierTitle = supplierTitle.Trim(),
            SupplierVkn = supplierVkn.Trim(),
            CustomerTitle = customerTitle.Trim(),
            CustomerVkn = string.IsNullOrWhiteSpace(customerVkn) ? null : customerVkn.Trim(),
            CustomerTckn = string.IsNullOrWhiteSpace(customerTckn) ? null : customerTckn.Trim(),
            Notes = notes?.Trim(),
        };
    }

    /// <summary>
    /// İrsaliye numarası üretir: 3 harf seri + yıl + 9 hane sıra (GİB biçimi, 16 karakter).
    /// </summary>
    /// <summary>
    /// e-İrsaliye numarası — GİB biçimi (3 seri + 4 yıl + 9 sıra = 16 karakter).
    /// </summary>
    public static string BuildNumber(int year, int sequence, string? series = null) =>
        GibDocumentNumber.Build(
            string.IsNullOrWhiteSpace(series) ? GibDocumentNumber.DefaultDespatchSeries : series,
            year, sequence);

    public void SetSupplierAddress(string? taxOffice, string? address, string? district, string? city)
    {
        SupplierTaxOffice = taxOffice?.Trim();
        SupplierAddress = address?.Trim();
        SupplierDistrict = district?.Trim();
        SupplierCity = city?.Trim();
    }

    public void SetCustomerAddress(string? taxOffice, string? address, string? district, string? city)
    {
        CustomerTaxOffice = taxOffice?.Trim();
        CustomerAddress = address?.Trim();
        CustomerDistrict = district?.Trim();
        CustomerCity = city?.Trim();
    }

    /// <summary>Karayolu taşıma bilgisi. Gönderilmiş irsaliyede değiştirilemez.</summary>
    public void SetTransport(
        string? vehiclePlate, string? driverFirstName, string? driverLastName, string? driverTckn,
        string? trailerPlate = null, string? carrierVkn = null, string? carrierTitle = null)
    {
        EnsureEditable();

        VehiclePlate = NormalizePlate(vehiclePlate);
        TrailerPlate = NormalizePlate(trailerPlate);
        DriverFirstName = driverFirstName?.Trim();
        DriverLastName = driverLastName?.Trim();
        DriverTckn = driverTckn?.Trim();
        CarrierVkn = carrierVkn?.Trim();
        CarrierTitle = carrierTitle?.Trim();
    }

    /// <summary>
    /// Gönderime hazır mı — eksikse sebebini döner. GİB karayolu sevkiyatında plaka ve
    /// şoför kimliğini zorunlu tutar; eksik belge entegratörden geri döner.
    /// </summary>
    public string? CanSend()
    {
        if (Status is DespatchAdviceStatus.Sent or DespatchAdviceStatus.Accepted)
            return "İrsaliye zaten gönderilmiş.";
        if (Status == DespatchAdviceStatus.Cancelled)
            return "İptal edilmiş irsaliye gönderilemez.";
        if (string.IsNullOrWhiteSpace(VehiclePlate))
            return "Araç plakası olmadan e-İrsaliye gönderilemez.";
        if (string.IsNullOrWhiteSpace(DriverFirstName) || string.IsNullOrWhiteSpace(DriverLastName))
            return "Şoför adı ve soyadı gerekli.";
        if (string.IsNullOrWhiteSpace(DriverTckn))
            return "Şoför TCKN'si gerekli.";

        return null;
    }

    public void MarkPrepared()
    {
        EnsureEditable();
        Status = DespatchAdviceStatus.Prepared;
    }

    public void MarkSent(DateTime utcNow, string? gibStatus = null)
    {
        Status = DespatchAdviceStatus.Sent;
        SentAt = utcNow;
        GibStatus = gibStatus;
        GibMessage = null;
    }

    public void MarkAccepted(string? gibStatus = null)
    {
        Status = DespatchAdviceStatus.Accepted;
        GibStatus = gibStatus ?? GibStatus;
    }

    public void MarkRejected(string message, string? gibStatus = null)
    {
        Status = DespatchAdviceStatus.Rejected;
        GibStatus = gibStatus;
        GibMessage = message;
    }

    public void Cancel()
    {
        if (Status is DespatchAdviceStatus.Sent or DespatchAdviceStatus.Accepted)
            throw new InvalidOperationException("Gönderilmiş irsaliye iptal edilemez; iptal GİB üzerinden yapılır.");

        Status = DespatchAdviceStatus.Cancelled;
    }

    /// <summary>İrsaliyeyi bir faturaya bağlar (sevk sonrası faturalama).</summary>
    public void AttachInvoice(Guid invoiceId) => InvoiceId = invoiceId;

    private void EnsureEditable()
    {
        if (Status is DespatchAdviceStatus.Sent or DespatchAdviceStatus.Accepted)
            throw new InvalidOperationException("Gönderilmiş irsaliye değiştirilemez.");
    }

    /// <summary>Plakayı GİB'in beklediği gibi boşluksuz büyük harfe çevirir (34 ABC 123 → 34ABC123).</summary>
    private static string? NormalizePlate(string? plate) =>
        string.IsNullOrWhiteSpace(plate)
            ? null
            : new string(plate.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
}

/// <summary>
/// İrsaliye kalemi. Fatura kaleminden farkı: <b>tutar zorunlu değil</b> — sevk irsaliyesi malın
/// hareketini belgeler, bedelini değil. Miktar ve birim ise zorunludur.
/// </summary>
public sealed class DespatchAdviceLine : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid DespatchAdviceId { get; private set; }

    /// <summary>Kaynak koli (Fleet-Ops <see cref="Parcel"/>) — elle eklenen kalemde null.</summary>
    public Guid? ParcelId { get; private set; }

    public int Sequence { get; private set; }

    public string Name { get; private set; } = null!;
    public string? Sku { get; private set; }

    public decimal Quantity { get; private set; }

    /// <summary>Serbest metin birim (adet, koli, kg…); UBL'e yazılırken UN/ECE koduna eşlenir.</summary>
    public string Unit { get; private set; } = "adet";

    /// <summary>Beyan değeri (kuruş) — opsiyonel, sigorta/gümrük için.</summary>
    public long? DeclaredValue { get; private set; }

    public string? Description { get; private set; }

    private DespatchAdviceLine() { }

    public static DespatchAdviceLine Create(
        Guid despatchAdviceId, int sequence, string name, decimal quantity,
        string? unit = null, string? sku = null, Guid? parcelId = null,
        long? declaredValue = null, string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (quantity <= 0) throw new ArgumentException("Miktar sıfırdan büyük olmalı.", nameof(quantity));

        return new DespatchAdviceLine
        {
            DespatchAdviceId = despatchAdviceId,
            Sequence = sequence,
            Name = name.Trim(),
            Sku = sku?.Trim(),
            Quantity = quantity,
            Unit = string.IsNullOrWhiteSpace(unit) ? "adet" : unit.Trim(),
            ParcelId = parcelId,
            DeclaredValue = declaredValue,
            Description = description?.Trim(),
        };
    }
}
