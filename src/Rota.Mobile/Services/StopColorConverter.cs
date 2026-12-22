using System.Globalization;

namespace Rota.Mobile.Services;

/// <summary>
/// Durak türünü renge çevirir: alım mavi, teslim amber — konsol haritasındaki durak
/// işaretçileriyle aynı renkler. Sürücü ve dispeç telefonda konuşurken aynı şeyi görmeli.
///
/// <para>Uğranmış durak gri: sürücünün gözü kalan işe gitmeli, bitmiş durak listede
/// yalnızca kayıt olarak duruyor.</para>
/// </summary>
public sealed class StopColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DriverStop stop) return Colors.Gray;

        // Beyaz yazılı rozet: düz amber üstünde kontrast yetmiyordu, koyu tonu kullanılıyor.
        var key = stop.IsVisited ? "Secondary" : stop.IsPickup ? "Info" : "WarningStrong";

        return Application.Current?.Resources.TryGetValue(key, out var color) == true
            ? color
            : Colors.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("Renkten durağa dönüş yok.");
}
