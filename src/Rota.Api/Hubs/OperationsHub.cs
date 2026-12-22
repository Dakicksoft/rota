using CleanArchitecture.Blazor.Infrastructure.Extensions;
using Rota.Application.Common.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Rota.Api.Hubs;

/// <summary>
/// Gerçek-zamanlı operasyon hub'ı — Fleetbase'in SocketCluster'ının SignalR karşılığı. Sürücü konumu
/// (<c>driver.location_changed</c>), sipariş durumu (<c>order.activity_changed</c>) ve atama olayları
/// şirket/sipariş/sürücü gruplarına yayınlanır. Bağlantıda kullanıcının şirketine otomatik abone olunur;
/// istemciler ayrıca belirli sipariş/sürücü kanallarına katılabilir.
/// </summary>
[Authorize]
public sealed class OperationsHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (Guid.TryParse(Context.User?.GetCompanyId(), out var companyId))
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeChannels.Company(companyId));

        await base.OnConnectedAsync();
    }

    /// <summary>Belirli bir siparişin canlı kanalına katıl (harita/detay ekranı).</summary>
    public Task JoinOrder(Guid orderId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, RealtimeChannels.Order(orderId));

    public Task LeaveOrder(Guid orderId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, RealtimeChannels.Order(orderId));

    /// <summary>Belirli bir sürücünün canlı konum kanalına katıl.</summary>
    public Task JoinDriver(Guid driverId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, RealtimeChannels.Driver(driverId));

    public Task LeaveDriver(Guid driverId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, RealtimeChannels.Driver(driverId));

    /// <summary>Açık sohbet ekranı yalnızca kendi konuşmasının mesajlarını almalı.</summary>
    public Task JoinConversation(Guid conversationId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, RealtimeChannels.Conversation(conversationId));

    public Task LeaveConversation(Guid conversationId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, RealtimeChannels.Conversation(conversationId));
}
