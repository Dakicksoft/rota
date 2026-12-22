using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Cihazdan gelen tek konum noktası.</summary>
/// <param name="Plate">Araç plakası — cihaz genelde iç kimliği değil plakayı bilir.</param>
/// <param name="OdometerKm">Sayaç değeri; km bazlı bakım planını besler.</param>
public sealed record PositionPoint(
    string Plate, double Latitude, double Longitude, DateTime RecordedAt,
    double? Speed = null, double? Heading = null, int? OdometerKm = null);

/// <summary>Cihazdan gelen tek sıcaklık ölçümü.</summary>
public sealed record TemperaturePoint(
    string Plate, decimal Celsius, DateTime RecordedAt, int Compartment = 1);

/// <summary>Toplu alımın sonucu.</summary>
/// <param name="Rejected">Reddedilen noktalar ve gerekçeleri.</param>
public sealed record IngestResult(
    int Accepted, int Rejected, IReadOnlyList<string> Errors)
{
    public static IngestResult Empty { get; } = new(0, 0, []);
}

/// <summary>
/// Telematik alım kanalı.
///
/// <para><b>Neden gerekli:</b> konum, geofence ve harita altyapısı hazırdı ama besleyecek
/// tek kaynak henüz yazılmamış mobil uygulamaydı. Türkiye'de filolarda araç takip cihazı
/// fiilen standart; cihazın veriyi bırakabileceği bir uç olmadan altyapı boş çalışıyor.</para>
///
/// <para>Uçlar <b>toplu</b> kabul eder: cihazlar bağlantı koptuğunda biriktirip topluca
/// gönderir. Tek tek kabul eden bir uç, kapsama dışından dönen aracın yüzlerce isteğine
/// dönüşürdü.</para>
///
/// <para>Kimlik plakayla kurulur: cihaz Rota'nın iç kimliklerini bilmez, plakayı bilir.</para>
/// </summary>
public interface ITelematicsService
{
    /// <summary>
    /// Konum noktalarını alır. Bilinmeyen plaka reddedilir ama <b>tur durmaz</b>:
    /// tek hatalı nokta yüzünden yüz doğru noktayı düşürmek, iz kaybı demektir.
    /// </summary>
    Task<IngestResult> IngestPositionsAsync(
        IReadOnlyList<PositionPoint> points, CancellationToken ct = default);

    /// <summary>
    /// Sıcaklık ölçümlerini alır. Sınırlar ölçüm anında geçerli olan sefer koşullarından
    /// alınıp kayda yazılır; sonradan değişen sınır geçmiş ölçümleri yeniden yorumlamaz.
    /// </summary>
    Task<IngestResult> IngestTemperaturesAsync(
        IReadOnlyList<TemperaturePoint> points, CancellationToken ct = default);

    /// <summary>Bir seferin sıcaklık kaydı — sözleşmesel kanıt.</summary>
    Task<IReadOnlyList<TemperatureReading>> ManifestReadingsAsync(
        Guid manifestId, CancellationToken ct = default);
}

/// <summary>Vadesi gelen bakım satırı.</summary>
public sealed record MaintenanceDueItem(
    Guid PlanId, Guid VehicleId, string VehiclePlate, string Name,
    string Due, int? KmRemaining, int? DaysRemaining, int? DueAtKm, DateOnly? DueOn);

/// <summary>
/// Km ve süre bazlı periyodik bakım planı.
///
/// <para>Periyodik bakımı takvimde tutmak atlanan bakım demektir; atlanan yağ bakımı
/// motor, atlanan fren bakımı kaza.</para>
/// </summary>
public interface IMaintenancePlanService
{
    Task<MaintenancePlan> CreateAsync(
        Guid vehicleId, string name, int intervalKm = 0, int intervalDays = 0,
        int lastServiceKm = 0, DateOnly? lastServiceOn = null, CancellationToken ct = default);

    Task<IReadOnlyList<MaintenancePlan>> ListAsync(
        Guid? vehicleId = null, CancellationToken ct = default);

    /// <summary>Vadesi gelen ve yaklaşan bakımlar; en acili başta.</summary>
    Task<IReadOnlyList<MaintenanceDueItem>> DueAsync(CancellationToken ct = default);

    /// <summary>Bakımı yapıldı olarak işaretler ve sayacı sıfırlar.</summary>
    Task<bool> RecordServiceAsync(
        Guid planId, int atKm, DateOnly? on = null, CancellationToken ct = default);
}
