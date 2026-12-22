namespace Rota.Application.Common.Interfaces;

/// <summary>
/// Sürücü hesabı işleminin sonucu. <see cref="Password"/> yalnızca geçici parola üreten
/// çağrılarda dolu gelir ve <b>bir kez</b> döner — hiçbir yerde saklanmıyor.
/// </summary>
public sealed record DriverAccountResult(
    bool Succeeded, string? Error = null, string? Email = null, string? Password = null)
{
    public static DriverAccountResult Fail(string error) => new(false, error);
}

/// <summary>
/// Sürücülerin mobil uygulama giriş hesapları.
///
/// <para>Sürücü kaydı ile giriş hesabı ayrı iki şey: sürücü kartı operasyonun kaydı,
/// hesap ise o kişinin uygulamaya girme hakkı. Bağ <c>Driver.UserId</c> üzerinden kurulur
/// ve <c>/driver/v1</c> uçlarının tamamı bu bağa bakar.</para>
///
/// <para><b>Parolayı yönetici belirlemiyor, sistem üretiyor.</b> Üretilen parola geçici:
/// sürücü ilk girişte kendi parolasını kurana kadar oturumu yalnızca parola değiştirmeye
/// yetiyor. Yöneticinin bildiği bir parolayla süresiz çalışılmasının önü böyle kapanıyor.</para>
/// </summary>
public interface IDriverAccountService
{
    /// <summary>
    /// Sürücüye giriş hesabı açar: kullanıcı kaydı, şirket üyeliği (<c>driver</c> rolü) ve
    /// sürücü bağı tek işlemde kurulur. Üretilen geçici parola döner.
    /// </summary>
    Task<DriverAccountResult> CreateAccountAsync(Guid driverId, CancellationToken ct = default);

    /// <summary>
    /// Yeni bir geçici parola üretir (sürücü parolasını unuttu, telefon kaybedildi).
    /// Sürücü yeniden ilk giriş akışına düşer.
    /// </summary>
    Task<DriverAccountResult> ResetPasswordAsync(Guid driverId, CancellationToken ct = default);

    /// <summary>
    /// Sürücünün kendi parolasını değiştirmesi. Mevcut parola doğrulanır; başarılıysa
    /// geçici parola kısıtı kalkar.
    /// </summary>
    Task<DriverAccountResult> ChangeOwnPasswordAsync(
        Guid userId, string currentPassword, string newPassword, CancellationToken ct = default);
}
