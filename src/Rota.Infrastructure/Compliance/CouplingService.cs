using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Compliance;

/// <summary>
/// Çekici–dorse eşleşmesi.
///
/// <para>Bağlantı tarih aralıklı tutuluyor: "hangi dorse şu an nerede" ve "bu sefer hangi
/// dorseyle yapıldı" soruları ancak zaman aralığıyla cevaplanır. Tek bir güncel alan
/// geçmişi silerdi ve e-İrsaliyedeki dorse plakası sonradan doğrulanamazdı.</para>
/// </summary>
public sealed class CouplingService(
    IApplicationDbContext db, ICurrentUserAccessor currentUser, IDateTime dateTime)
    : ICouplingService
{
    /// <summary>Belge bu kadar gün içinde doluyorsa uyarı sayılır.</summary>
    private const int ExpiryWarningDays = 30;

    public async Task<CouplingResult> AttachAsync(
        Guid tractorId, Guid trailerId, Guid? manifestId = null, string? notes = null,
        CancellationToken ct = default)
    {
        if (tractorId == trailerId) return CouplingResult.Fail("Araç kendisine bağlanamaz.");

        var tractor = await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(v => v.Id == tractorId, ct);
        if (tractor is null) return CouplingResult.Fail("Çekici bulunamadı.");

        var trailer = await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(v => v.Id == trailerId, ct);
        if (trailer is null) return CouplingResult.Fail("Dorse bulunamadı.");

        if (tractor.UnitType != VehicleUnitType.Tractor)
            return CouplingResult.Fail($"{Plate(tractor)} çekici değil; dorse bağlanamaz.");

        if (trailer.UnitType != VehicleUnitType.Trailer)
            return CouplingResult.Fail($"{Plate(trailer)} dorse değil.");

        // Fizik kuralı: bir çekici tek dorse çeker, bir dorse tek çekiciye bağlanır.
        // İhlali veri hatasıdır ve dorse envanterini anlamsızlaştırır.
        var open = await db.VehicleCouplings
            .Where(c => c.DetachedAt == null && (c.TractorId == tractorId || c.TrailerId == trailerId))
            .ToListAsync(ct);

        if (open.Any(c => c.TractorId == tractorId))
            return CouplingResult.Fail($"{Plate(tractor)} zaten bir dorse çekiyor; önce ayırın.");

        if (open.Any(c => c.TrailerId == trailerId))
            return CouplingResult.Fail($"{Plate(trailer)} başka bir çekiciye bağlı.");

        var coupling = VehicleCoupling.Create(tractorId, trailerId, dateTime.Now, manifestId, notes);
        coupling.CompanyId = currentUser.CompanyId ?? tractor.CompanyId;

        db.VehicleCouplings.Add(coupling);

        // Sefer verildiyse dorse sefere de yazılır: e-İrsaliyedeki dorse plakası ve
        // kapasite kontrolü buradan okunur.
        if (manifestId is { } id)
        {
            var manifest = await db.Manifests.FirstOrDefaultAsync(m => m.Id == id, ct);
            manifest?.SetTrailer(trailerId);
        }

        await db.SaveChangesAsync(ct);
        return CouplingResult.Ok(coupling.Id);
    }

    public async Task<CouplingResult> DetachAsync(
        Guid tractorId, string? notes = null, CancellationToken ct = default)
    {
        var coupling = await db.VehicleCouplings
            .FirstOrDefaultAsync(c => c.TractorId == tractorId && c.DetachedAt == null, ct);

        if (coupling is null) return CouplingResult.Fail("Çekiciye bağlı dorse yok.");

        if (!coupling.Detach(dateTime.Now, notes))
            return CouplingResult.Fail("Bağlantı sonlandırılamadı.");

        await db.SaveChangesAsync(ct);
        return CouplingResult.Ok(coupling.Id);
    }

    public async Task<Vehicle?> CurrentTrailerAsync(Guid tractorId, CancellationToken ct = default)
    {
        var trailerId = await db.VehicleCouplings.AsNoTracking()
            .Where(c => c.TractorId == tractorId && c.DetachedAt == null)
            .Select(c => (Guid?)c.TrailerId)
            .FirstOrDefaultAsync(ct);

        return trailerId is null
            ? null
            : await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(v => v.Id == trailerId, ct);
    }

    public async Task<IReadOnlyList<TrailerStatus>> TrailersAsync(
        bool availableOnly = false, CancellationToken ct = default)
    {
        var trailers = await db.Vehicles.AsNoTracking()
            .Where(v => v.UnitType == VehicleUnitType.Trailer)
            .Select(v => new { v.Id, v.Name, v.PlateNumber, v.Equipment })
            .ToListAsync(ct);

        if (trailers.Count == 0) return [];

        var trailerIds = trailers.Select(t => t.Id).ToList();

        var active = await db.VehicleCouplings.AsNoTracking()
            .Where(c => c.DetachedAt == null && trailerIds.Contains(c.TrailerId))
            .Select(c => new { c.TrailerId, c.TractorId, c.AttachedAt })
            .ToListAsync(ct);

        var tractorIds = active.Select(a => a.TractorId).Distinct().ToList();

        var tractorPlates = await db.Vehicles.AsNoTracking()
            .Where(v => tractorIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.PlateNumber ?? v.Name, ct);

        // Son bırakılma anı: boştaki dorsenin ne kadardır beklediğini gösterir —
        // atıl dorse, kullanılmayan sermayedir.
        var lastDetached = await db.VehicleCouplings.AsNoTracking()
            .Where(c => c.DetachedAt != null && trailerIds.Contains(c.TrailerId))
            .GroupBy(c => c.TrailerId)
            .Select(g => new { TrailerId = g.Key, Last = g.Max(x => x.DetachedAt) })
            .ToDictionaryAsync(x => x.TrailerId, x => x.Last, ct);

        var now = dateTime.Now;
        var limit = DateOnly.FromDateTime(now).AddDays(ExpiryWarningDays);

        var expiring = await db.ComplianceDocuments.AsNoTracking()
            .Where(d => d.HolderType == DocumentHolderType.Vehicle
                        && trailerIds.Contains(d.HolderId)
                        && d.ExpiresOn != null && d.ExpiresOn <= limit)
            .GroupBy(d => d.HolderId)
            .Select(g => new { HolderId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.HolderId, x => x.Count, ct);

        var rows = trailers.Select(trailer =>
        {
            var link = active.FirstOrDefault(a => a.TrailerId == trailer.Id);
            var attached = link is not null;

            var since = attached ? link!.AttachedAt : lastDetached.GetValueOrDefault(trailer.Id);

            return new TrailerStatus(
                trailer.Id, trailer.PlateNumber ?? "—", trailer.Name,
                trailer.Equipment?.ToString(), attached,
                attached ? link!.TractorId : null,
                attached ? tractorPlates.GetValueOrDefault(link!.TractorId) : null,
                since, since is { } value ? Math.Round((now - value).TotalHours, 1) : 0,
                expiring.GetValueOrDefault(trailer.Id));
        });

        if (availableOnly) rows = rows.Where(r => !r.IsAttached);

        return rows.OrderByDescending(r => r.ExpiringDocuments)
            .ThenBy(r => r.TrailerPlate, StringComparer.CurrentCulture)
            .ToList();
    }

    public async Task<IReadOnlyList<VehicleCoupling>> HistoryAsync(
        Guid vehicleId, int take = 50, CancellationToken ct = default) =>
        await db.VehicleCouplings.AsNoTracking()
            .Where(c => c.TractorId == vehicleId || c.TrailerId == vehicleId)
            .OrderByDescending(c => c.AttachedAt)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync(ct);

    private static string Plate(Vehicle vehicle) =>
        string.IsNullOrWhiteSpace(vehicle.PlateNumber) ? vehicle.Name : vehicle.PlateNumber;
}
