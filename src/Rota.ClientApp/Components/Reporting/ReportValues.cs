using System.Globalization;
using System.Text.Json;
using Rota.ClientApp.Services.FleetOps;

namespace Rota.ClientApp.Components.Reporting;

/// <summary>
/// Rapor hücrelerinin okunması ve biçimlenmesi.
///
/// <para><b>Ölçek dönüşümü burada:</b> sunucu ham değeri gönderir (para kuruş, miktar binde,
/// mesafe metre, süre saniye) ve ne olduğunu sütun türüyle söyler. Dönüşümü tek yerde
/// yapmak, aynı sayının tabloda TL grafikte kuruş görünmesini engelliyor.</para>
/// </summary>
public static class ReportValues
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Hücrenin sayısal değeri — sayı değilse <c>null</c>.</summary>
    public static decimal? Number(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) ? number : null;

    public static DateTime? Date(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && value.TryGetDateTime(out var date) ? date : null;

    public static string? Text(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Grafiğe giden değer — gösterim ölçeğine çevrilmiş hâli.</summary>
    public static double Scaled(JsonElement value, string kind)
    {
        var number = Number(value);
        if (number is null) return 0;

        return (double)(kind switch
        {
            "Money" => number.Value / 100m,
            "Quantity" => number.Value / 1000m,
            "Distance" => number.Value / 1000m,
            "Duration" => number.Value / 3600m,
            _ => number.Value,
        });
    }

    /// <summary>Tabloda görünen metin. Boş hücre çizgi ile gösterilir — sıfırla karışmasın.</summary>
    public static string Format(JsonElement value, string kind)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return "—";

        if (kind == "Date")
            return Date(value)?.ToString("dd.MM.yyyy", Turkish) ?? Text(value) ?? "—";

        var number = Number(value);
        if (number is null)
        {
            var text = Text(value);
            return string.IsNullOrWhiteSpace(text) ? "—" : text;
        }

        return kind switch
        {
            "Money" => $"{number.Value / 100m:N2} ₺",
            "Quantity" => (number.Value / 1000m).ToString("N2", Turkish),
            "Distance" => $"{number.Value / 1000m:N1} km",
            "Duration" => FormatDuration(number.Value),
            "Percent" => $"%{number.Value.ToString("N1", Turkish)}",
            _ => number.Value == Math.Truncate(number.Value)
                ? number.Value.ToString("N0", Turkish)
                : number.Value.ToString("N2", Turkish),
        };
    }

    /// <summary>Süre saniye tutulur; bir saatin altındaki değeri "0,0 saat" diye yazmak okunmuyor.</summary>
    private static string FormatDuration(decimal seconds)
    {
        var minutes = seconds / 60m;
        return minutes < 60
            ? $"{minutes:N0} dk"
            : $"{seconds / 3600m:N1} saat";
    }

    /// <summary>Ölçü sütununun birim eki — grafik başlığında ve eksen etiketinde kullanılır.</summary>
    public static string Unit(string kind) => kind switch
    {
        "Money" => "₺",
        "Distance" => "km",
        "Duration" => "saat",
        "Percent" => "%",
        _ => "",
    };

    /// <summary>Grafiğin etiket sütunu: zaman ekseni varsa o, yoksa ilk kategorik sütun.</summary>
    public static int LabelColumn(ReportResultDto result)
    {
        var columns = result.SafeColumns;
        var date = columns.FindIndex(c => c.Kind == "Date");
        return date >= 0 ? date : columns.FindIndex(c => !c.IsMeasure);
    }

    /// <summary>Eksen etiketi. Uzun müşteri adları ekseni okunmaz hâle getirdiği için kısaltılır.</summary>
    public static string Label(JsonElement value, string kind, int maxLength = 18)
    {
        var text = Format(value, kind);
        return text.Length <= maxLength ? text : text[..(maxLength - 1)] + "…";
    }
}
