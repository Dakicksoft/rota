// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

namespace Rota.Application.Common.Services;

/// <summary>
/// Giriş yapan kullanıcının yönetici olup olmadığını belirler.
///
/// <para>Yetki kararı, güvenilmez olabilecek oturum claim'lerine değil, kullanıcının veritabanındaki
/// gerçek e-posta adresinin <see cref="Options.AdminOptions"/> listesiyle eşleşmesine dayanır.
/// Böylece kullanıcı adı e-postadan farklı olsa da yetki doğru çözülür.</para>
/// </summary>
public interface IAdminGate
{
    /// <summary>Kullanıcı yönetici mi.</summary>
    Task<bool> IsAdminAsync(CancellationToken ct = default);

    /// <summary>
    /// Kullanıcı yönetici değilse <see cref="UnauthorizedAccessException"/> fırlatır
    /// (403'e haritalanır). Yönetici uçlarındaki her handler bunu ilk adımda çağırır.
    /// </summary>
    Task EnsureAdminAsync(CancellationToken ct = default);
}
