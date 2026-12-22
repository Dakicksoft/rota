namespace Rota.Domain.Common;

/// <summary>
/// GİB e-belge numarası.
///
/// <para><b>Biçim değişmez:</b> 3 karakter seri + 4 hane yıl + 9 hane sıra = <b>16
/// karakter</b>. Bu bir tercih değil, şema kuralı: 13 karakterlik bir numarayla
/// gönderilen belge GİB doğrulamasından döner ve hata ancak entegratör yanıtında
/// görülür — yani fatura kesildikten sonra.</para>
///
/// <para>Seri, mükellefin GİB'e bildirdiği koddur; şirkete göre değişir ve
/// yapılandırmadan gelir.</para>
/// </summary>
public static class GibDocumentNumber
{
    /// <summary>Toplam uzunluk (3 + 4 + 9).</summary>
    public const int Length = 16;

    public const int SeriesLength = 3;

    public const int SequenceLength = 9;

    /// <summary>Sıra numarasının alabileceği en büyük değer (9 hane).</summary>
    public const long MaxSequence = 999_999_999;

    /// <summary>Seri belirtilmediğinde kullanılan varsayılan.</summary>
    public const string DefaultInvoiceSeries = "RTA";

    public const string DefaultDespatchSeries = "RTI";

    /// <summary>
    /// Belge numarasını kurar. Seri normalleştirilir (büyük harf, boşluksuz); geçersizse
    /// istisna atılır — geçersiz numarayla belge üretmek, hatayı GİB yanıtına ertelemek
    /// demektir.
    /// </summary>
    public static string Build(string series, int year, long sequence)
    {
        var normalized = NormalizeSeries(series);

        if (!IsValidSeries(normalized))
            throw new ArgumentException(
                $"Belge serisi tam {SeriesLength} harf/rakam olmalı: '{series}'.", nameof(series));

        if (year is < 2000 or > 9999)
            throw new ArgumentOutOfRangeException(nameof(year), "Yıl dört haneli olmalı.");

        if (sequence is < 1 or > MaxSequence)
            throw new ArgumentOutOfRangeException(
                nameof(sequence), $"Sıra numarası 1–{MaxSequence} aralığında olmalı.");

        return $"{normalized}{year:0000}{sequence.ToString().PadLeft(SequenceLength, '0')}";
    }

    /// <summary>Numaranın GİB biçimine uyup uymadığı — gönderim öncesi son kontrol.</summary>
    public static bool IsValid(string? number)
    {
        if (string.IsNullOrWhiteSpace(number) || number.Length != Length) return false;

        var span = number.AsSpan();

        for (var i = 0; i < SeriesLength; i++)
            if (!char.IsAsciiLetterOrDigit(span[i])) return false;

        for (var i = SeriesLength; i < Length; i++)
            if (!char.IsAsciiDigit(span[i])) return false;

        // Yıl alanı makul olmalı: "0000" biçimsel olarak geçer ama belge yılı değildir.
        return int.TryParse(span.Slice(SeriesLength, 4), out var year) && year is >= 2000 and <= 9999;
    }

    /// <summary>Numaradan seriyi ayıklar; biçim bozuksa <c>null</c>.</summary>
    public static string? SeriesOf(string? number) =>
        IsValid(number) ? number![..SeriesLength] : null;

    /// <summary>Numaradan yılı ayıklar; biçim bozuksa <c>null</c>.</summary>
    public static int? YearOf(string? number) =>
        IsValid(number) ? int.Parse(number!.Substring(SeriesLength, 4)) : null;

    /// <summary>Numaradan sıra numarasını ayıklar; biçim bozuksa <c>null</c>.</summary>
    public static long? SequenceOf(string? number) =>
        IsValid(number) ? long.Parse(number![(SeriesLength + 4)..]) : null;

    public static string NormalizeSeries(string? series) =>
        string.IsNullOrWhiteSpace(series)
            ? ""
            : new string(series.Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static bool IsValidSeries(string normalized) =>
        normalized.Length == SeriesLength && normalized.All(char.IsAsciiLetterOrDigit);
}
