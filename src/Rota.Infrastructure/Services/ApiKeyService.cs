using System.Security.Cryptography;
using System.Text;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Services;

/// <inheritdoc />
public sealed class ApiKeyService : IApiKeyService
{
    private const string Brand = "rota";
    private const int SecretBytes = 32;   // 256-bit entropi
    private const int PrefixLength = 20;  // gösterim/tanıma ön eki uzunluğu

    public GeneratedApiKey Generate(ApiKeyEnvironment environment)
    {
        var env = environment == ApiKeyEnvironment.Live ? "live" : "test";
        var secret = Base64UrlEncode(RandomNumberGenerator.GetBytes(SecretBytes));
        var fullKey = $"{Brand}_{env}_{secret}";
        var prefix = fullKey.Length <= PrefixLength ? fullKey : fullKey[..PrefixLength];

        return new GeneratedApiKey(fullKey, prefix, ComputeHash(fullKey));
    }

    public byte[] ComputeHash(string presentedKey) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(presentedKey));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
