// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Identity.UI.Services;

namespace Rota.Api.Identity;

/// <summary>
/// Resend (resend.com) REST API'si üzerinden e-posta gönderir. Resmi bir .NET SDK'sı
/// gerektirmez — LLM/LemonSqueezy provider'larıyla aynı desende doğrudan HttpClient kullanılır.
/// </summary>
public class EmailSender : IEmailSender
{
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _defaultFromEmail;

    public EmailSender(HttpClient http, IConfiguration configuration)
    {
        _http = http;
        _apiKey = configuration["Resend:ApiKey"] ?? "";
        _defaultFromEmail = configuration["Resend:DefaultFromEmail"] is { Length: > 0 } from ? from : "noreply@rota.solutions";

        _http.BaseAddress = new Uri("https://api.resend.com");
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
    }

    public async Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        if (string.IsNullOrEmpty(_apiKey))
            throw new InvalidOperationException("Resend API anahtarı yapılandırılmamış.");

        var payload = new JsonObject
        {
            ["from"] = $"Rota <{_defaultFromEmail}>",
            ["to"] = new JsonArray(email),
            ["subject"] = subject,
            ["html"] = htmlMessage
        };

        using var content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
        var response = await _http.PostAsync("/emails", content);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"Resend e-posta gönderimi başarısız oldu ({(int)response.StatusCode}): {error}");
        }
    }
}
