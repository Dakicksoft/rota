using System.Globalization;

namespace Rota.Mobile.Services;

/// <summary>
/// Mesaj baloncuğunu yazana göre yaslar: sürücünün kendi mesajı sağa, operasyonunki sola.
///
/// <para>Yaslama, kimin yazdığını etiketi okumadan anlatıyor — araç içinde bakılan bir
/// ekranda okunacak metin kadar önemli.</para>
/// </summary>
public sealed class BubbleAlignConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? LayoutOptions.End : LayoutOptions.Start;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("Yaslamadan yazara dönüş yok.");
}

/// <summary>
/// Baloncuk zemini. Kendi mesajı vurgulu, karşı taraf nötr.
///
/// <para>Renkler tema sözlüğünden okunuyor; sabit değer yazmak koyu temada okunmaz bir
/// baloncuk bırakırdı.</para>
/// </summary>
public sealed class BubbleColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value is true ? "AccentLight" : "Divider";

        return Application.Current?.Resources.TryGetValue(key, out var color) == true
            ? color
            : Colors.LightGray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("Renkten yazara dönüş yok.");
}
