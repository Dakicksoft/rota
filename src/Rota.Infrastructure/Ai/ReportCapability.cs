using System.Text.Json;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;

namespace Rota.Infrastructure.Ai;

/// <summary>
/// Asistan panelinden rapor sorma yeteneği.
///
/// <para><b>Neden ayrı bir yetenek:</b> asistanın sabit yetenekleri sabit toplamlar döndürüyor —
/// "kaç sipariş var" cevaplanıyor ama "bu hafta kaç aracım İngiltere'ye gitti" cevaplanmıyor.
/// Bu yetenek soruyu rapor motoruna devrediyor; böylece panel de raporlama ekranıyla aynı
/// anlamsal katmanı kullanıyor ve iki yerde iki farklı cevap üretme ihtimali ortadan kalkıyor.</para>
///
/// <para>Yetkilendirme iki katmanlı: yetenek <c>ai:use:reporting</c> istiyor, motor da her
/// veri kümesi için kendi iznini ayrıca arıyor.</para>
/// </summary>
public sealed class ReportQueryCapability(
    IReportPlanner planner,
    IReportEngine engine,
    IReportCatalog catalog,
    IReportResultBuffer buffer,
    ICurrentUserAccessor currentUser) : IAiCapability
{
    public string Name => "report.query";

    public AiCapabilityKind Kind => AiCapabilityKind.Context;

    public string Description =>
        "Serbest bir raporlama sorusunu çalıştırır ve sonuç tablosunu döndürür. " +
        "Sipariş, teslimat, araç, sürücü, yakıt, bakım, arıza, belge, fatura, hakediş, masraf, " +
        "teklif, stok, satın alma ve mağaza verileri üzerinde tarih aralığı, süzgeç ve kırılım " +
        "kurabilir. Argüman: {\"question\":\"kullanıcının sorusu\"}.";

    public string RequiredPermission => Permissions.AiUseReporting;

    public string? ArgumentsSchema =>
        """{"type":"object","properties":{"question":{"type":"string"}},"required":["question"]}""";

    public async Task<AiCapabilityResult> ExecuteAsync(
        string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var question = CapabilityArguments.Parse(argumentsJson).GetString("question");
        if (string.IsNullOrWhiteSpace(question))
            return AiCapabilityResult.Failure("Soru belirtilmedi.");

        var permissions = currentUser.User?
            .FindAll(Permissions.ClaimType)
            .Select(c => c.Value)
            .ToList() ?? [];

        var plan = await planner.PlanAsync(question, catalog.AvailableFor(permissions), cancellationToken);

        if (!plan.Success || plan.Spec is null)
            return AiCapabilityResult.Failure(
                plan.Clarification ?? plan.ErrorMessage ?? "Soru rapora çevrilemedi.");

        var result = await engine.RunAsync(plan.Spec, cancellationToken);
        if (!result.Success)
            return AiCapabilityResult.Failure(result.ErrorMessage ?? "Rapor çalıştırılamadı.");

        // Panelin tabloyu ve grafiği çizebilmesi için sonuç tampona yazılır; modele giden
        // metin ayrı — model sayıları okur, panel yapılandırılmış sonucu.
        buffer.Set(plan.Spec, result);

        return AiCapabilityResult.Ok(Serialize(result, plan), Summarize(result));
    }

    /// <summary>Modele giden kompakt gösterim. Satır sayısı sınırlı: model özet çıkarır, tabloyu basmaz.</summary>
    private static string Serialize(ReportResult result, ReportPlan plan) =>
        JsonSerializer.Serialize(new
        {
            explanation = plan.Explanation,
            range = result.RangeLabel,
            columns = result.SafeColumns.Select(c => new
            {
                c.Key,
                c.Label,
                unit = c.Kind switch
                {
                    ReportValueKind.Money => "kuruş",
                    ReportValueKind.Quantity => "binde",
                    ReportValueKind.Distance => "metre",
                    ReportValueKind.Duration => "saniye",
                    _ => null,
                },
            }),
            rowCount = result.SafeRows.Count,
            rows = result.SafeRows.Take(40),
            truncated = result.Truncated,
        }, CapabilityJson.Options);

    private static string Summarize(ReportResult result) =>
        result.SafeRows.Count switch
        {
            0 => "Kayıt bulunamadı",
            1 => "1 satır",
            var count => $"{count} satır",
        };
}
