namespace Rota.Domain.Common;

/// <summary>
/// Kiracıya özel alan adlarının doğrulanması (vitrin ve portal).
///
/// <para>Değer <b>çıplak ana bilgisayar adı</b> olarak saklanıyor. Vitrin ve portal
/// çözümlemede tarayıcının adres çubuğundaki ana bilgisayarla karşılaştırıyor; şema,
/// port ya da yol taşıyan bir değer hiçbir zaman eşleşmez ve müşteri "alan adımı
/// tanımladım ama çalışmıyor" derdi. Bu yüzden yapıştırılan tam adresler de kabul edilip
/// indirgeniyor.</para>
///
/// <para>İki varlık (mağaza ve şirket) aynı kuralı paylaşıyor; ayrı ayrı yazılsaydı biri
/// düzeltilip öteki unutulduğunda ikisi farklı davranırdı.</para>
/// </summary>
public static class HostName
{
    /// <summary>Yapıştırılan adresi çıplak ana bilgisayar adına indirger; geçersizse null.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var candidate = value.Trim().ToLowerInvariant();

        // Şemayla yapıştırılmışsa ayrıştırılıyor; yol ve port burada düşüyor.
        if (candidate.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)) return null;
            candidate = uri.Host;
        }
        else
        {
            // Şemasız yapıştırmada da sondaki yol ve port temizleniyor.
            candidate = candidate.Split('/')[0].Split(':')[0];
        }

        candidate = candidate.Trim().Trim('.');

        if (candidate.Length is < 4 or > 253) return null;

        // Tek etiketli ad (ör. "localhost") gerçek bir adres olamaz; en az bir nokta gerekiyor.
        var labels = candidate.Split('.');
        if (labels.Length < 2) return null;

        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63) return null;
            if (label.StartsWith('-') || label.EndsWith('-')) return null;

            foreach (var ch in label)
                if (ch is not '-' && !(ch is >= 'a' and <= 'z') && !(ch is >= '0' and <= '9'))
                    return null;
        }

        // Son etiket alan adı uzantısı: rakamla başlayamaz (IP adresini eler).
        return char.IsAsciiDigit(labels[^1][0]) ? null : candidate;
    }
}
