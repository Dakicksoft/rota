using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Sürücü–operasyon sohbeti ─────────────────────────────────────────────────
// Yazar sunucudaki enum adıyla string olarak taşınır.
public sealed record ConversationDto(
    Guid Id, string PublicId, Guid DriverId, string? DriverName, Guid? OrderId,
    string? Subject, DateTime? LastMessageAt, string? LastMessagePreview,
    int UnreadByOperations, int UnreadByDriver, bool IsClosed, DateTime? Created);

public sealed record ConversationMessageDto(
    Guid Id, Guid ConversationId, string Author, string AuthorLabel, Guid? AuthorUserId,
    Guid? OrderId, string Body, Guid? AttachmentFileId,
    double? Latitude, double? Longitude, DateTime SentAt);

public sealed class ConversationService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<ConversationDto>?> GetAsync(
        bool openOnly = true, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<ConversationDto>>(
            $"/int/v1/conversations?openOnly={(openOnly ? "true" : "false")}", ct);

    public async Task<List<ConversationMessageDto>?> GetMessagesAsync(
        Guid conversationId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<ConversationMessageDto>>(
            $"/int/v1/conversations/{conversationId}/messages", ct);

    public async Task<ConversationMessageDto?> SendAsync(
        Guid driverId, string body, Guid? orderId = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/drivers/{driverId}/messages", new
        {
            body, author = "Operations", orderId,
            attachmentFileId = (Guid?)null, latitude = (double?)null, longitude = (double?)null,
        }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<ConversationMessageDto>(ct)
            : null;
    }

    public async Task<bool> MarkReadAsync(Guid conversationId, CancellationToken ct = default) =>
        (await Http.PostAsync(
            $"/int/v1/conversations/{conversationId}/read?reader=Operations", null, ct)).IsSuccessStatusCode;

    public async Task<bool> SetClosedAsync(
        Guid conversationId, bool closed, CancellationToken ct = default) =>
        (await Http.PutAsync(
            $"/int/v1/conversations/{conversationId}/closed?closed={(closed ? "true" : "false")}",
            null, ct)).IsSuccessStatusCode;
}
