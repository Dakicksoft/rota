using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.EInvoice;

namespace Rota.Api.Endpoints;

/// <summary>
/// Belgelerin üst bilgisindeki firma kimliği.
///
/// <para>Kaynağı e-fatura ayarları: unvan, VKN ve adres orada zaten resmî değerleriyle
/// duruyor ve belgede görünmesi gereken de o. Ayrı bir "belge başlığı" ayarı, ikisinin
/// zamanla birbirinden ayrılması demekti — unvanını değiştiren şirketin faturası yeni,
/// teslim kanıtı eski adla çıkardı.</para>
///
/// <para>Tek yerde: bordro, sözleşme, mutabakat, fatura ve teslim kanıtı aynı başlığı
/// taşıyor.</para>
/// </summary>
internal static class DocumentIssuers
{
    public static DocumentIssuer From(EInvoiceSettings settings) => new(
        string.IsNullOrWhiteSpace(settings.Title) ? "—" : settings.Title,
        settings.Vkn, settings.TaxOffice,
        string.Join(" ", new[] { settings.Street, settings.District, settings.City }
            .Where(part => !string.IsNullOrWhiteSpace(part))));
}
