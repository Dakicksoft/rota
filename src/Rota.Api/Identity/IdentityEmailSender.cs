// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

using System.Text.Encodings.Web;
using Rota.Domain.Identities;
using Microsoft.AspNetCore.Identity;

namespace Rota.Api.Identity;

/// <summary>
/// ASP.NET Core Identity'nin hesap onayı, şifre sıfırlama bağlantısı ve şifre sıfırlama kodu
/// e-postaları için markalı, Türkçe HTML şablonları üretir. Gerçek gönderimi <see cref="EmailSender"/>
/// (Resend REST API) üzerinden yapar — bu sınıf yalnızca içerik/şablon sorumluluğunu taşır.
/// </summary>
public class IdentityEmailSender(Microsoft.AspNetCore.Identity.UI.Services.IEmailSender emailSender)
    : IEmailSender<ApplicationUser>
{
    private const string BrandColor = "#14375F";

    public Task SendConfirmationLinkAsync(ApplicationUser user, string email, string confirmationLink)
    {
        var body = $"""
            <p style="margin:0 0 16px;">Merhaba{GetGreetingSuffix(user)},</p>
            <p style="margin:0 0 16px;">
                Rota'ya hoş geldiniz! Hesabınızı etkinleştirmek ve operasyonu yönetmeye
                başlamak için e-posta adresinizi doğrulamanız gerekiyor.
            </p>
            <p style="margin:0 0 24px;">Devam etmek için aşağıdaki butona tıklamanız yeterli.</p>
            """;

        return SendAsync(
            email,
            subject: "E-posta Adresinizi Doğrulayın — Rota",
            preheader: "Hesabınızı etkinleştirmek için e-posta adresinizi doğrulayın.",
            bodyHtml: body,
            buttonText: "E-posta Adresimi Doğrula",
            buttonUrl: confirmationLink,
            footerNote: "Bu hesabı siz oluşturmadıysanız, bu e-postayı görmezden gelebilirsiniz. " +
                        "Bağlantı ile herhangi bir işlem yapılmayacaktır.");
    }

    public Task SendPasswordResetLinkAsync(ApplicationUser user, string email, string resetLink)
    {
        var body = $"""
            <p style="margin:0 0 16px;">Merhaba{GetGreetingSuffix(user)},</p>
            <p style="margin:0 0 16px;">
                Rota hesabınız için bir şifre sıfırlama talebi aldık. Yeni bir şifre belirlemek
                için aşağıdaki butona tıklayın.
            </p>
            <p style="margin:0 0 24px;">Bu bağlantı güvenlik nedeniyle bir süre sonra geçerliliğini yitirecektir.</p>
            """;

        return SendAsync(
            email,
            subject: "Şifre Sıfırlama Talebi — Rota",
            preheader: "Rota hesabınız için şifre sıfırlama talebi oluşturuldu.",
            bodyHtml: body,
            buttonText: "Şifremi Sıfırla",
            buttonUrl: resetLink,
            footerNote: "Bu talebi siz oluşturmadıysanız, bu e-postayı görmezden gelebilirsiniz. " +
                        "Şifreniz değiştirilmeyecektir.");
    }

    public Task SendPasswordResetCodeAsync(ApplicationUser user, string email, string resetCode)
    {
        var encodedCode = HtmlEncoder.Default.Encode(resetCode);
        var body = $"""
            <p style="margin:0 0 16px;">Merhaba{GetGreetingSuffix(user)},</p>
            <p style="margin:0 0 20px;">
                Rota hesabınız için bir şifre sıfırlama kodu talep edildi. Aşağıdaki kodu
                uygulamaya girerek şifrenizi sıfırlayabilirsiniz.
            </p>
            <div style="margin:0 0 24px;text-align:center;">
                <span style="display:inline-block;padding:14px 28px;border-radius:8px;
                             background:#f0f7f5;color:{BrandColor};font-size:28px;font-weight:700;
                             letter-spacing:4px;font-family:'Courier New',monospace;">
                    {encodedCode}
                </span>
            </div>
            """;

        return SendAsync(
            email,
            subject: "Şifre Sıfırlama Kodunuz — Rota",
            preheader: "Rota hesabınız için şifre sıfırlama kodunuz hazır.",
            bodyHtml: body,
            buttonText: null,
            buttonUrl: null,
            footerNote: "Bu talebi siz oluşturmadıysanız, bu e-postayı görmezden gelebilirsiniz. " +
                        "Şifreniz değiştirilmeyecektir.");
    }

    private static string GetGreetingSuffix(ApplicationUser user)
    {
        var firstName = user.FirstName;
        return string.IsNullOrWhiteSpace(firstName) ? "" : $" {HtmlEncoder.Default.Encode(firstName)}";
    }

    private Task SendAsync(
        string email, string subject, string preheader, string bodyHtml,
        string? buttonText, string? buttonUrl, string footerNote)
    {
        var buttonHtml = buttonText is not null && buttonUrl is not null
            ? $"""
               <div style="margin:0 0 28px;text-align:center;">
                   <a href="{buttonUrl}"
                      style="display:inline-block;padding:13px 32px;background:{BrandColor};color:#ffffff;
                             font-size:15px;font-weight:600;text-decoration:none;border-radius:8px;">
                       {buttonText}
                   </a>
               </div>
               <p style="margin:0 0 24px;font-size:13px;color:#8a8f98;line-height:1.6;">
                   Buton çalışmıyorsa aşağıdaki bağlantıyı kopyalayıp tarayıcınıza yapıştırabilirsiniz:<br />
                   <a href="{buttonUrl}" style="color:{BrandColor};word-break:break-all;">{buttonUrl}</a>
               </p>
               """
            : "";

        var html = $"""
            <!DOCTYPE html>
            <html lang="tr">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                <title>{subject}</title>
            </head>
            <body style="margin:0;padding:0;background:#f4f6fa;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Arial,sans-serif;">
                <span style="display:none;max-height:0;overflow:hidden;">{preheader}</span>
                <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f4f6fa;padding:32px 16px;">
                    <tr>
                        <td align="center">
                            <table role="presentation" width="100%" cellpadding="0" cellspacing="0"
                                   style="max-width:520px;background:#ffffff;border-radius:12px;overflow:hidden;
                                          box-shadow:0 1px 3px rgba(0,0,0,0.08);">
                                <tr>
                                    <td style="padding:28px 40px;border-bottom:1px solid #eef1f6;">
                                        <span style="font-size:20px;font-weight:700;color:{BrandColor};letter-spacing:-0.3px;">
                                            Rota
                                        </span>
                                    </td>
                                </tr>
                                <tr>
                                    <td style="padding:32px 40px;color:#1f2937;font-size:15px;line-height:1.6;">
                                        {bodyHtml}
                                        {buttonHtml}
                                        <p style="margin:0;font-size:13px;color:#8a8f98;line-height:1.6;">{footerNote}</p>
                                    </td>
                                </tr>
                                <tr>
                                    <td style="padding:20px 40px;background:#fafbfd;border-top:1px solid #eef1f6;
                                               font-size:12px;color:#9aa0a6;">
                                        © {DateTime.UtcNow.Year} Rota. Bu e-posta hesabınızla ilgili bir işlem nedeniyle otomatik olarak gönderilmiştir.
                                    </td>
                                </tr>
                            </table>
                        </td>
                    </tr>
                </table>
            </body>
            </html>
            """;

        return emailSender.SendEmailAsync(email, subject, html);
    }
}
