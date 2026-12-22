// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Rota.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Rota.Infrastructure.Email;

/// <summary>
/// <see cref="IEmailService"/>'in Resend (resend.com) REST API implementasyonu. Api katmanındaki
/// Identity EmailSender ile aynı deseni izler; strateji sinyali gibi uygulama içi bildirimler için
/// Infrastructure'dan (worker) erişilebilir olması amacıyla burada yaşar.
/// </summary>
public sealed class ResendEmailService : IEmailService
{
    private readonly HttpClient _http;
    private readonly ILogger<ResendEmailService> _log;
    private readonly string _apiKey;
    private readonly string _fromEmail;

    public ResendEmailService(HttpClient http, IConfiguration configuration, ILogger<ResendEmailService> log)
    {
        _http = http;
        _log = log;
        _apiKey = configuration["Resend:ApiKey"] ?? "";
        _fromEmail = configuration["Resend:DefaultFromEmail"] is { Length: > 0 } from ? from : "noreply@rota.solutions";

        _http.BaseAddress = new Uri("https://api.resend.com");
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
    }

    public Task SendAlertEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default) =>
        SendAsync(toEmail, subject, htmlBody, ct);

    public Task SendWelcomeEmailAsync(string toEmail, string fullName, CancellationToken ct = default) =>
        SendAsync(toEmail, "Rota'ya Hoş Geldiniz",
            $"<p>Merhaba {Escape(fullName)}, Rota'ya hoş geldiniz!</p>", ct);

    public Task SendPasswordResetEmailAsync(string toEmail, string resetLink, CancellationToken ct = default) =>
        SendAsync(toEmail, "Parola Sıfırlama",
            $"""
             <p>Parolanızı sıfırlamak için aşağıdaki bağlantıya tıklayın:</p>
             <p><a href="{Escape(resetLink)}">Parolamı sıfırla</a></p>
             <p>Bağlantı 24 saat geçerlidir. Bu isteği siz yapmadıysanız yok sayın.</p>
             """, ct);

    public Task SendCustomerEmailVerificationAsync(
        string toEmail, string storeName, string verificationLink, CancellationToken ct = default) =>
        SendAsync(toEmail, $"{storeName} — e-posta adresinizi doğrulayın",
            $"""
             <p><b>{Escape(storeName)}</b> hesabınızı etkinleştirmek için adresinizi doğrulayın:</p>
             <p><a href="{Escape(verificationLink)}">E-postamı doğrula</a></p>
             <p>Bağlantı 24 saat geçerlidir.</p>
             """, ct);

    public Task SendCustomerAccountCreatedAsync(
        string toEmail, string storeName, string temporaryPassword, string signInLink,
        CancellationToken ct = default) =>
        SendAsync(toEmail, $"{storeName} — hesabınız oluşturuldu",
            $"""
             <p><b>{Escape(storeName)}</b> sizin için bir hesap oluşturdu.</p>
             <p>Kullanıcı adı: <b>{Escape(toEmail)}</b><br />
                Geçici parola: <b>{Escape(temporaryPassword)}</b></p>
             <p><a href="{Escape(signInLink)}">Giriş yap</a> — ilk girişten sonra parolanızı değiştirin.</p>
             """, ct);

    public async Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_apiKey))
        {
            _log.LogWarning("Resend API anahtarı yapılandırılmamış; e-posta gönderilmedi ({Subject})", subject);
            return;
        }

        var payload = new JsonObject
        {
            ["from"] = $"Rota <{_fromEmail}>",
            ["to"] = new JsonArray(toEmail),
            ["subject"] = subject,
            ["html"] = htmlBody
        };

        using var content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
        var response = await _http.PostAsync("/emails", content, ct);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(ct);
            _log.LogError("Resend e-posta gönderimi başarısız ({Code}): {Body}", (int)response.StatusCode, error);
        }
    }

    /// <summary>
    /// Gövdeye giren değerler kullanıcıdan gelebilir (ad, mağaza adı); HTML olarak yorumlanmasınlar.
    /// </summary>
    private static string Escape(string? value) =>
        System.Net.WebUtility.HtmlEncode(value ?? string.Empty);
}
