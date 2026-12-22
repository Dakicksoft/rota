using Rota.Api.Hubs;
using Rota.Application.Common.Interfaces;
using Microsoft.AspNetCore.SignalR;

namespace Rota.Api.Realtime;

/// <summary><see cref="IRealtimeNotifier"/>'ın SignalR implementasyonu — olayları
/// <see cref="OperationsHub"/> üzerinden company/order/driver gruplarına yayınlar.</summary>
public sealed class SignalRRealtimeNotifier(IHubContext<OperationsHub> hub) : IRealtimeNotifier
{
    public Task DriverLocationChangedAsync(Guid companyId, DriverLocationEvent notification, CancellationToken cancellationToken = default)
    {
        var tasks = new List<Task>(3)
        {
            hub.Clients.Group(RealtimeChannels.Company(companyId))
                .SendAsync(RealtimeChannels.DriverLocationChanged, notification, cancellationToken),
            hub.Clients.Group(RealtimeChannels.Driver(notification.DriverId))
                .SendAsync(RealtimeChannels.DriverLocationChanged, notification, cancellationToken),
        };
        if (notification.OrderId is { } orderId)
            tasks.Add(hub.Clients.Group(RealtimeChannels.Order(orderId))
                .SendAsync(RealtimeChannels.DriverLocationChanged, notification, cancellationToken));

        return Task.WhenAll(tasks);
    }

    public Task VehicleLocationChangedAsync(Guid companyId, VehicleLocationEvent notification, CancellationToken cancellationToken = default) =>
        Task.WhenAll(
            hub.Clients.Group(RealtimeChannels.Company(companyId))
                .SendAsync(RealtimeChannels.VehicleLocationChanged, notification, cancellationToken),
            hub.Clients.Group(RealtimeChannels.Vehicle(notification.VehicleId))
                .SendAsync(RealtimeChannels.VehicleLocationChanged, notification, cancellationToken));

    public Task OrderActivityChangedAsync(Guid companyId, OrderActivityEvent notification, CancellationToken cancellationToken = default) =>
        BroadcastOrder(companyId, RealtimeChannels.OrderActivityChanged, notification, cancellationToken);

    public Task OrderAssignedAsync(Guid companyId, OrderActivityEvent notification, CancellationToken cancellationToken = default) =>
        BroadcastOrder(companyId, RealtimeChannels.OrderAssigned, notification, cancellationToken);

    public Task ChatMessageReceivedAsync(Guid companyId, ChatMessageEvent notification, CancellationToken cancellationToken = default)
    {
        // Üç kanal: konuşmayı açık tutan panel, sürücünün kendi kanalı ve genel şirket
        // kanalı (rozet sayacı için).
        var tasks = new List<Task>(3)
        {
            hub.Clients.Group(RealtimeChannels.Conversation(notification.ConversationId))
                .SendAsync(RealtimeChannels.ChatMessageReceived, notification, cancellationToken),
            hub.Clients.Group(RealtimeChannels.Driver(notification.DriverId))
                .SendAsync(RealtimeChannels.ChatMessageReceived, notification, cancellationToken),
            hub.Clients.Group(RealtimeChannels.Company(companyId))
                .SendAsync(RealtimeChannels.ChatMessageReceived, notification, cancellationToken),
        };

        return Task.WhenAll(tasks);
    }

    private Task BroadcastOrder(Guid companyId, string eventName, OrderActivityEvent notification, CancellationToken cancellationToken)
    {
        var tasks = new List<Task>(2)
        {
            hub.Clients.Group(RealtimeChannels.Company(companyId)).SendAsync(eventName, notification, cancellationToken),
            hub.Clients.Group(RealtimeChannels.Order(notification.OrderId)).SendAsync(eventName, notification, cancellationToken),
        };
        return Task.WhenAll(tasks);
    }
}
