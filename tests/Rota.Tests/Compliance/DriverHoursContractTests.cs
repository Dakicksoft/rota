using System.Text.Json;
using Rota.Application.Features.Compliance;
using Rota.Domain.Compliance;

namespace Rota.Tests.Compliance;

/// <summary>
/// Mobil uygulamanın <c>GET /driver/v1/hours</c> cevabından okuduğu alanlar.
///
/// <para><b>Neden ayrı test:</b> mobil proje kendi <c>DriverHours</c> kaydını tutuyor ve
/// yalnızca ihtiyacı olan alanları çözümlüyor. Sunucudaki bir alan adı değişirse çözümleme
/// hata vermez — alan sessizce varsayılan değerinde kalır. Sürücü o zaman "0dk kaldı" ya da
/// "sürebilirsiniz" gibi <b>yanlış ama inandırıcı</b> bir sayı görür; süreyi kendi beyanına
/// göre yöneten sürücü için bu, sınırı bilmeden aşmak demek.</para>
///
/// <para>Test projesi MAUI projesine başvuramıyor; bu yüzden mobil kaydın şekli aşağıda
/// birebir kopyalanmış. <see cref="MobileDriverHours"/> değişirse
/// <c>Rota.Mobile/Services/DriverModels.cs</c> içindeki <c>DriverHours</c> de değişmeli.</para>
/// </summary>
[TestFixture]
public sealed class DriverHoursContractTests
{
    /// <summary>Rota.Mobile/Services/DriverModels.cs → <c>DriverHours</c> ile aynı şekil.</summary>
    private sealed record MobileDriverHours(
        int ContinuousDrivingMinutes, int ShiftDrivingMinutes, int DailyLimitMinutes,
        int WeeklyDrivingMinutes, int DutyWindowMinutes,
        bool BreakDue, bool DailyRestDue, bool CanDrive,
        int MinutesUntilBreak, int MinutesRemaining, string? BlockReason);

    private static readonly DateTime Monday = new(2026, 6, 8, 6, 0, 0, DateTimeKind.Utc);

    private static readonly JsonSerializerOptions Wire = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Sunucunun ürettiği cevabı mobilin okuduğu şekle çözümler.</summary>
    private static MobileDriverHours RoundTrip(DrivingHoursStatus status)
    {
        var json = JsonSerializer.Serialize(GetDriverHoursHandler.Map(status), Wire);

        return JsonSerializer.Deserialize<MobileDriverHours>(json, Wire)!;
    }

    private static DrivingHoursStatus Evaluate(params DutySegment[] segments)
    {
        var end = segments.Max(s => s.End);

        return DrivingHours.Evaluate(Guid.CreateVersion7(), segments, end);
    }

    [Test]
    public void Surebilen_surucunun_sayilari_mobile_dogru_gecer()
    {
        var status = Evaluate(new DutySegment(DutyActivity.Driving, Monday, Monday.AddMinutes(200)));

        var mobile = RoundTrip(status);

        Assert.Multiple(() =>
        {
            Assert.That(mobile.CanDrive, Is.True);
            Assert.That(mobile.ContinuousDrivingMinutes, Is.EqualTo(200));
            Assert.That(mobile.ShiftDrivingMinutes, Is.EqualTo(200));
            Assert.That(mobile.DailyLimitMinutes, Is.EqualTo(600));
            Assert.That(mobile.WeeklyDrivingMinutes, Is.EqualTo(200));
            Assert.That(mobile.DutyWindowMinutes, Is.EqualTo(200));
            Assert.That(mobile.MinutesUntilBreak, Is.EqualTo(70));
            Assert.That(mobile.MinutesRemaining, Is.EqualTo(70), "en dar sınır mola");
            Assert.That(mobile.BreakDue, Is.False);
            Assert.That(mobile.DailyRestDue, Is.False);
            Assert.That(mobile.BlockReason, Is.Null);
        });
    }

    [Test]
    public void Engelli_surucude_gerekce_mobile_gecer()
    {
        // Kesintisiz 4,5 saat: sürücü durmak zorunda ve gerekçeyi telefonunda görmeli.
        var status = Evaluate(new DutySegment(DutyActivity.Driving, Monday, Monday.AddMinutes(270)));

        var mobile = RoundTrip(status);

        Assert.Multiple(() =>
        {
            Assert.That(mobile.CanDrive, Is.False);
            Assert.That(mobile.BreakDue, Is.True);
            Assert.That(mobile.MinutesRemaining, Is.Zero);
            Assert.That(mobile.BlockReason, Does.Contain("45 dakikalık mola"));
        });
    }

    [Test]
    public void Gunluk_dinlenme_gerekcesi_mobile_gecer()
    {
        // 25 saatlik vardiya: sürüş sınırı içinde ama 24 saatlik dönem doldu.
        var status = Evaluate(
            new DutySegment(DutyActivity.Driving, Monday, Monday.AddMinutes(270)),
            new DutySegment(DutyActivity.Rest, Monday.AddMinutes(270), Monday.AddMinutes(315)),
            new DutySegment(DutyActivity.OtherWork, Monday.AddMinutes(315), Monday.AddMinutes(1_500)));

        var mobile = RoundTrip(status);

        Assert.Multiple(() =>
        {
            Assert.That(mobile.DailyRestDue, Is.True);
            Assert.That(mobile.CanDrive, Is.False);
            Assert.That(mobile.DutyWindowMinutes, Is.EqualTo(1_500));
            Assert.That(mobile.BlockReason, Does.Contain("24 saatlik dönem"));
        });
    }
}
