using Rota.Application.Common.Reporting;

namespace Rota.Application.Common.Interfaces;

/// <summary>Copilot turunun sonucu.</summary>
public sealed record CopilotAnswer(
    bool Success,
    Guid? TaskId = null,
    string? Answer = null,
    string? ProposedAction = null,
    string? ProposedArguments = null,
    string? ActionSummary = null,
    bool AwaitingApproval = false,
    IReadOnlyList<string>? UsedCapabilities = null,
    string? ErrorMessage = null,

    /// <summary>Tur sırasında bir rapor çalıştıysa sonucu — panel tabloyu ve grafiği bundan çizer.</summary>
    ReportResult? Report = null,

    /// <summary>Raporun tarifi (JSON) — kullanıcı "tam ekranda aç" derse sayfa bunu yeniden çalıştırır.</summary>
    string? ReportSpec = null)
{
    public static CopilotAnswer Failure(string message) => new(false, ErrorMessage: message);
}

/// <summary>Onaylanan/reddedilen aksiyonun sonucu.</summary>
public sealed record CopilotActionResult(bool Success, string? Summary = null, string? ErrorMessage = null)
{
    public static CopilotActionResult Failure(string message) => new(false, ErrorMessage: message);
}

/// <summary>
/// Operasyon copilot'u. Kullanıcının sorusunu yanıtlarken veriyi <b>yetenekler</b> üzerinden
/// toplar (izin kapsamlı) ve gerekiyorsa bir aksiyon <b>önerir</b>.
///
/// <para><b>Otonom eylem yoktur:</b> önerilen aksiyon kullanıcı onaylayana kadar uygulanmaz.
/// Her tur ve her adım denetim izine yazılır.</para>
/// </summary>
public interface ICopilotService
{
    Task<CopilotAnswer> AskAsync(
        Guid sessionId, string prompt, CancellationToken cancellationToken = default);

    /// <summary>Önerilen aksiyonu uygular (kullanıcı onayı).</summary>
    Task<CopilotActionResult> ApproveAsync(Guid taskId, CancellationToken cancellationToken = default);

    /// <summary>Önerilen aksiyonu reddeder.</summary>
    Task<CopilotActionResult> RejectAsync(Guid taskId, CancellationToken cancellationToken = default);
}
