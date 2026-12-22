using System.Linq.Expressions;
using Rota.Domain.Entities;

using Rota.Domain.Common;

namespace Rota.Application.Features.Drivers;

/// <summary>Sürücü bilgisi.</summary>
/// <param name="HasAccount">
/// Sürücünün mobil uygulamaya girebileceği bir hesabı var mı. Kullanıcı kimliğinin kendisi
/// dışarı verilmiyor: konsolun bu bilgiyle yapacağı tek şey "hesap aç" ile "parolayı sıfırla"
/// arasında seçim yapmak.
/// </param>
/// <param name="Online">
/// Türetilmiş: sürücü uygulamasından son isteğin üzerinden <see cref="Driver.OnlineWindow"/>
/// kadar süre geçmemişse doğru. Saklanan bayrak okunmuyor — o alan yalnızca seed tarafından
/// yazıldığı için gerçek sürücüler kalıcı çevrimdışı, demo kayıtları kalıcı çevrimiçi görünüyordu.
/// </param>
/// <param name="LastSeenAt">
/// Son isteğin zamanı. Ekranda ayrıca gösteriliyor: hiç bağlanmamış bir sürücüyle beş dakika
/// önce bağlanmış bir sürücü yalnızca "çevrimdışı" rozetiyle ayırt edilemiyordu.
/// </param>
public sealed record DriverDto(
    Guid Id, string PublicId, string Name, string? Phone, string? Email, string? DriversLicenseNumber,
    Guid? VehicleId, Guid? VendorId, Guid? CurrentJobId, string Status, bool Online,
    double? Longitude, double? Latitude, DateTime? LocationUpdatedAt, DateTime? Created,
    bool HasAccount = false, DateTime? LastSeenAt = null)
{
    public string StatusLabel => StatusLabels.Driver(Status);
}

internal static class DriverProjections
{
    /// <summary>
    /// Çevrimiçilik eşiği. İfade ağacı olduğu için <c>DateTime.UtcNow</c> burada yakalanamaz —
    /// projeksiyon, eşiği dışarıdan alan bir üretici hâline getirildi.
    /// </summary>
    public static Expression<Func<Driver, DriverDto>> ToDtoAt(DateTime onlineSince) => d => new DriverDto(
        d.Id, d.PublicId, d.Name, d.Phone, d.Email, d.DriversLicenseNumber,
        d.VehicleId, d.VendorId, d.CurrentJobId, d.Status,
        d.LastSeenAt != null && d.LastSeenAt >= onlineSince,
        d.Location != null ? d.Location.X : (double?)null,
        d.Location != null ? d.Location.Y : (double?)null,
        d.LocationUpdatedAt, d.Created,
        d.UserId != null, d.LastSeenAt);
}
