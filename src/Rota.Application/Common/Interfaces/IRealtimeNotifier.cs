namespace Rota.Application.Common.Interfaces;

/// <summary>Gerçek-zamanlı kanal/olay adları — hub ve notifier ortak kullanır.</summary>
public static class RealtimeChannels
{
    public static string Company(Guid id) => $"company:{id:N}";
    public static string Order(Guid id) => $"order:{id:N}";
    public static string Driver(Guid id) => $"driver:{id:N}";
    public static string Vehicle(Guid id) => $"vehicle:{id:N}";

    // İstemci metod adları (client.on(...)).
    public const string DriverLocationChanged = "driver.location_changed";

    /// <summary>
    /// Telematik cihazından gelen araç konumu. Sürücü olayından ayrı tutuluyor: biri
    /// sürücünün telefonundan, diğeri araçtaki cihazdan geliyor ve ikisi aynı anda farklı
    /// yerlerde olabiliyor (sürücü araçtan indiğinde). Tek olayda birleştirmek, haritanın
    /// hangi kaynağı gösterdiğini belirsiz bırakırdı.
    /// </summary>
    public const string VehicleLocationChanged = "vehicle.location_changed";
    public const string OrderActivityChanged = "order.activity_changed";
    public const string OrderAssigned = "order.assigned";

    /// <summary>Sohbete yeni mesaj düştü.</summary>
    public const string ChatMessageReceived = "chat.message_received";

    public static string Conversation(Guid id) => $"conversation:{id:N}";
}

/// <summary>Sürücü konumunun değiştiğini bildiren olay.</summary>
/// <param name="Name">
/// Sürücünün adı. Yük olarak taşınıyor çünkü canlı harita, olayı gönderen sürücüyü ilk
/// yüklemedeki listede bulamayabiliyor (o sırada konumu yoktu ya da sonradan eklendi) —
/// adı olmayınca haritaya isimsiz bir nokta düşüyordu.
/// </param>
public sealed record DriverLocationEvent(
    Guid DriverId, double Longitude, double Latitude, double? Heading, double? Speed, DateTime At, Guid? OrderId,
    string Name);

/// <summary>Araç konumunun değiştiğini bildiren olay.</summary>
/// <param name="At">
/// Cihazın kaydettiği an, sunucunun aldığı an değil. Telematik verisi gecikmeli ve toplu
/// gelebiliyor; alınma zamanını kullanmak, bir saat önce kaydedilmiş bir noktayı haritada
/// taze göstermek olurdu.
/// </param>
public sealed record VehicleLocationEvent(
    Guid VehicleId, double Longitude, double Latitude, double? Heading, double? Speed, DateTime At,
    string Name, string PlateNumber);

public sealed record OrderActivityEvent(
    Guid OrderId, string Status, string? Code, Guid? DriverId, DateTime At);

/// <summary>Sohbet mesajı yayını — panel ve sürücü uygulaması aynı olayı dinler.</summary>
public sealed record ChatMessageEvent(
    Guid ConversationId, Guid MessageId, Guid DriverId, string Author, string Body,
    Guid? OrderId, DateTime SentAt);

/// <summary>
/// Gerçek-zamanlı bildirim soyutlaması (Fleetbase'in SocketCluster yayınlarının karşılığı). Uygulama
/// katmanı bu arayüzü çağırır; SignalR implementasyonu (Api) olayları company/order/driver gruplarına
/// gönderir. En iyi çaba: dinleyici yoksa no-op.
/// </summary>
public interface IRealtimeNotifier
{
    Task DriverLocationChangedAsync(Guid companyId, DriverLocationEvent notification, CancellationToken cancellationToken = default);

    /// <summary>Telematik cihazından gelen araç konumu — canlı haritanın araç katmanı.</summary>
    Task VehicleLocationChangedAsync(Guid companyId, VehicleLocationEvent notification, CancellationToken cancellationToken = default);
    Task OrderActivityChangedAsync(Guid companyId, OrderActivityEvent notification, CancellationToken cancellationToken = default);
    Task OrderAssignedAsync(Guid companyId, OrderActivityEvent notification, CancellationToken cancellationToken = default);

    /// <summary>Sohbet mesajını konuşma, sürücü ve şirket kanallarına yayınlar.</summary>
    Task ChatMessageReceivedAsync(Guid companyId, ChatMessageEvent notification, CancellationToken cancellationToken = default);
}
