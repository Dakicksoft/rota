using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.People;

namespace Rota.Infrastructure.People;

/// <summary>
/// Resmî tatil takvimi.
///
/// <para>Sabit ulusal bayramlar kendiliğinden kurulur; dinî bayramlar hicrî takvime bağlı
/// olduğu için elle girilir. Tahmin edilen bir bayram tarihi yanlış izin hesabı ve yanlış
/// fazla mesai üretir — bu yüzden hesaplanmıyor.</para>
/// </summary>
public sealed class HolidayService(
    IApplicationDbContext db, ICurrentUserAccessor currentUser) : IHolidayService
{
    public async Task<IReadOnlyList<PublicHoliday>> ListAsync(
        int year, CancellationToken ct = default)
    {
        var start = new DateOnly(year, 1, 1);
        var end = new DateOnly(year, 12, 31);

        return await db.PublicHolidays.AsNoTracking()
            .Where(h => h.Date >= start && h.Date <= end)
            .OrderBy(h => h.Date)
            .ToListAsync(ct);
    }

    public async Task<int> SeedNationalAsync(int year, CancellationToken ct = default)
    {
        var start = new DateOnly(year, 1, 1);
        var end = new DateOnly(year, 12, 31);

        var existing = await db.PublicHolidays
            .Where(h => h.Date >= start && h.Date <= end)
            .Select(h => h.Date)
            .ToListAsync(ct);

        var added = 0;

        foreach (var (date, name, isHalfDay) in TurkishHolidays.ForYear(year))
        {
            if (existing.Contains(date)) continue;

            var holiday = PublicHoliday.Create(date, name, HolidayKind.National, isHalfDay);
            holiday.CompanyId = currentUser.CompanyId ?? Guid.Empty;

            db.PublicHolidays.Add(holiday);
            added++;
        }

        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }

    public async Task<PublicHoliday> UpsertAsync(
        DateOnly date, string name, HolidayKind kind = HolidayKind.Religious,
        bool isHalfDay = false, CancellationToken ct = default)
    {
        var holiday = await db.PublicHolidays.FirstOrDefaultAsync(h => h.Date == date, ct);

        if (holiday is null)
        {
            holiday = PublicHoliday.Create(date, name, kind, isHalfDay);
            holiday.CompanyId = currentUser.CompanyId ?? Guid.Empty;
            db.PublicHolidays.Add(holiday);
        }
        else
        {
            holiday.Update(name, isHalfDay);
        }

        await db.SaveChangesAsync(ct);
        return holiday;
    }

    public async Task<bool> DeleteAsync(Guid holidayId, CancellationToken ct = default)
    {
        var holiday = await db.PublicHolidays.FirstOrDefaultAsync(h => h.Id == holidayId, ct);
        if (holiday is null) return false;

        db.PublicHolidays.Remove(holiday);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<int> WorkingDaysAsync(
        DateOnly startsOn, DateOnly endsOn, CancellationToken ct = default)
    {
        var holidays = await db.PublicHolidays.AsNoTracking()
            .Where(h => h.Date >= startsOn && h.Date <= endsOn)
            .ToDictionaryAsync(h => h.Date, h => h.IsHalfDay, ct);

        return WorkingDays.BetweenRounded(startsOn, endsOn, holidays);
    }
}
