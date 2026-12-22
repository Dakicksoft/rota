using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Compliance;

namespace Rota.Infrastructure.Compliance;

/// <summary>
/// Belge takibi ve yola çıkabilirlik değerlendirmesi. Karar mantığı
/// <see cref="DispatchReadiness"/> içinde; burası yalnızca veriyi toplar.
/// </summary>
public sealed class ComplianceService(IApplicationDbContext db, IDateTime dateTime)
    : IComplianceService
{
    public async Task<IReadOnlyList<ComplianceDocument>> ListAsync(
        DocumentHolderType holderType, Guid holderId, bool includeArchived = false,
        CancellationToken ct = default)
    {
        var query = db.ComplianceDocuments.AsNoTracking()
            .Where(d => d.HolderType == holderType && d.HolderId == holderId);

        if (!includeArchived) query = query.Where(d => !d.IsArchived);

        return await query
            .OrderBy(d => d.Type).ThenByDescending(d => d.IssuedOn)
            .ToListAsync(ct);
    }

    public async Task<ComplianceDocument> UpsertAsync(
        DocumentHolderType holderType, Guid holderId, ComplianceDocumentType type,
        DateOnly issuedOn, DateOnly? expiresOn = null, string? documentNumber = null,
        string? issuingAuthority = null, Guid? fileId = null, string? notes = null,
        CancellationToken ct = default)
    {
        // Yenileme eskisini arşive düşürür: geçmiş denetimde gerekir ama değerlendirmeye
        // yalnızca güncel belge girer.
        var previous = await db.ComplianceDocuments
            .Where(d => d.HolderType == holderType && d.HolderId == holderId
                        && d.Type == type && !d.IsArchived)
            .ToListAsync(ct);

        foreach (var document in previous) document.Archive();

        var created = ComplianceDocument.Create(
            holderType, holderId, type, issuedOn, expiresOn, documentNumber,
            issuingAuthority, fileId, notes);

        db.ComplianceDocuments.Add(created);
        await db.SaveChangesAsync(ct);

        return created;
    }

    public async Task<bool> ArchiveAsync(Guid documentId, CancellationToken ct = default)
    {
        var document = await db.ComplianceDocuments.FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (document is null) return false;

        document.Archive();
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<ReadinessCheck?> EvaluateAsync(
        DocumentHolderType holderType, Guid holderId, DateOnly? onDate = null,
        CancellationToken ct = default)
    {
        var name = await HolderNameAsync(holderType, holderId, ct);
        if (name is null) return null;

        var documents = await db.ComplianceDocuments.AsNoTracking()
            .Where(d => d.HolderType == holderType && d.HolderId == holderId && !d.IsArchived)
            .ToListAsync(ct);

        return DispatchReadiness.Evaluate(
            holderType, holderId, name, documents, onDate ?? Today());
    }

    public async Task<DispatchCheck> CheckDispatchAsync(
        Guid? vehicleId, Guid? driverId, DateOnly? onDate = null, CancellationToken ct = default,
        Guid? trailerId = null)
    {
        var date = onDate ?? Today();

        var vehicle = vehicleId is { } vid
            ? await EvaluateAsync(DocumentHolderType.Vehicle, vid, date, ct)
            : null;

        var driver = driverId is { } did
            ? await EvaluateAsync(DocumentHolderType.Driver, did, date, ct)
            : null;

        // Dorse de ayrı muayeneye ve sigortaya tabidir; muayenesi geçmiş dorseyle yola
        // çıkmak, muayenesi geçmiş çekiciyle çıkmak kadar cezalıdır.
        var trailer = trailerId is { } tid
            ? await EvaluateAsync(DocumentHolderType.Vehicle, tid, date, ct)
            : null;

        var (isReady, reasons) = DispatchReadiness.Combine(vehicle, driver, trailer);
        return new DispatchCheck(isReady, vehicle, driver, reasons, trailer);
    }

    public async Task<IReadOnlyList<ExpiringDocument>> ExpiringAsync(
        int withinDays = DispatchReadiness.DefaultWarningDays, CancellationToken ct = default)
    {
        var today = Today();
        var limit = today.AddDays(Math.Max(0, withinDays));

        var documents = await db.ComplianceDocuments.AsNoTracking()
            .Where(d => !d.IsArchived && d.ExpiresOn != null && d.ExpiresOn <= limit)
            .ToListAsync(ct);

        if (documents.Count == 0) return [];

        var vehicleIds = documents.Where(d => d.HolderType == DocumentHolderType.Vehicle)
            .Select(d => d.HolderId).Distinct().ToList();

        var driverIds = documents.Where(d => d.HolderType == DocumentHolderType.Driver)
            .Select(d => d.HolderId).Distinct().ToList();

        var vehicles = await db.Vehicles.AsNoTracking()
            .Where(v => vehicleIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.PlateNumber ?? v.Name, ct);

        var drivers = await db.Drivers.AsNoTracking()
            .Where(d => driverIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.Name, ct);

        return documents
            .Select(d => new ExpiringDocument(
                d.Id, d.HolderType, d.HolderId,
                d.HolderType == DocumentHolderType.Vehicle
                    ? vehicles.GetValueOrDefault(d.HolderId, "—")
                    : drivers.GetValueOrDefault(d.HolderId, "—"),
                d.Type, ComplianceDocument.Label(d.Type), d.ExpiresOn,
                d.DaysToExpiry(today), ComplianceDocument.IsBlocking(d.Type),
                !d.IsValidOn(today)))
            // Dolmuşlar önce, sonra en yakın tarihli: müdahale sırası budur.
            .OrderByDescending(d => d.IsExpired)
            .ThenBy(d => d.DaysToExpiry ?? int.MaxValue)
            .ToList();
    }

    private DateOnly Today() => DateOnly.FromDateTime(dateTime.Now);

    private async Task<string?> HolderNameAsync(
        DocumentHolderType holderType, Guid holderId, CancellationToken ct) =>
        holderType == DocumentHolderType.Vehicle
            ? await db.Vehicles.AsNoTracking().Where(v => v.Id == holderId)
                .Select(v => v.PlateNumber ?? v.Name).FirstOrDefaultAsync(ct)
            : await db.Drivers.AsNoTracking().Where(d => d.Id == holderId)
                .Select(d => d.Name).FirstOrDefaultAsync(ct);
}
