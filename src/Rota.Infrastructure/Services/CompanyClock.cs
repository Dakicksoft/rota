using System.Globalization;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using CleanArchitecture.Blazor.Infrastructure.Extensions;

namespace Rota.Infrastructure.Services;

/// <summary>
/// <see cref="ICompanyClock"/> uygulaması. Saat dilimini oturumdaki talepten okur.
///
/// <para><b>Neden talepten, veritabanından değil:</b> bu tip biçimlendirme sırasında
/// çağrılıyor — bir raporun her satırında, bir PDF'in her alanında. Oradan veritabanına
/// gitmek ya senkron sorgu (iş parçacığı bloklar) ya da bütün biçimlendirme yolunu
/// asenkrona çevirmek anlamına gelirdi. <c>CompanyId</c> zaten aynı sebeple talepte
/// duruyor; saat dilimi de girişte oraya yazılıyor.</para>
///
/// <para><b>Sonucu:</b> şirketin saat dilimi değiştirildiğinde kullanıcının bir sonraki
/// girişinde etkili olur — izinlerle aynı davranış.</para>
/// </summary>
public sealed class CompanyClock(
    ICurrentUserAccessor currentUser,
    ILogger<CompanyClock> logger) : ICompanyClock
{
    /// <summary>
    /// Çözülemeyen her durumda kullanılan dilim. Ürün Türkiye pazarı için ve
    /// <c>Company.Timezone</c> varsayılanı da bu; UTC'ye düşmek, saatleri sessizce
    /// üç saat geriye almak olurdu.
    /// </summary>
    public const string FallbackTimeZoneId = "Europe/Istanbul";

    private TimeZoneInfo? _resolved;

    public TimeZoneInfo TimeZone => _resolved ??= Resolve();

    public DateTime ToCompanyTime(DateTime utc)
    {
        // Kind=Unspecified veritabanından okunan her değerde geliyor ve içindeki değer
        // UTC. TimeZoneInfo.ConvertTimeFromUtc Unspecified'ı UTC sayar; Kind=Utc de
        // kabul edilir. Local gelirse önce UTC'ye çevriliyor, aksi hâlde metot atıyor.
        var source = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : utc;

        return TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(source, DateTimeKind.Utc), TimeZone);
    }

    public string? Format(DateTime? utc, string format) =>
        utc is { } value ? ToCompanyTime(value).ToString(format, Turkish) : null;

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private TimeZoneInfo Resolve()
    {
        var id = currentUser.User?.GetCompanyTimeZone();

        if (string.IsNullOrWhiteSpace(id))
            return Fallback();

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Tanınmayan kimlik (ör. Windows'ta ICU yoksa IANA adları çözülmeyebilir).
            // Belge basılmamaktansa varsayılan dilimle basılsın.
            logger.LogWarning(ex, "Şirket saat dilimi çözülemedi: {TimeZoneId}", id);
            return Fallback();
        }
    }

    private static TimeZoneInfo Fallback()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(FallbackTimeZoneId);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Saat dilimi veritabanı hiç yoksa (aşırı ince konteyner imajları) elle
            // sabit +03. Türkiye 2016'dan beri yaz saati uygulamıyor, bu yüzden sabit
            // offset doğru sonucu veriyor.
            return TimeZoneInfo.CreateCustomTimeZone("Rota/TR", TimeSpan.FromHours(3), "Türkiye", "+03");
        }
    }
}
