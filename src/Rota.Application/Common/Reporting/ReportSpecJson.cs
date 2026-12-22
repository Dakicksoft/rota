using System.Text.Json;

namespace Rota.Application.Common.Reporting;

/// <summary>
/// Tarifin JSON gösterimi.
///
/// <para>Tek yerde tanımlı: tarif hem istemciye gidiyor, hem kaydedilen raporda saklanıyor,
/// hem de asistan turundan geri dönüyor. Üç yerde üç ayrı ayar, kaydedilen bir raporun
/// yeniden okunamaması demek olurdu.</para>
/// </summary>
public static class ReportSpecJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize(ReportSpec spec) => JsonSerializer.Serialize(spec, Options);

    /// <summary>
    /// Tarifi JSON <b>nesnesi</b> olarak verir.
    ///
    /// <para>Yanıtta dize taşımak, istemci onu olduğu gibi geri gönderdiğinde uçta bir nesne
    /// değil dize üretiyordu ve tarif çözülemiyordu. Telde tek bir biçim var: nesne.</para>
    /// </summary>
    public static JsonElement ToElement(ReportSpec spec) => JsonSerializer.SerializeToElement(spec, Options);

    /// <summary>Bozuk ya da eksik JSON <c>null</c> döner — çağıran anlamlı bir hata üretsin.</summary>
    public static ReportSpec? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            var spec = JsonSerializer.Deserialize<ReportSpec>(json, Options);
            return string.IsNullOrWhiteSpace(spec?.Dataset) ? null : spec;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
