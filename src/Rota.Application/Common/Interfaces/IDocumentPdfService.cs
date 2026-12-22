namespace Rota.Application.Common.Interfaces;

/// <summary>Belgenin üst bilgisinde görünen firma kimliği.</summary>
public sealed record DocumentIssuer(string Title, string? Vkn, string? TaxOffice, string? Address);

/// <summary>Belgede alt alta basılan etiket–değer satırı.</summary>
public sealed record DocumentField(string Label, string Value);

/// <summary>Bordro zarfının bir kalemi; kesintiler eksi işaretiyle verilir.</summary>
public sealed record PayslipLine(string Label, long Amount, bool IsDeduction = false);

/// <summary>
/// Bordro zarfı — personele verilen ücret pusulası.
/// </summary>
public sealed record PayslipDocument(
    DocumentIssuer Issuer, string EmployeeName, string? EmployeeNumber, string? NationalId,
    int Year, int Month, IReadOnlyList<PayslipLine> Earnings, IReadOnlyList<PayslipLine> Deductions,
    long NetPay, long EmployerCost);

/// <summary>Sözleşme PDF'i — başlık, taraflar, süre ve madde metinleri.</summary>
public sealed record ContractDocument(
    DocumentIssuer Issuer, string Number, string Title, string Kind, string PartyName,
    DateOnly StartsOn, DateOnly? EndsOn, string Currency,
    IReadOnlyList<DocumentField> Summary, IReadOnlyList<DocumentField> Terms, string? Notes);

/// <summary>Mutabakat mektubu — karşı tarafa gönderilen bakiye teyidi.</summary>
public sealed record ReconciliationLetter(
    DocumentIssuer Issuer, string Number, string PartyName, string Kind,
    int Year, int Month, long OurAmount, string Currency, DateOnly IssuedOn, string? ResponseUrl);

/// <summary>Faturanın bir kalemi. Tutarlar kuruş, miktar ondalıklı.</summary>
public sealed record InvoiceLine(
    string Description, decimal Quantity, string? Unit, long UnitPrice, long Discount,
    decimal TaxRate, long LineTotal);

/// <summary>
/// Müşteriye verilen fatura.
///
/// <para><b>Bu bir e-Fatura değil.</b> GİB'e giden belge UBL-TR XML'i; bu PDF onun
/// insan-okur karşılığı ve müşterinin portaldan indirdiği şey. Karıştırılmaması için
/// belgenin üstünde "bilgi amaçlıdır" ibaresi basılıyor — resmî belge entegratörden
/// gidiyor.</para>
/// </summary>
public sealed record InvoiceDocument(
    DocumentIssuer Issuer, string Number, string CustomerName, string? CustomerVkn,
    DateOnly IssueDate, DateOnly? DueDate, string Currency,
    IReadOnlyList<InvoiceLine> Lines,
    long Subtotal, long TaxTotal, long WithheldVat, long Total, long AmountPaid, long Balance,
    string StatusLabel, string? Notes);

/// <summary>Yükleme planının bir açıdan görüntüsü (PNG).</summary>
/// <param name="Label">Kâğıtta görselin altına yazılan açı adı.</param>
public sealed record LoadPlanView(string Label, byte[] Image);

/// <summary>Yükleme planındaki tek kalem.</summary>
public sealed record LoadPlanRow(
    int Sequence, string Label, string? Sku, string? OrderReference,
    int LengthMm, int WidthMm, int HeightMm, double WeightKg, bool Placed);

/// <summary>
/// Yükleme planı çıktısı — depoya ve sürücüye verilen yükleme talimatı.
///
/// <para>Ekrandaki 3B görüntü döndürülebilir; kâğıt döndürülemez. Bu yüzden belge tek
/// açı değil <b>birkaç açı</b> taşır: yükleme sırasını izleyen kişi, kutunun kasanın
/// neresine geldiğini tek bakışta anlamalı.</para>
/// </summary>
public sealed record LoadPlanDocument(
    DocumentIssuer Issuer, string PlanName, string PlanNumber, string VehicleLabel,
    string? SourceLabel, DateTime? CreatedAt,
    int BayLengthMm, int BayWidthMm, int BayHeightMm, int MaxPayloadKg,
    double VolumeUtilizationPercent, double WeightUtilizationPercent, double TotalWeightKg,
    bool IsAxleBalanceValid, double FrontAxleLoadKg, double RearAxleLoadKg,
    double? LateralOffsetPercent, double? LongitudinalPositionPercent,
    int UnplacedCount, string? UnplacedItems,
    IReadOnlyList<LoadPlanView> Views, IReadOnlyList<LoadPlanRow> Rows,
    Packing.FloorMetrics? Floor = null,
    Rota.Domain.Packing.LoadPlanWorkOrder? WorkOrder = null,
    IReadOnlyList<LoadPlanStepPage>? Steps = null,
    Packing.AxleReport? Axles = null,
    IReadOnlyList<LoadPlanPalletSheet>? Pallets = null);

/// <summary>Palet föyü ve etiketi için tek palet.</summary>
/// <param name="Sequence">Araçtaki yükleme sırası; araca girmediyse null.</param>
/// <param name="OrderNumber">Paletin tamamı tek siparişe aitse numarası.</param>
public sealed record LoadPlanPalletSheet(
    Rota.Domain.Packing.PalletLoad Pallet, int? Sequence, string? OrderNumber);

/// <summary>Adım sayfasındaki tek adım: tarifi ve o ana kadar yüklenenleri gösteren görüntü.</summary>
public sealed record LoadPlanStepPage(Packing.LoadingStep Step, byte[]? Image);

/// <summary>Belgeye basılan tek kanıt: imza ya da fotoğraf, varsa açıklaması ve saati.</summary>
/// <param name="Image">Görüntü (PNG/JPEG). Yalnızca not olarak kaydedilmiş kanıtta null.</param>
public sealed record ProofOfDeliveryItem(string Label, byte[]? Image, string? Remarks, DateTime? At);

/// <summary>
/// Teslim kanıtı belgesi — imza, fotoğraf ve siparişin künyesi tek kâğıtta.
///
/// <para><b>Neden basılabilir bir belge gerekiyor:</b> kanıt, teslimatın yapıldığına dair
/// tek dayanak ve sorulduğu yer çoğu zaman ekranın dışı — müşteriye gönderilen bir e-posta
/// eki, muhasebeye verilen bir dosya, uyuşmazlıkta hukukçuya iletilen bir çıktı. Kanıtı
/// yalnızca konsolda göstermek, o soruların hiçbirine cevap vermiyor.</para>
///
/// <para><see cref="Summary"/> siparişin künyesi (numara, müşteri, sürücü, adres, tarih);
/// alanları çağıran seçiyor çünkü belgeye neyin gireceği siparişin ne kadar dolu olduğuna
/// göre değişiyor — boş bir "Araç: —" satırı belgeyi eksik gösterirdi.</para>
/// </summary>
public sealed record ProofOfDeliveryDocument(
    DocumentIssuer Issuer, string OrderNumber, IReadOnlyList<DocumentField> Summary,
    IReadOnlyList<ProofOfDeliveryItem> Items);

/// <summary>
/// Tablo olmayan belgeleri PDF'e basar.
///
/// <para><b>Neden <see cref="IPdfReportService"/> yetmiyor:</b> o, satır–sütun raporu
/// basar. Bordro zarfı, sözleşme ve mutabakat mektubu tablo değil <b>belge</b>: başlık,
/// taraflar, imza yeri ve serbest metin içerirler. Tabloya sıkıştırılmış bir bordro
/// zarfı personele verilebilecek bir evrak değildir.</para>
/// </summary>
public interface IDocumentPdfService
{
    byte[] RenderPayslip(PayslipDocument document);

    byte[] RenderContract(ContractDocument document);

    byte[] RenderReconciliationLetter(ReconciliationLetter letter);

    byte[] RenderLoadPlan(LoadPlanDocument document);

    /// <summary>Fatura PDF'i — müşterinin portaldan indirdiği belge.</summary>
    byte[] RenderInvoice(InvoiceDocument document);

    /// <summary>Teslim kanıtı — imza ve fotoğrafın basılabilir hâli.</summary>
    byte[] RenderProofOfDelivery(ProofOfDeliveryDocument document);
}
