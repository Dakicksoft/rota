using Rota.Domain.Enums;

namespace Rota.Application.Common.Interfaces;

/// <summary>Yeni üretilen tam API anahtarı ve saklanacak parçaları (tam anahtar bir kez döner).</summary>
public sealed record GeneratedApiKey(string FullKey, string Prefix, byte[] Hash);

/// <summary>API anahtarı üretimi ve özetleme. Anahtarlar yüksek-entropili olduğundan hızlı bir
/// özet (SHA-256) yeterlidir (parola gibi yavaş hash gerekmez).</summary>
public interface IApiKeyService
{
    /// <summary>Verilen ortam için yeni bir tam anahtar (<c>rota_{env}_{secret}</c>) + ön ek + hash üretir.</summary>
    GeneratedApiKey Generate(ApiKeyEnvironment environment);

    /// <summary>Sunulan tam anahtarın, arama için kullanılan SHA-256 özetini hesaplar.</summary>
    byte[] ComputeHash(string presentedKey);
}
