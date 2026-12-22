using System.Text.Json;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Reporting;

// ── DTO'lar ──────────────────────────────────────────────────────────────────

/// <summary>Doğal dil sorusunun tam yanıtı: ne anlaşıldı, ne çıktı, nasıl yorumlandı.</summary>
/// <param name="Spec">Doğrulanmış tarif — kaydetmek, dışa aktarmak ya da elle düzenlemek için.
/// JSON <b>nesnesi</b> olarak taşınır: istemci onu olduğu gibi geri gönderiyor ve dize olarak
/// taşımak uçta çözülemeyen bir gövde üretiyordu.</param>
/// <param name="Explanation">Modelin ne sorguladığının bir cümlelik özeti; kullanıcı doğrulasın diye.</param>
/// <param name="Clarification">Soru anlaşılmadıysa kullanıcıya sorulacak netleştirme.</param>
public sealed record AiReportAnswer(
    bool Success,
    ReportResult? Result = null,
    JsonElement? Spec = null,
    string? Explanation = null,
    string? Narrative = null,
    string? Clarification = null,
    string? ErrorMessage = null)
{
    public static AiReportAnswer Failure(string message) => new(false, ErrorMessage: message);
    public static AiReportAnswer NeedsClarification(string question) => new(false, Clarification: question);
}

/// <summary>Kayıtlı rapor.</summary>
/// <param name="Spec">Raporun tarifi. Listede taşınıyor ki kaydedilen bir rapor açıldığında
/// dışa aktarma ve yeniden kaydetme için istemcinin elinde tarif olsun — aksi hâlde bu iki
/// düğme yalnızca yeni sorulan sorularda çalışırdı.</param>
public sealed record SavedReportDto(
    Guid Id, string PublicId, string Title, string? Question, string Dataset, string Chart,
    bool IsPinned, bool IsShared, bool IsOwner, int SortOrder, DateTime? LastRunAt, DateTime? Created,
    JsonElement Spec = default);

// ── Katalog ──────────────────────────────────────────────────────────────────

/// <summary>Kullanıcının sorabileceği veri kümeleri — arayüzdeki alan seçicisini besler.</summary>
public sealed record GetReportDatasetsQuery : IRequest<IReadOnlyList<ReportDatasetInfo>>;

internal sealed class GetReportDatasetsHandler(IReportCatalog catalog, ICurrentUserAccessor currentUser)
    : IRequestHandler<GetReportDatasetsQuery, IReadOnlyList<ReportDatasetInfo>>
{
    public ValueTask<IReadOnlyList<ReportDatasetInfo>> Handle(
        GetReportDatasetsQuery request, CancellationToken cancellationToken)
    {
        var permissions = currentUser.User?
            .FindAll(Permissions.ClaimType)
            .Select(c => c.Value)
            .ToList() ?? [];

        return ValueTask.FromResult(catalog.AvailableFor(permissions));
    }
}

// ── Soru sor ─────────────────────────────────────────────────────────────────

/// <summary>Doğal dil sorusu. <paramref name="Narrate"/> kapalıyken model yorumu istenmez.</summary>
public sealed record AskReportQuery(string Question, bool Narrate = true) : IRequest<AiReportAnswer>;

public sealed class AskReportValidator : AbstractValidator<AskReportQuery>
{
    public AskReportValidator()
    {
        RuleFor(x => x.Question).NotEmpty().WithMessage("Soru boş olamaz.").MaximumLength(1000);
    }
}

/// <summary>
/// Soruyu tarife çevirir, çalıştırır ve turu denetim izine yazar.
///
/// <para><b>Neden denetim izi:</b> asistanın her turu zaten kaydediliyor ve rapor ekranı
/// aynı modeli aynı veriye karşı çalıştırıyor. Kaydetmemek, "bu soruyu kim sordu, ne
/// harcandı, hangi sorgu koştu" sorularını yalnızca bir ekranda cevaplanabilir bırakırdı.
/// Tarif adım kaydına yazılıyor: yanıt yanlış göründüğünde bakılacak yer sorunun metni
/// değil, çalışan sorgudur.</para>
/// </summary>
internal sealed class AskReportHandler(
    IApplicationDbContext db,
    IReportPlanner planner,
    IReportEngine engine,
    IReportCatalog catalog,
    ICurrentUserAccessor currentUser,
    IDateTime dateTime)
    : IRequestHandler<AskReportQuery, AiReportAnswer>
{
    /// <summary>Rapor turlarının toplandığı oturum — asistan sohbetleriyle karışmasın.</summary>
    private const string SessionTitle = "Akıllı raporlar";

    public async ValueTask<AiReportAnswer> Handle(AskReportQuery request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
            return AiReportAnswer.Failure("Oturum bulunamadı.");

        var permissions = currentUser.User?
            .FindAll(Permissions.ClaimType)
            .Select(c => c.Value)
            .ToList() ?? [];

        var available = catalog.AvailableFor(permissions);
        if (available.Count == 0)
            return AiReportAnswer.Failure("Rapor alabileceğiniz bir veri alanı yok — yetkilerinizi kontrol edin.");

        var task = await StartTaskAsync(userId, request.Question, cancellationToken);

        var plan = await planner.PlanAsync(request.Question, available, cancellationToken);

        if (!string.IsNullOrWhiteSpace(plan.Clarification))
        {
            await FailAsync(task, plan.Clarification!, cancellationToken);
            return AiReportAnswer.NeedsClarification(plan.Clarification!);
        }

        if (!plan.Success || plan.Spec is null)
        {
            var reason = plan.ErrorMessage ?? "Soru rapora çevrilemedi.";
            await FailAsync(task, reason, cancellationToken);
            return AiReportAnswer.Failure(reason);
        }

        var specJson = ReportSpecJson.Serialize(plan.Spec);
        var result = await engine.RunAsync(plan.Spec, cancellationToken);

        db.AiTaskSteps.Add(AiTaskStep.Create(
            task.Id, 1, AiStepKind.Context, $"report.{plan.Spec.Dataset}",
            input: specJson,
            output: result.Success ? $"{{\"rows\":{result.SafeRows.Count}}}" : null,
            success: result.Success,
            message: result.ErrorMessage ?? result.RangeLabel));

        if (!result.Success)
        {
            await FailAsync(task, result.ErrorMessage ?? "Rapor çalıştırılamadı.", cancellationToken);
            return new AiReportAnswer(
                false, result, ReportSpecJson.ToElement(plan.Spec), plan.Explanation,
                ErrorMessage: result.ErrorMessage);
        }

        // Yorum ayrı bir model çağrısı; tablo zaten hazır olduğu için yorum alınamazsa
        // rapor yine de gösterilir.
        var narrative = request.Narrate
            ? await planner.NarrateAsync(request.Question, result, cancellationToken)
            : null;

        task.SetAnswer(
            narrative ?? plan.Explanation ?? "Rapor üretildi.",
            plan.Model, plan.InputTokens, plan.OutputTokens);

        await db.SaveChangesAsync(cancellationToken);

        return new AiReportAnswer(true, result, ReportSpecJson.ToElement(plan.Spec), plan.Explanation, narrative);
    }

    private async Task<AiTask> StartTaskAsync(Guid userId, string question, CancellationToken cancellationToken)
    {
        var session = await db.AiSessions
            .FirstOrDefaultAsync(s => s.UserId == userId && s.Title == SessionTitle, cancellationToken);

        if (session is null)
        {
            session = AiSession.Create(userId, SessionTitle);
            db.AiSessions.Add(session);
        }

        session.Touch(dateTime.Now);

        var task = AiTask.Create(session.Id, userId, question);
        db.AiTasks.Add(task);

        await db.SaveChangesAsync(cancellationToken);
        return task;
    }

    private async Task FailAsync(AiTask task, string reason, CancellationToken cancellationToken)
    {
        task.Fail(reason);
        await db.SaveChangesAsync(cancellationToken);
    }
}

// ── Tarifi doğrudan çalıştır ─────────────────────────────────────────────────

/// <summary>
/// Hazır tarifi çalıştırır — model çağrılmaz.
///
/// <para>Kaydedilen rapor, panele sabitlenen kart ve arayüzden elle değiştirilen süzgeç
/// hep bu yoldan geçer: aynı tarif her seferinde aynı sorguyu üretir ve maliyet oluşmaz.</para>
/// </summary>
public sealed record RunReportSpecQuery(string SpecJson) : IRequest<ReportResult>;

internal sealed class RunReportSpecHandler(IReportEngine engine)
    : IRequestHandler<RunReportSpecQuery, ReportResult>
{
    public async ValueTask<ReportResult> Handle(RunReportSpecQuery request, CancellationToken cancellationToken)
    {
        var spec = ReportSpecJson.Deserialize(request.SpecJson);
        return spec is null
            ? ReportResult.Failure("Rapor tarifi okunamadı.")
            : await engine.RunAsync(spec, cancellationToken);
    }
}

// ── Kaydedilen raporlar ──────────────────────────────────────────────────────

/// <summary>Kayıtlı raporları listeler.</summary>
/// <param name="PinnedOnly">Yalnızca kontrol paneline sabitlenmiş kartlar.</param>
public sealed record GetSavedReportsQuery(bool PinnedOnly = false) : IRequest<IReadOnlyList<SavedReportDto>>;

internal sealed class GetSavedReportsHandler(IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<GetSavedReportsQuery, IReadOnlyList<SavedReportDto>>
{
    public async ValueTask<IReadOnlyList<SavedReportDto>> Handle(
        GetSavedReportsQuery request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return [];

        // Kendi raporları ve şirkette paylaşılanlar. Paylaşım yetki genişletmesi değil:
        // raporu çalıştırmak yine veri kümesinin iznini gerektiriyor.
        var query = db.SavedReports.AsNoTracking().Where(r => r.UserId == userId || r.IsShared);
        if (request.PinnedOnly) query = query.Where(r => r.IsPinned);

        // Tarif metin olarak saklanıyor; JSON nesnesine çevirmek veritabanında yapılamayacağı
        // için yansıtma materyalizasyondan sonra tamamlanıyor.
        var rows = await query
            .OrderBy(r => r.IsPinned ? r.SortOrder : int.MaxValue)
            .ThenByDescending(r => r.Created)
            .Select(r => new
            {
                r.Id, r.PublicId, r.Title, r.Question, r.Dataset, r.Chart,
                r.IsPinned, r.IsShared, IsOwner = r.UserId == userId, r.SortOrder, r.LastRunAt, r.Created, r.Spec,
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new SavedReportDto(
                r.Id, r.PublicId, r.Title, r.Question, r.Dataset, r.Chart,
                r.IsPinned, r.IsShared, r.IsOwner, r.SortOrder, r.LastRunAt, r.Created,
                Parse(r.Spec)))
            .ToList();
    }

    /// <summary>Bozuk tarif listeyi düşürmemeli: rapor görünsün, açıldığında anlamlı hata versin.</summary>
    private static JsonElement Parse(string spec)
    {
        try
        {
            using var document = JsonDocument.Parse(spec);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return default;
        }
    }
}

public sealed record SaveReportCommand(
    string Title, string SpecJson, string? Question = null, string? Chart = null, bool IsShared = false)
    : IRequest<SavedReportDto?>;

public sealed class SaveReportValidator : AbstractValidator<SaveReportCommand>
{
    public SaveReportValidator()
    {
        RuleFor(x => x.Title).NotEmpty().WithMessage("Rapor adı zorunludur.").MaximumLength(160);
        RuleFor(x => x.SpecJson).NotEmpty().WithMessage("Rapor tarifi zorunludur.");
    }
}

internal sealed class SaveReportHandler(
    IApplicationDbContext db, IReportCatalog catalog, ICurrentUserAccessor currentUser)
    : IRequestHandler<SaveReportCommand, SavedReportDto?>
{
    public async ValueTask<SavedReportDto?> Handle(SaveReportCommand request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return null;

        var spec = ReportSpecJson.Deserialize(request.SpecJson);
        if (spec is null) return null;

        // Kaydetmeden önce kümenin varlığı ve izni doğrulanır: okunamayan bir rapor
        // listede durup her açılışta hata vermemeli.
        var permissions = currentUser.User?.FindAll(Permissions.ClaimType).Select(c => c.Value).ToList() ?? [];
        if (!catalog.AvailableFor(permissions).Any(d => string.Equals(d.Key, spec.Dataset, StringComparison.OrdinalIgnoreCase)))
            return null;

        var report = SavedReport.Create(
            userId, request.Title, spec.Dataset, ReportSpecJson.Serialize(spec),
            request.Question, request.Chart ?? spec.Chart ?? ReportCharts.Table, request.IsShared);

        db.SavedReports.Add(report);
        await db.SaveChangesAsync(cancellationToken);

        return new SavedReportDto(
            report.Id, report.PublicId, report.Title, report.Question, report.Dataset, report.Chart,
            report.IsPinned, report.IsShared, true, report.SortOrder, report.LastRunAt, report.Created,
            ReportSpecJson.ToElement(spec));
    }
}

/// <summary>Kaydedilen raporu çalıştırır. Model çağrılmaz — tarif zaten hazır.</summary>
public sealed record RunSavedReportQuery(Guid Id) : IRequest<ReportResult>;

internal sealed class RunSavedReportHandler(
    IApplicationDbContext db, IReportEngine engine, ICurrentUserAccessor currentUser, IDateTime dateTime)
    : IRequestHandler<RunSavedReportQuery, ReportResult>
{
    public async ValueTask<ReportResult> Handle(RunSavedReportQuery request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return ReportResult.Failure("Oturum bulunamadı.");

        var report = await db.SavedReports
            .FirstOrDefaultAsync(r => r.Id == request.Id && (r.UserId == userId || r.IsShared), cancellationToken);

        if (report is null) return ReportResult.Failure("Rapor bulunamadı.");

        var spec = ReportSpecJson.Deserialize(report.Spec);
        if (spec is null) return ReportResult.Failure("Rapor tarifi okunamadı.");

        var result = await engine.RunAsync(spec with { Chart = report.Chart }, cancellationToken);

        if (result.Success)
        {
            report.Touch(dateTime.Now);
            await db.SaveChangesAsync(cancellationToken);
        }

        return result with { Title = report.Title };
    }
}

public sealed record UpdateSavedReportCommand(Guid Id, string? Title = null, string? Chart = null, bool? IsShared = null)
    : IRequest<bool>;

internal sealed class UpdateSavedReportHandler(IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<UpdateSavedReportCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateSavedReportCommand request, CancellationToken cancellationToken)
    {
        var report = await FindOwnedAsync(db, currentUser, request.Id, cancellationToken);
        if (report is null) return false;

        if (!string.IsNullOrWhiteSpace(request.Title)) report.Rename(request.Title);
        if (!string.IsNullOrWhiteSpace(request.Chart)) report.SetChart(request.Chart);
        if (request.IsShared is { } shared) report.SetShared(shared);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    internal static async Task<SavedReport?> FindOwnedAsync(
        IApplicationDbContext db, ICurrentUserAccessor currentUser, Guid id, CancellationToken cancellationToken)
    {
        // Düzenleme yalnızca sahibine açık: paylaşılan bir raporu başkasının değiştirmesi,
        // paylaşanın panelini habersiz değiştirmek olurdu.
        return currentUser.UserId is not { } userId
            ? null
            : await db.SavedReports.FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId, cancellationToken);
    }
}

/// <summary>Raporu kontrol paneline sabitler ya da kaldırır.</summary>
public sealed record PinSavedReportCommand(Guid Id, bool Pinned) : IRequest<bool>;

internal sealed class PinSavedReportHandler(IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<PinSavedReportCommand, bool>
{
    public async ValueTask<bool> Handle(PinSavedReportCommand request, CancellationToken cancellationToken)
    {
        var report = await UpdateSavedReportHandler.FindOwnedAsync(db, currentUser, request.Id, cancellationToken);
        if (report is null) return false;

        if (request.Pinned)
        {
            // Yeni kart sona eklenir; mevcut kartların sırası bozulmasın.
            var last = await db.SavedReports
                .Where(r => r.IsPinned)
                .Select(r => (int?)r.SortOrder)
                .MaxAsync(cancellationToken) ?? 0;

            report.Pin(last + 1);
        }
        else
        {
            report.Unpin();
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteSavedReportCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteSavedReportHandler(IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<DeleteSavedReportCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteSavedReportCommand request, CancellationToken cancellationToken)
    {
        var report = await UpdateSavedReportHandler.FindOwnedAsync(db, currentUser, request.Id, cancellationToken);
        if (report is null) return false;

        db.SavedReports.Remove(report);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
