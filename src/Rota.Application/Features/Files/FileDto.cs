namespace Rota.Application.Features.Files;

/// <summary>Dosya meta verisi + erişim URL'si (sır/depolama-anahtarı içermez).</summary>
/// <param name="Url">
/// İçeriğe erişim adresi. Depo kısa ömürlü imzalı adres üretebiliyorsa o; üretemiyorsa
/// kimlik doğrulamalı indirme ucu. <b>Her iki durumda da public bir dosya yolu değildir.</b>
/// </param>
public sealed record FileDto(
    Guid Id, string OriginalName, string ContentType, long Size, string Type, string Url,
    string? Caption, DateTime? Created)
{
    /// <summary>Kimlik doğrulamalı indirme ucu — imzalı adres üretilemediğinde kullanılır.</summary>
    public static string DownloadRoute(Guid id) => $"/int/v1/files/{id}/download";
}
