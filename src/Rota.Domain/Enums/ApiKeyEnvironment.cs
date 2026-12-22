namespace Rota.Domain.Enums;

/// <summary>
/// API anahtarı ortamı — anahtarın ön ekini (<c>rota_live_</c> / <c>rota_test_</c>) ve mantıksal
/// veri kapsamını belirler. Fleetbase'in <c>flb_live_</c>/<c>flb_test_</c> (canlı/sandbox) paritesi.
/// </summary>
public enum ApiKeyEnvironment
{
    Test = 0,
    Live = 1,
}
