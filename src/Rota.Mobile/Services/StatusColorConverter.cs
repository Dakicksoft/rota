using System.Globalization;

namespace Rota.Mobile.Services;

/// <summary>
/// Sipariş durumunu renge çevirir.
///
/// <para>Renkler konsoldakiyle aynı anlamı taşıyor: sürücü dispeçle telefonda konuşurken
/// iki taraf aynı şeyi görmeli. Konsolda "sarı" olan bir iş burada da sarı.</para>
///
/// <para>Bilinmeyen durum gri dönüyor — uydurulmuş bir renk, olmayan bir anlam
/// öğretirdi.</para>
/// </summary>
public sealed class StatusColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value as string switch
        {
            "completed" or "picked_up" => "Success",
            "canceled" => "Error",
            "dispatched" or "started" => "Info",
            "accepted" or "preparing" or "ready" => "WarningStrong",
            _ => "Secondary",
        };

        return Application.Current?.Resources.TryGetValue(key, out var color) == true
            ? color
            : Colors.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("Renkten duruma dönüş yok.");
}
