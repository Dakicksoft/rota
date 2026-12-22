using Rota.Application.Common.Interfaces;

namespace Rota.Api.Cors;

/// <summary>
/// Platformun kendi alan adlarını CORS listesinden türetir.
///
/// <para>Ayrı bir ayar tutulmuyor: yapılandırmadaki izinli kaynaklar zaten <b>bizim</b>
/// uygulamalarımızın adresleri. İki listeyi ayrı tutmak, birine eklenip ötekine
/// eklenmeyen bir alan adının sessizce kiracıya açılması demekti.</para>
/// </summary>
public sealed class PlatformHosts : IPlatformHosts
{
    private readonly HashSet<string> _hosts;

    public PlatformHosts(IEnumerable<string> configuredOrigins)
    {
        _hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var origin in configuredOrigins)
        {
            if (Uri.TryCreate(origin?.Trim(), UriKind.Absolute, out var uri))
                _hosts.Add(uri.Host);
        }
    }

    public bool IsReserved(string? host) =>
        !string.IsNullOrWhiteSpace(host) && _hosts.Contains(host.Trim());
}
