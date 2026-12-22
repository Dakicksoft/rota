using System.ClientModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Ai;

/// <summary>
/// Operasyon copilot'u — <see cref="IChatClient"/> (Microsoft.Extensions.AI) üzerine kurulu.
///
/// <para><b>Tasarım:</b> Okuma yetenekleri modele <see cref="AIFunction"/> olarak verilir ve
/// MEAI'nin function-invocation ara katmanı bunları modelin ihtiyacına göre otomatik çağırır —
/// güvenlidir, çünkü yalnızca kullanıcının izinli olduğu okuma yetenekleri araç listesine girer.
/// <b>Yazma yetenekleri araç olarak verilmez;</b> model bunları yalnızca yapılandırılmış çıktıda
/// <i>önerebilir</i> ve öneri kullanıcı onayına düşer. Böylece model hiçbir koşulda kendi başına
/// sistemi değiştiremez.</para>
/// </summary>
public sealed class CopilotService(
    IApplicationDbContext db,
    IChatClient chatClient,
    IAiCapabilityRegistry registry,
    ICurrentUserAccessor currentUser,
    IDateTime dateTime,
    IReportResultBuffer reports,
    AiOptions aiOptions,
    ILogger<CopilotService> logger) : ICopilotService
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Modelden beklenen yapılandırılmış yanıt.</summary>
    private sealed record CopilotReply(string Answer, ProposedActionDto? Action);

    private sealed record ProposedActionDto(string Capability, JsonElement? Arguments, string? Summary);

    public async Task<CopilotAnswer> AskAsync(
        Guid sessionId, string prompt, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return CopilotAnswer.Failure("Soru boş olamaz.");
        if (currentUser.UserId is not { } userId) return CopilotAnswer.Failure("Oturum bulunamadı.");

        // Anahtar yoksa sağlayıcıya gitmenin anlamı yok; kullanıcıya "yanıt veremiyor" demek
        // yerine eksiğin ne olduğu söylenir — aksi hâlde yöneticinin bakacağı yer belli olmaz.
        if (!aiOptions.IsConfigured)
            return CopilotAnswer.Failure(
                "Asistan yapılandırılmamış — yöneticinizin Ai:ApiKey ayarını girmesi gerekiyor.");

        var session = await db.AiSessions.FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is null) return CopilotAnswer.Failure("Sohbet bulunamadı.");

        var task = AiTask.Create(session.Id, userId, prompt);
        db.AiTasks.Add(task);
        session.Touch(dateTime.Now);

        // İlk soru sohbete başlık olur — kullanıcı listede ne konuştuğunu görsün.
        if (session.Title == "Yeni sohbet")
            session.Rename(prompt.Length > 60 ? prompt[..60] + "…" : prompt);

        await db.SaveChangesAsync(cancellationToken);

        var permissions = ReadPermissions();
        var contextCapabilities = registry.AvailableFor(permissions, AiCapabilityKind.Context);
        var actionCapabilities = registry.AvailableFor(permissions, AiCapabilityKind.Action);

        var sequence = 0;
        var used = new List<string>();

        // İzin yetersizliğinden dışarıda kalan yetenekler denetim izine yazılır — "copilot neden
        // bu veriyi görmedi" sorusunun cevabı burada durur.
        foreach (var denied in registry.All.Except(contextCapabilities).Except(actionCapabilities))
            db.AiTaskSteps.Add(AiTaskStep.Create(
                task.Id, ++sequence, AiStepKind.Denied, denied.Name,
                message: $"İzin yok: {denied.RequiredPermission}"));

        var tools = contextCapabilities
            .Select(capability => BuildTool(capability, task.Id, () => ++sequence, used, cancellationToken))
            .Cast<AITool>()
            .ToList();

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, BuildSystemPrompt(actionCapabilities)),
            new(ChatRole.User, prompt),
        };

        var stopwatch = Stopwatch.StartNew();
        try
        {
            // Sıcaklık yalnız ayarlanmışsa gönderilir: akıl yürüten modeller bu parametreyi
            // reddediyor (bkz. AiOptions.Temperature).
            var response = await chatClient.GetResponseAsync(
                messages,
                new ChatOptions { Tools = tools, Temperature = aiOptions.Temperature },
                cancellationToken);

            stopwatch.Stop();

            var text = response.Text ?? string.Empty;
            var reply = ParseReply(text);

            db.AiTaskSteps.Add(AiTaskStep.Create(
                task.Id, ++sequence, AiStepKind.Model, response.ModelId ?? "model",
                output: CapabilityJson.Serialize(new
                {
                    inputTokens = response.Usage?.InputTokenCount,
                    outputTokens = response.Usage?.OutputTokenCount,
                }),
                durationMs: (int)stopwatch.ElapsedMilliseconds));

            // Önerilen aksiyon yalnızca kullanıcının izinli olduğu yeteneklerden seçilebilir;
            // model başka bir ad uydurursa öneri düşürülür.
            string? actionName = null, actionArgs = null, actionSummary = null;

            if (reply.Action is { } proposed && !string.IsNullOrWhiteSpace(proposed.Capability))
            {
                var capability = actionCapabilities.FirstOrDefault(
                    c => string.Equals(c.Name, proposed.Capability, StringComparison.OrdinalIgnoreCase));

                if (capability is IAiActionCapability action)
                {
                    actionArgs = proposed.Arguments?.GetRawText();
                    var preview = await action.PreviewAsync(actionArgs, cancellationToken);

                    if (preview.CanApply)
                    {
                        actionName = capability.Name;
                        actionSummary = preview.Summary;
                    }
                    else
                    {
                        // Uygulanamayan öneri kullanıcıya onay olarak sunulmaz; sebebi yanıta eklenir.
                        logger.LogInformation("Copilot önerisi uygulanamaz: {Capability} — {Reason}",
                            capability.Name, preview.ErrorMessage);
                        reply = reply with { Answer = $"{reply.Answer}\n\n_Not: önerilen işlem uygulanamıyor — {preview.ErrorMessage}_" };
                        actionArgs = null;
                    }
                }
            }

            task.SetAnswer(
                reply.Answer,
                response.ModelId,
                (int)(response.Usage?.InputTokenCount ?? 0),
                (int)(response.Usage?.OutputTokenCount ?? 0),
                actionName, actionArgs, actionSummary);

            await db.SaveChangesAsync(cancellationToken);

            return new CopilotAnswer(
                true, task.Id, reply.Answer, actionName, actionArgs, actionSummary,
                AwaitingApproval: actionName is not null, UsedCapabilities: used,
                // Tur sırasında rapor çalıştıysa sonucu yanıta iliştirilir: panel sayıyı
                // metinden okumak yerine tabloyu ve grafiği çizsin.
                Report: reports.Latest, ReportSpec: reports.LatestSpecJson);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var reason = Explain(ex);

            logger.LogError(ex,
                "Copilot isteği başarısız: sağlayıcı={Provider}, uç={Endpoint}, model={Model}",
                aiOptions.Provider, aiOptions.Endpoint, aiOptions.ResolvedModel);

            task.Fail(reason);
            await db.SaveChangesAsync(cancellationToken);
            return CopilotAnswer.Failure(reason);
        }
    }

    /// <summary>
    /// Sağlayıcı hatasını kullanıcının bir şey yapabileceği bir cümleye çevirir.
    ///
    /// <para>Tek bir "yanıt veremiyor" mesajı, geçersiz anahtarla yanlış model adını ve ağ
    /// kesintisini aynı kutuya koyuyordu; hangisi olduğu ancak sunucu günlüğüne bakılarak
    /// anlaşılıyordu. Sağlayıcının döndürdüğü ham gövde mesaja konmaz — istek ayrıntıları
    /// sızabilir; yalnız durum kodu ve ne yapılacağı yazılır.</para>
    /// </summary>
    private string Explain(Exception ex)
    {
        if (ex is ClientResultException { Status: var status and > 0 })
            return status switch
            {
                401 or 403 => $"Asistan sağlayıcısı anahtarı reddetti (HTTP {status}) — Ai:ApiKey geçersiz ya da süresi dolmuş.",
                404 => $"Asistan modeli bulunamadı (HTTP 404) — Ai:Model ayarı ('{aiOptions.ResolvedModel}') bu sağlayıcıda yok.",
                429 => "Asistan sağlayıcısı hız sınırına takıldı (HTTP 429) — biraz sonra tekrar deneyin.",
                >= 500 => $"Asistan sağlayıcısında geçici arıza (HTTP {status}) — biraz sonra tekrar deneyin.",
                _ => $"Asistan sağlayıcısı isteği reddetti (HTTP {status}).",
            };

        return ex is TaskCanceledException or TimeoutException or HttpRequestException
            ? "Asistan sağlayıcısına ulaşılamadı — ağ bağlantısını kontrol edin."
            : "Asistan şu anda yanıt veremiyor.";
    }

    public async Task<CopilotActionResult> ApproveAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId) return CopilotActionResult.Failure("Oturum bulunamadı.");

        var task = await db.AiTasks.FirstOrDefaultAsync(t => t.Id == taskId, cancellationToken);
        if (task is null) return CopilotActionResult.Failure("Görev bulunamadı.");
        if (task.Status != AiTaskStatus.AwaitingApproval) return CopilotActionResult.Failure("Görev onay beklemiyor.");
        if (string.IsNullOrWhiteSpace(task.ProposedAction)) return CopilotActionResult.Failure("Önerilen işlem yok.");

        // İzin onay anında yeniden kontrol edilir — öneriden bu yana kullanıcının yetkisi
        // değişmiş olabilir.
        var permissions = ReadPermissions();
        var capability = registry
            .AvailableFor(permissions, AiCapabilityKind.Action)
            .FirstOrDefault(c => string.Equals(c.Name, task.ProposedAction, StringComparison.OrdinalIgnoreCase));

        if (capability is not IAiActionCapability action)
            return CopilotActionResult.Failure("Bu işlem için yetkiniz yok.");

        var stopwatch = Stopwatch.StartNew();
        var result = await action.ApplyAsync(task.ProposedArguments, cancellationToken);
        stopwatch.Stop();

        var stepCount = await db.AiTaskSteps.CountAsync(s => s.TaskId == task.Id, cancellationToken);
        db.AiTaskSteps.Add(AiTaskStep.Create(
            task.Id, stepCount + 1, AiStepKind.Action, capability.Name,
            input: task.ProposedArguments, output: result.Data, success: result.Success,
            message: result.ErrorMessage ?? result.Summary, durationMs: (int)stopwatch.ElapsedMilliseconds));

        if (!result.Success)
        {
            await db.SaveChangesAsync(cancellationToken);
            return CopilotActionResult.Failure(result.ErrorMessage ?? "İşlem uygulanamadı.");
        }

        task.Apply(userId, dateTime.Now, result.Data);
        await db.SaveChangesAsync(cancellationToken);

        return new CopilotActionResult(true, result.Summary);
    }

    public async Task<CopilotActionResult> RejectAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId) return CopilotActionResult.Failure("Oturum bulunamadı.");

        var task = await db.AiTasks.FirstOrDefaultAsync(t => t.Id == taskId, cancellationToken);
        if (task is null) return CopilotActionResult.Failure("Görev bulunamadı.");
        if (!task.Reject(userId, dateTime.Now)) return CopilotActionResult.Failure("Görev onay beklemiyor.");

        await db.SaveChangesAsync(cancellationToken);
        return new CopilotActionResult(true, "Öneri reddedildi.");
    }

    /// <summary>
    /// Aktif kullanıcının izinlerini oturum claim'lerinden okur. İzinler login'de principal'a
    /// basıldığından ek bir sorgu gerekmez.
    /// </summary>
    private List<string> ReadPermissions() =>
        currentUser.User?.FindAll(Rota.Application.Common.Security.Permissions.ClaimType)
            .Select(c => c.Value)
            .ToList() ?? [];

    /// <summary>
    /// Okuma yeteneğini modelin çağırabileceği bir araca dönüştürür. Çağrı denetim izine yazılır;
    /// hata durumunda modele okunabilir bir mesaj döner (istisna fırlatmak turu bozardı).
    /// </summary>
    private AIFunction BuildTool(
        IAiCapability capability, Guid taskId, Func<int> nextSequence,
        List<string> used, CancellationToken cancellationToken)
    {
        return AIFunctionFactory.Create(
            async (string? arguments) =>
            {
                var stopwatch = Stopwatch.StartNew();
                AiCapabilityResult result;

                try
                {
                    result = await capability.ExecuteAsync(arguments, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Copilot yeteneği başarısız: {Capability}", capability.Name);
                    result = AiCapabilityResult.Failure("Veri alınamadı.");
                }

                stopwatch.Stop();
                used.Add(capability.Name);

                db.AiTaskSteps.Add(AiTaskStep.Create(
                    taskId, nextSequence(), AiStepKind.Context, capability.Name,
                    input: arguments, output: result.Data, success: result.Success,
                    message: result.ErrorMessage ?? result.Summary,
                    durationMs: (int)stopwatch.ElapsedMilliseconds));

                return result.Success ? result.Data ?? "{}" : $"{{\"error\":\"{result.ErrorMessage}\"}}";
            },
            capability.Name.Replace('.', '_'),
            capability.Description);
    }

    private static string BuildSystemPrompt(IReadOnlyList<IAiCapability> actions)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Sen Rota lojistik platformunun operasyon asistanısın. Türkçe, kısa ve net yanıt ver.");
        builder.AppendLine();
        builder.AppendLine("Kurallar:");
        builder.AppendLine("- Sayısal iddialarda bulunmadan önce ilgili aracı çağırıp gerçek veriyi al. Veriyi asla uydurma.");
        builder.AppendLine("- Elindeki araçlar kullanıcının yetkisiyle sınırlıdır; erişemediğin veriyi tahmin etme, bilmediğini söyle.");
        builder.AppendLine("- Para tutarları kuruş cinsindendir; kullanıcıya TL olarak (100'e bölerek) sun.");
        builder.AppendLine("- Sabit araçların cevaplayamadığı serbest raporlama soruları (tarih aralığı, ülke/şehir");
        builder.AppendLine("  süzgeci, kırılım, 'kaç aracım', 'hangi müşteri en çok') için report_query aracını çağır;");
        builder.AppendLine("  kullanıcının sorusunu olduğu gibi ilet. Tablo kullanıcıya ayrıca gösterilir, sen sadece yorumla.");
        builder.AppendLine();

        if (actions.Count > 0)
        {
            builder.AppendLine("Kullanıcının isteği bir değişiklik gerektiriyorsa, aşağıdaki işlemlerden birini ÖNEREBİLİRSİN.");
            builder.AppendLine("İşlemi sen uygulamazsın — öneri kullanıcının onayına sunulur:");
            foreach (var action in actions)
            {
                builder.AppendLine($"- {action.Name}: {action.Description}");
                if (!string.IsNullOrWhiteSpace(action.ArgumentsSchema))
                    builder.AppendLine($"  argüman şeması: {action.ArgumentsSchema}");
            }
            builder.AppendLine();
        }

        builder.AppendLine("Yanıtını YALNIZCA şu JSON biçiminde ver (başka metin ekleme):");
        builder.AppendLine("""{"answer":"kullanıcıya gösterilecek metin","action":{"capability":"ad","arguments":{},"summary":"ne yapılacağının özeti"}}""");
        builder.AppendLine("İşlem önerilmiyorsa \"action\" alanını null bırak.");

        return builder.ToString();
    }

    /// <summary>
    /// Model yanıtını ayrıştırır. Şemaya uymayan çıktı gelirse (kod bloğu, düz metin) yanıt
    /// yine de kullanıcıya gösterilir — tur boşa gitmesin.
    /// </summary>
    private static CopilotReply ParseReply(string text)
    {
        var trimmed = text.Trim();

        // Model bazen JSON'u ``` bloğuna sarar.
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline > 0) trimmed = trimmed[(firstNewline + 1)..];
            if (trimmed.EndsWith("```", StringComparison.Ordinal)) trimmed = trimmed[..^3];
            trimmed = trimmed.Trim();
        }

        if (!trimmed.StartsWith('{')) return new CopilotReply(text, null);

        try
        {
            var reply = JsonSerializer.Deserialize<CopilotReply>(trimmed, Json);
            return reply is null || string.IsNullOrWhiteSpace(reply.Answer)
                ? new CopilotReply(text, null)
                : reply;
        }
        catch (JsonException)
        {
            return new CopilotReply(text, null);
        }
    }
}
