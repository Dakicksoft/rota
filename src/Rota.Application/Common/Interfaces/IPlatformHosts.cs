namespace Rota.Application.Common.Interfaces;

/// <summary>
/// Platformun kendi alan adları (konsol, portal, vitrin, API).
///
/// <para>Kiracılar kendi vitrin alan adlarını tanımlayabiliyor. Bu listedekiler
/// tanımlanamıyor: ortak vitrin dağıtımının alan adını kendi mağazasına bağlayan bir
/// kiracı, o adresten hizmet alan bütün diğer mağazaların yerine geçerdi.</para>
/// </summary>
public interface IPlatformHosts
{
    bool IsReserved(string? host);
}
