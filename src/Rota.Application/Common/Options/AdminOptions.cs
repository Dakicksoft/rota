// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

namespace Rota.Application.Common.Options;

/// <summary>
/// Yönetici erişim ayarları. Uygulamada tam bir rol sistemi kurmak yerine — tek yönetici
/// (kurucu) senaryosu için — yönetici e-posta adresleri yapılandırmadan okunur. Bu listedeki
/// e-postaya sahip kullanıcılar halka arz kayıtlarını girip yönetebilir.
/// </summary>
public sealed class AdminOptions
{
    public const string Key = "Admin";

    /// <summary>Yönetici e-posta adresleri (büyük/küçük harf duyarsız karşılaştırılır).</summary>
    public string[] Emails { get; set; } = [];
}
