// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Rota.Application.Common.Interfaces;

/// <summary>
/// E-posta gönderme servisi.
/// Production'da Resend veya SMTP ile implement edilir.
/// Test ortamında stub kullanılabilir.
/// </summary>
public interface IEmailService
{
    /// <summary>Serbest içerikli e-posta — operasyonel bildirimler ve şablonlu mesajlar için.</summary>
    Task SendAsync(
        string            toEmail,
        string            subject,
        string            htmlBody,
        CancellationToken ct = default);

    /// <summary>Operasyon uyarısı (gecikmiş sipariş, çevrimdışı sürücü, vadesi geçen fatura…).</summary>
    Task SendAlertEmailAsync(
        string            toEmail,
        string            subject,
        string            htmlBody,
        CancellationToken ct = default);

    /// <summary>Yeni kayıt hoş geldiniz e-postası.</summary>
    Task SendWelcomeEmailAsync(
        string            toEmail,
        string            fullName,
        CancellationToken ct = default);

    /// <summary>Şifre sıfırlama e-postası.</summary>
    Task SendPasswordResetEmailAsync(
        string            toEmail,
        string            resetLink,
        CancellationToken ct = default);

    /// <summary>Storefront müşterisine e-posta doğrulama bağlantısı.</summary>
    Task SendCustomerEmailVerificationAsync(
        string            toEmail,
        string            storeName,
        string            verificationLink,
        CancellationToken ct = default);

    /// <summary>Operatörün açtığı müşteri hesabının giriş bilgilerini iletir.</summary>
    Task SendCustomerAccountCreatedAsync(
        string            toEmail,
        string            storeName,
        string            temporaryPassword,
        string            signInLink,
        CancellationToken ct = default);
}
