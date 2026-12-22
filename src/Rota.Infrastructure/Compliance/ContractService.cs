using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Compliance;

/// <summary>
/// Sözleşme yaşam döngüsü, şartlar ve süre takibi.
/// </summary>
public sealed class ContractService(
    IApplicationDbContext db, INumberSequenceService numbers, IDateTime dateTime)
    : IContractService
{
    /// <summary>Fesih bildirim süresi tanımlı değilse varsayılan.</summary>
    private const int DefaultNoticeDays = 30;

    public async Task<Contract> CreateAsync(
        string title, ContractKind kind, Guid partyId, DateOnly startsOn,
        DateOnly? endsOn = null, bool autoRenews = false, int renewalMonths = 12,
        Guid? freightTariffId = null, IReadOnlyDictionary<ContractTermType, long>? terms = null,
        string? notes = null, CancellationToken ct = default)
    {
        var partyName = await PartyNameAsync(partyId, kind, ct)
                        ?? throw new InvalidOperationException("Sözleşmenin karşı tarafı bulunamadı.");

        var contract = Contract.Create(
            await NextNumberAsync(ct), title, kind, partyId, partyName,
            startsOn, endsOn, autoRenews, renewalMonths, freightTariffId, notes: notes);

        db.Contracts.Add(contract);

        if (terms is { Count: > 0 })
            db.ContractTerms.AddRange(terms.Select(t =>
                ContractTerm.Create(contract.Id, t.Key, t.Value)));

        await db.SaveChangesAsync(ct);
        return contract;
    }

    public async Task<ContractResult> ActivateAsync(Guid contractId, CancellationToken ct = default)
    {
        var contract = await FindAsync(contractId, ct);
        if (contract is null) return ContractResult.Fail("Sözleşme bulunamadı.");

        if (!contract.Activate(dateTime.Now))
            return ContractResult.Fail(
                $"'{Contract.Label(contract.Status)}' durumundaki sözleşme yürürlüğe alınamaz.");

        await db.SaveChangesAsync(ct);
        return ContractResult.Ok;
    }

    public async Task<ContractResult> TerminateAsync(
        Guid contractId, string reason, CancellationToken ct = default)
    {
        var contract = await FindAsync(contractId, ct);
        if (contract is null) return ContractResult.Fail("Sözleşme bulunamadı.");

        if (!contract.Terminate(reason, dateTime.Now))
            return ContractResult.Fail("Sözleşme zaten feshedilmiş.");

        await db.SaveChangesAsync(ct);
        return ContractResult.Ok;
    }

    public async Task<ContractResult> RenewAsync(Guid contractId, CancellationToken ct = default)
    {
        var contract = await FindAsync(contractId, ct);
        if (contract is null) return ContractResult.Fail("Sözleşme bulunamadı.");

        if (!contract.Renew())
            return ContractResult.Fail(contract.AutoRenews
                ? $"'{Contract.Label(contract.Status)}' durumundaki sözleşme uzatılamaz."
                : "Sözleşmede kendiliğinden uzama şartı yok.");

        await db.SaveChangesAsync(ct);
        return ContractResult.Ok;
    }

    public async Task<ContractResult> SetTermAsync(
        Guid contractId, ContractTermType type, long value, CancellationToken ct = default)
    {
        var exists = await db.Contracts.AnyAsync(c => c.Id == contractId, ct);
        if (!exists) return ContractResult.Fail("Sözleşme bulunamadı.");

        var term = await db.ContractTerms
            .FirstOrDefaultAsync(t => t.ContractId == contractId && t.Type == type, ct);

        if (term is null)
            db.ContractTerms.Add(ContractTerm.Create(contractId, type, value));
        else
            term.SetValue(value);

        await db.SaveChangesAsync(ct);
        return ContractResult.Ok;
    }

    public async Task<Contract?> EffectiveForAsync(
        Guid partyId, ContractKind kind, DateOnly? onDate = null, CancellationToken ct = default)
    {
        var date = onDate ?? Today();

        var candidates = await db.Contracts.AsNoTracking()
            .Where(c => c.PartyId == partyId && c.Kind == kind
                        && c.Status == ContractStatus.Active && c.StartsOn <= date)
            .ToListAsync(ct);

        // Aynı cariyle üst üste binen sözleşme olabilir; en geç başlayan geçerlidir.
        return candidates
            .Where(c => c.IsEffectiveOn(date))
            .OrderByDescending(c => c.StartsOn)
            .FirstOrDefault();
    }

    public async Task<long?> TermValueAsync(
        Guid contractId, ContractTermType type, CancellationToken ct = default)
    {
        var term = await db.ContractTerms.AsNoTracking()
            .FirstOrDefaultAsync(t => t.ContractId == contractId && t.Type == type, ct);

        return term?.Value;
    }

    public async Task<IReadOnlyList<ContractAlert>> ExpiringAsync(
        int withinDays = 60, CancellationToken ct = default)
    {
        var today = Today();
        var limit = today.AddDays(Math.Max(0, withinDays));

        var contracts = await db.Contracts.AsNoTracking()
            .Where(c => c.Status == ContractStatus.Active && c.EndsOn != null && c.EndsOn <= limit)
            .ToListAsync(ct);

        if (contracts.Count == 0) return [];

        var ids = contracts.Select(c => c.Id).ToList();

        var noticeDays = await db.ContractTerms.AsNoTracking()
            .Where(t => ids.Contains(t.ContractId) && t.Type == ContractTermType.NoticePeriodDays)
            .ToDictionaryAsync(t => t.ContractId, t => (int)t.Value, ct);

        return contracts
            .Select(c =>
            {
                var notice = c.NoticeDeadline(noticeDays.GetValueOrDefault(c.Id, DefaultNoticeDays));

                return new ContractAlert(
                    c.Id, c.Number, c.Title, c.PartyName, c.Kind, c.EndsOn,
                    c.DaysToExpiry(today), c.AutoRenews, notice,
                    notice is { } deadline && deadline < today);
            })
            // Bildirim tarihi geçenler başa: uzama artık engellenemez, önce onlar görülmeli.
            .OrderByDescending(a => a.NoticeDeadlinePassed)
            .ThenBy(a => a.DaysToExpiry ?? int.MaxValue)
            .ToList();
    }

    public async Task<(int Expired, int Renewed)> ProcessExpiriesAsync(CancellationToken ct = default)
    {
        var today = Today();

        var due = await db.Contracts
            .Where(c => c.Status == ContractStatus.Active && c.EndsOn != null && c.EndsOn < today)
            .ToListAsync(ct);

        var expired = 0;
        var renewed = 0;

        foreach (var contract in due)
        {
            // Uzama şartı varsa sözleşme kapanmaz, bir dönem daha bağlar.
            if (contract.AutoRenews && contract.Renew()) renewed++;
            else if (contract.Expire(today)) expired++;
        }

        if (due.Count > 0) await db.SaveChangesAsync(ct);
        return (expired, renewed);
    }

    private Task<Contract?> FindAsync(Guid id, CancellationToken ct) =>
        db.Contracts.FirstOrDefaultAsync(c => c.Id == id, ct);

    private DateOnly Today() => DateOnly.FromDateTime(dateTime.Now);

    private async Task<string?> PartyNameAsync(Guid partyId, ContractKind kind, CancellationToken ct) =>
        kind == ContractKind.Customer
            ? await db.Contacts.AsNoTracking().Where(c => c.Id == partyId)
                .Select(c => c.Name).FirstOrDefaultAsync(ct)
            : await db.Vendors.AsNoTracking().Where(v => v.Id == partyId)
                .Select(v => v.Name).FirstOrDefaultAsync(ct);

    /// <summary>
    /// Numara düzenleme yılını taşır, sözleşmenin başlangıç yılını değil: yürürlüğü
    /// geçmişe uzanan bir sözleşme bugün kaydedildiyse bu yılın numarasını alır.
    /// Sayaç numaranın kendisinden türetilir, böylece dizi kesintisiz kalır.
    /// </summary>
    private async Task<string> NextNumberAsync(CancellationToken ct)
    {
        var year = Today().Year;
        return DocumentNumbers.Contract(
            year, await numbers.NextAsync(NumberSequenceKinds.Contract, year, ct));
    }
}
