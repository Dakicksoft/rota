namespace Rota.ClientApp.Components.Dialogs;

/// <summary>
/// <see cref="AssignOrderDialog"/>'un döndürdüğü seçim.
///
/// <para>İkisi birlikte taşınıyor çünkü sunucu ikisini birlikte yazıyor: <c>Order.Assign</c>
/// her iki alanı da olduğu gibi üzerine yazdığı için "yalnızca sürücüyü değiştir" diye bir
/// çağrı yok. Boş değer, o alanın kaldırılması demek.</para>
/// </summary>
public sealed record AssignSelection(Guid? DriverId, Guid? VehicleId);
