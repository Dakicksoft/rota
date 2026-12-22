using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Soğuk zincir sıcaklık ölçümü.
///
/// <para><b>Neden gerekli:</b> frigo müşterisiyle yapılan sözleşmede sıcaklık kaydı
/// <b>kanıt yükümlülüğüdür</b>. Yük bozulduğunda "zincir kırılmadı" iddiasının tek
/// dayanağı bu kayıttır; kayıt yoksa ispat yükü taşıyıcıdadır ve hasar bedeli ödenir.
/// Sistemde tek bir ölçüm bile saklanamıyordu.</para>
///
/// <para>Sıcaklık <b>onda bir derece</b> tam sayı olarak tutulur (−18,5 °C → −185).
/// Ondalık tip para ve ölçüm alanlarında yuvarlama farkı doğurur; proje boyunca aynı
/// tercih (kuruş, binde) uygulanıyor.</para>
/// </summary>
public sealed class TemperatureReading : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    /// <summary>Ölçümün alındığı araç ya da dorse. Soğutma ünitesi dorsededir.</summary>
    public Guid VehicleId { get; private set; }

    /// <summary>İlgili sefer; ölçüm sefer dışı da alınabilir (depoda bekleyen dorse).</summary>
    public Guid? ManifestId { get; private set; }

    /// <summary>Çok bölmeli araçta bölme numarası; tek bölmede 1.</summary>
    public int Compartment { get; private set; } = 1;

    /// <summary>Ölçülen sıcaklık, onda bir derece (−185 = −18,5 °C).</summary>
    public int TemperatureDeciC { get; private set; }

    public DateTime RecordedAt { get; private set; }

    /// <summary>Ölçümün kaynağı — cihaz kimliği ya da "manual".</summary>
    public string Source { get; private set; } = "manual";

    /// <summary>
    /// Ölçüm sırasında geçerli olan alt/üst sınır (onda bir derece). Sınırlar sonradan
    /// değişse bile <b>o anda neyin ihlal sayıldığı</b> kayıtta durmalı; aksi hâlde
    /// geçmiş ölçümler bugünkü sınıra göre yeniden yorumlanır.
    /// </summary>
    public int? MinAllowedDeciC { get; private set; }

    public int? MaxAllowedDeciC { get; private set; }

    private TemperatureReading() { }

    public static TemperatureReading Create(
        Guid vehicleId, int temperatureDeciC, DateTime recordedAt,
        Guid? manifestId = null, int compartment = 1, string? source = null,
        int? minAllowedDeciC = null, int? maxAllowedDeciC = null)
    {
        if (vehicleId == Guid.Empty)
            throw new ArgumentException("Araç kimliği zorunlu.", nameof(vehicleId));

        return new TemperatureReading
        {
            VehicleId = vehicleId,
            ManifestId = manifestId,
            Compartment = Math.Max(1, compartment),
            TemperatureDeciC = temperatureDeciC,
            RecordedAt = recordedAt,
            Source = string.IsNullOrWhiteSpace(source) ? "manual" : source.Trim(),
            MinAllowedDeciC = minAllowedDeciC,
            MaxAllowedDeciC = maxAllowedDeciC,
        };
    }

    /// <summary>Ölçüm o anki sınırların dışında mı — soğuk zincir kırılmış sayılır.</summary>
    public bool IsOutOfRange =>
        (MinAllowedDeciC is { } min && TemperatureDeciC < min)
        || (MaxAllowedDeciC is { } max && TemperatureDeciC > max);

    /// <summary>Görüntüleme için derece (−18,5).</summary>
    public decimal Celsius => TemperatureDeciC / 10m;

    /// <summary>Dereceyi onda bir tam sayıya çevirir.</summary>
    public static int ToDeci(decimal celsius) =>
        (int)Math.Round(celsius * 10m, MidpointRounding.AwayFromZero);
}
