using System.Security.Cryptography;

namespace Rota.Domain.Common;

/// <summary>
/// İnsan-okur genel kimlik üretir: <c>{prefix}_{rastgele}</c> (Fleetbase <c>public_id</c> karşılığı,
/// ör. <c>place_7fk2a9qz</c>). uuidv7 PK'nın yanında dış-yüzlü, tahmin-edilemez kimlik olarak
/// kullanılır. Güvenlik-kritik değildir (yetki için değil, referans için).
/// </summary>
public static class PublicIdGenerator
{
    private const string Alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";

    public static string New(string prefix, int length = 8)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);

        var bytes = RandomNumberGenerator.GetBytes(length);
        var chars = new char[length];
        for (var i = 0; i < length; i++)
            chars[i] = Alphabet[bytes[i] % Alphabet.Length];

        return $"{prefix}_{new string(chars)}";
    }
}
