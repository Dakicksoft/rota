using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Compliance;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Manifests.Lifecycle;

/// <summary>
/// Seferi başlatır. Araç ya da sürücünün zorunlu belgesi eksik/süresi dolmuşsa sefer
/// başlamaz; <paramref name="Force"/> ile sorumluluk üstlenilerek geçilebilir ve gerekçe
/// sefer notuna işlenir.
/// </summary>
public sealed record StartManifestCommand(Guid Id, bool Force = false)
    : IRequest<StartManifestResult>;

/// <summary>Başlatma sonucu; engellendiyse gerekçeleri taşır.</summary>
/// <param name="UetdsMissing">
/// U-ETDS bildirimi kurulamadıysa eksik alanlar. Sefer yine de başlar — bildirimi eksik
/// diye aracı bekletmek işi durdurur; ama eksik ekrana düşer ki bildirim yapılabilsin.
/// </param>
public sealed record StartManifestResult(
    bool Started, bool NotFound = false, IReadOnlyList<string>? Blockers = null,
    IReadOnlyList<string>? UetdsMissing = null)
{
    public static StartManifestResult Ok { get; } = new(true);
    public static StartManifestResult Missing { get; } = new(false, NotFound: true);
    public static StartManifestResult Blocked(IReadOnlyList<string> reasons) => new(false, Blockers: reasons);
}
public sealed record CompleteManifestCommand(Guid Id) : IRequest<bool>;
public sealed record CancelManifestCommand(Guid Id) : IRequest<bool>;

/// <summary>Bir sefer durağını işaretle: <c>arrived</c> | <c>completed</c> | <c>skipped</c>.</summary>
public sealed record MarkManifestStopCommand(Guid StopId, string Action) : IRequest<bool>;

internal sealed class StartManifestHandler(
    IApplicationDbContext db, IComplianceService compliance,
    IDrivingHoursService drivingHours, IUetdsService uetds, IDateTime dateTime)
    : IRequestHandler<StartManifestCommand, StartManifestResult>
{
    public async ValueTask<StartManifestResult> Handle(
        StartManifestCommand request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.FirstOrDefaultAsync(m => m.Id == request.Id, cancellationToken);
        if (manifest is null) return StartManifestResult.Missing;

        // Durum makinesi: yalnız taslak sefer başlar. Tamamlanmış seferi yeniden başlatmak
        // sürüş kaydını ve U-ETDS bildirimini ikinci kez tetiklerdi; force bunu da aşamaz.
        if (manifest.Status != "draft")
            return StartManifestResult.Blocked(["Yalnız taslak durumundaki sefer başlatılabilir."]);

        // Muayenesi geçmiş araç ya da psikoteknik süresi dolmuş sürücü yola çıkarsa ceza
        // kesilir ve kaza hâlinde sigorta ödemeyebilir. Kontrol atama anında yapılmalı.
        var check = await compliance.CheckDispatchAsync(
            manifest.VehicleId, manifest.DriverId, ct: cancellationToken,
            trailerId: manifest.TrailerId);

        var blockers = check.Reasons.ToList();

        // Belgesi tam olan sürücü de saatini doldurmuş olabilir; ikisi ayrı kapıdır.
        if (manifest.DriverId is { } driverId
            && await drivingHours.EvaluateAsync(driverId, ct: cancellationToken) is { } hours
            && hours.BlockReason is { } hoursReason)
            blockers.Add(hoursReason);

        if (blockers.Count > 0 && !request.Force)
            return StartManifestResult.Blocked(blockers);

        manifest.Start(dateTime.Now);

        // Zorlanan sefer iz bırakmalı: sonradan "neden çıktı" sorulduğunda cevabı olsun.
        if (blockers.Count > 0) manifest.AppendNote(
            $"Uyarıya rağmen başlatıldı: {string.Join(" · ", blockers)}");

        await db.SaveChangesAsync(cancellationToken);

        // Sefer başladıysa sürüş de başlamıştır. Kayıt açılmazsa süre hiç işlemez ve
        // AETR ekranı yola çıkmış sürücüyü boş sayaçla gösterir — kontrol ettiğimiz
        // sınırı besleyen veri, kontrolün kendisinden doğmalı.
        if (manifest.DriverId is { } startedBy)
        {
            await drivingHours.StartActivityAsync(
                startedBy, DutyActivity.Driving, dateTime.Now, DutySource.Manual,
                manifest.VehicleId, manifest.Id, cancellationToken);
        }

        // U-ETDS bildirimi hareketten önce yapılmalı; sefer başlatma bunun doğal anıdır.
        // Kuyruğa alma başarısız olsa bile sefer başlamış sayılır — bildirimin eksiği
        // aracı yolda tutmaz, ama eksik listesi çağırana döner ve ekranda görünür.
        var queued = await uetds.QueueAsync(manifest.Id, cancellationToken);

        return queued.Success
            ? StartManifestResult.Ok
            : new StartManifestResult(true, UetdsMissing: queued.Missing ?? [queued.Error ?? "Bildirim kuyruğa alınamadı."]);
    }
}

internal sealed class CompleteManifestHandler(
    IApplicationDbContext db, IDrivingHoursService drivingHours, IDateTime dateTime)
    : IRequestHandler<CompleteManifestCommand, bool>
{
    public async ValueTask<bool> Handle(CompleteManifestCommand request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.FirstOrDefaultAsync(m => m.Id == request.Id, cancellationToken);
        if (manifest is null) return false;
        manifest.Complete(dateTime.Now);
        await db.SaveChangesAsync(cancellationToken);

        // Sefer bitince sürüş kaydı kapanmalı. Kapanmazsa kayıt "sürüyor" kalır ve
        // değerlendirme onu o ana kadar sürmüş sayar: sürücü günlerdir direksiyonda
        // görünür. Yalnızca bu sefere bağlı kayıt kapatılıyor — sürücü sefer biterken
        // molaya geçtiyse molası bozulmamalı.
        if (manifest.DriverId is { } driverId)
        {
            await drivingHours.CloseActivityAsync(
                driverId, dateTime.Now, manifest.Id, cancellationToken);
        }

        return true;
    }
}

internal sealed class CancelManifestHandler(
    IApplicationDbContext db, IDrivingHoursService drivingHours, IUetdsService uetds,
    IDateTime dateTime)
    : IRequestHandler<CancelManifestCommand, bool>
{
    public async ValueTask<bool> Handle(CancelManifestCommand request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.FirstOrDefaultAsync(m => m.Id == request.Id, cancellationToken);
        if (manifest is null) return false;
        manifest.Cancel();

        // İptal, siparişleri serbest bırakır: atamalar temizlenmezse Dispatch ve "Yeni Sefer"
        // listeleri (sürücüsüz siparişleri süzer) onları bir daha göstermez ve tavsiye edilen
        // "iptal edip yeniden kur" akışı tıkanırdı. Tamamlanmış sipariş elbette dokunulmaz.
        var manifestOrderIds = await db.ManifestStops
            .Where(s => s.ManifestId == manifest.Id && s.OrderId != null)
            .Select(s => s.OrderId!.Value)
            .Union(db.ManifestOrders
                .Where(mo => mo.ManifestId == manifest.Id)
                .Select(mo => mo.OrderId))
            .Distinct()
            .ToListAsync(cancellationToken);

        if (manifestOrderIds.Count > 0 && manifest.DriverId is { } assignedDriver)
        {
            var manifestOrders = await db.Orders
                .Where(o => manifestOrderIds.Contains(o.Id)
                            && o.DriverAssignedId == assignedDriver
                            && o.Status != "completed" && o.Status != "canceled")
                .ToListAsync(cancellationToken);

            foreach (var order in manifestOrders)
                order.Assign(null, null);

            if (await db.Drivers.FirstOrDefaultAsync(d => d.Id == assignedDriver, cancellationToken)
                    is { } driver
                && driver.CurrentJobId is { } currentJob && manifestOrderIds.Contains(currentJob))
                driver.AssignToJob(null);
        }

        await db.SaveChangesAsync(cancellationToken);

        // İptal de seferi bitirir; açık bırakılan sürüş kaydı iptalden sonra da
        // süre yazmaya devam ederdi.
        if (manifest.DriverId is { } driverId)
        {
            await drivingHours.CloseActivityAsync(
                driverId, dateTime.Now, manifest.Id, cancellationToken);
        }

        // İptal edilen seferin bildirimi bakanlıkta açık kalırsa yapılmamış bir taşıma
        // yapılmış görünür; iptal iki tarafta birden olmalı.
        await uetds.CancelAsync(manifest.Id, "Sefer iptal edildi.", cancellationToken);
        return true;
    }
}

internal sealed class MarkManifestStopHandler(IApplicationDbContext db, IDateTime dateTime) : IRequestHandler<MarkManifestStopCommand, bool>
{
    public async ValueTask<bool> Handle(MarkManifestStopCommand request, CancellationToken cancellationToken)
    {
        var stop = await db.ManifestStops.FirstOrDefaultAsync(s => s.Id == request.StopId, cancellationToken);
        if (stop is null) return false;

        // Durak yürütmesi seferin parçasıdır: yola çıkmamış (ya da bitmiş) seferde durak
        // işaretlemek kayıt düzenini bozar. Geçersiz durak geçişleri de domain'de korunur
        // (ManifestStop.MarkX) ve InvalidOperationException uca 422 olarak yansır.
        var manifestStatus = await db.Manifests
            .Where(m => m.Id == stop.ManifestId)
            .Select(m => m.Status)
            .FirstOrDefaultAsync(cancellationToken);

        if (manifestStatus != "in_progress")
            throw new InvalidOperationException("Durak yalnız yoldaki (başlatılmış) seferde işaretlenebilir.");

        switch (request.Action.Trim().ToLowerInvariant())
        {
            case "arrived": stop.MarkArrived(dateTime.Now); break;
            case "completed": stop.MarkCompleted(); break;
            case "skipped": stop.MarkSkipped(); break;
            default: return false;
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
