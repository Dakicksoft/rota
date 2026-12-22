namespace Rota.Domain.Enums;

/// <summary>Araç operasyonel durumu.</summary>
public enum VehicleStatus
{
    /// <summary>Müsait — göreve atanabilir.</summary>
    Available = 0,

    /// <summary>Yolda — aktif bir sevkiyatta.</summary>
    EnRoute = 1,

    /// <summary>Görev dışı.</summary>
    OffDuty = 2,

    /// <summary>Bakımda.</summary>
    Maintenance = 3,

    /// <summary>
    /// Kullanımdan kalktı — satıldı, hurdaya ayrıldı ya da filodan çıkarıldı.
    ///
    /// <para>Aracın "pasif" hâli budur. Geçmişi olan araç silinemediği için (sefer, bakım,
    /// yakıt kayıtları ona bakıyor) filodan çıkarmanın yolu bu durum. <c>OffDuty</c>'den
    /// farkı kalıcı olması: o vardiya dışını anlatır, bu aracın artık dönmeyeceğini.</para>
    /// </summary>
    Retired = 4,
}
