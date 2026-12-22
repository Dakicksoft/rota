namespace Rota.ClientApp.Services;

/// <summary>
/// Tarayıcının doğrudan izlediği <b>mutlak</b> API bağlantıları.
///
/// <para><b>Neden ayrı bir yardımcı:</b> bu adresler bir <c>&lt;a href&gt;</c>'e konuyor ve
/// tarayıcı onları HttpClient'ın taban adresine göre değil <i>sayfanın kaynağına</i> göre
/// çözüyor. Uygulama ile API ayrı kökte durduğu için göreli bırakılan bağlantı API'ye değil
/// uygulamanın kendi alan adına gider.</para>
///
/// <para>Oradaki sonuç yola göre değişiyor ve ikisi de kötü: uzantısız yolda SPA yedeği
/// devreye girip <c>200</c> ile boş uygulama kabuğu döner — sekme açılır, hata görünmez,
/// kullanıcı düğmenin "çalışmadığını" sanır; <c>letter.pdf</c> gibi uzantılı yolda ise
/// statik dosya işleyicisi <c>404</c> verir.</para>
///
/// <para>Aynı hata bir kez dosya indirmede yaşanıp düzeltilmişti, ama üç PDF düğmesi eski
/// hâlinde kaldığı için sessizce bozuktu. Adres kurma tek yere alındı ki dördüncü düğme
/// aynı tuzağa düşmesin.</para>
///
/// <para>Çerez sorun değil: API ve uygulama aynı kayıtlı alan altında ve oturum çerezi
/// <c>SameSite=Lax</c>, dolayısıyla üst düzey gezinmede gönderiliyor.</para>
/// </summary>
public sealed class ApiLinkService(IHttpClientFactory httpClientFactory)
{
    private Uri? BaseAddress => httpClientFactory.CreateClient("apiservice").BaseAddress;

    /// <summary>Sözleşme nüshası (PDF).</summary>
    public string ContractPdf(Guid id) => Absolute($"/int/v1/contracts/{id}/pdf");

    /// <summary>Ücret pusulası (PDF).</summary>
    public string PayslipPdf(Guid id) => Absolute($"/int/v1/payroll/payslips/{id}/pdf");

    /// <summary>Mutabakat mektubu (PDF).</summary>
    public string ReconciliationLetterPdf(Guid id) =>
        Absolute($"/int/v1/reconciliations/{id}/letter.pdf");

    /// <summary>Yüklenmiş dosyanın indirme bağlantısı.</summary>
    public string FileDownload(Guid id) => Absolute($"/int/v1/files/{id}/download");

    /// <summary>Siparişin teslim kanıtı belgesi (PDF).</summary>
    public string OrderProofsPdf(Guid orderId) => Absolute($"/int/v1/orders/{orderId}/proofs/pdf");

    /// <summary>
    /// Göreli yolu API tabanıyla mutlaklaştırır.
    ///
    /// <para>Taban adres yapılandırmadan geliyor; yoksa göreli adrese düşülüyor. Yanlış bir
    /// mutlak adres uydurmaktansa göreli kalmak yeğ: en azından yapılandırma hatası olduğu
    /// belli olur.</para>
    /// </summary>
    public string Absolute(string relative) =>
        BaseAddress is { } baseAddress ? new Uri(baseAddress, relative).ToString() : relative;
}
