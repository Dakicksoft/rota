using Rota.Application.Common.Interfaces;

namespace Rota.Tests.TestData;

/// <summary>
/// Testler için sabit saat dilimli şirket saati.
///
/// <para><b>Neden sabit:</b> gerçek uygulama dilimi oturumdaki talepten okuyor ve
/// çözemezse makinenin değil <c>Europe/Istanbul</c>'un saatine düşüyor. Testlerde
/// bunu sabitlemek şart: aksi hâlde PDF çıktısındaki saat, testi çalıştıran makinenin
/// saat dilimine göre değişir ve CI ile geliştirici makinesi farklı sonuç verir.</para>
/// </summary>
public sealed class FixedCompanyClock(string timeZoneId = "Europe/Istanbul") : ICompanyClock
{
    public TimeZoneInfo TimeZone { get; } = Resolve(timeZoneId);

    public DateTime ToCompanyTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZone);

    public string? Format(DateTime? utc, string format) =>
        utc is { } value ? ToCompanyTime(value).ToString(format) : null;

    private static TimeZoneInfo Resolve(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Saat dilimi veritabanı olmayan bir ortamda test yine de çalışsın.
            return TimeZoneInfo.CreateCustomTimeZone("Test/TR", TimeSpan.FromHours(3), "Türkiye", "+03");
        }
    }
}
