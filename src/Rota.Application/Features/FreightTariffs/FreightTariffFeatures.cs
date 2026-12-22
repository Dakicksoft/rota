using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Pricing;

namespace Rota.Application.Features.FreightTariffs;

public sealed record FreightBracketDto(
    Guid Id, double MinQuantity, double? MaxQuantity, long UnitPrice, long? FlatPrice);

public sealed record FreightLaneDto(
    Guid Id, Guid TariffId, string OriginCity, string DestinationCity,
    TransportMode? Mode, FreightBasis Basis, long MinimumCharge, int? TransitDays,
    string? Notes, IReadOnlyList<FreightBracketDto> Brackets);

public sealed record FreightTariffDto(
    Guid Id, string PublicId, string Name, string Currency, Guid? CustomerId,
    DateOnly? ValidFrom, DateOnly? ValidTo, bool IsActive, int Priority, string? Notes,
    int LaneCount, DateTime? Created);

// ── Tarifeler ────────────────────────────────────────────────────────────────
public sealed record GetFreightTariffsQuery(bool ActiveOnly = false)
    : IRequest<IReadOnlyList<FreightTariffDto>>;

internal sealed class GetFreightTariffsHandler(IApplicationDbContext db)
    : IRequestHandler<GetFreightTariffsQuery, IReadOnlyList<FreightTariffDto>>
{
    public async ValueTask<IReadOnlyList<FreightTariffDto>> Handle(
        GetFreightTariffsQuery request, CancellationToken cancellationToken)
    {
        var query = db.FreightTariffs.AsNoTracking();
        if (request.ActiveOnly) query = query.Where(t => t.IsActive);

        var tariffs = await query
            .OrderByDescending(t => t.Priority).ThenBy(t => t.Name)
            .ToListAsync(cancellationToken);

        var laneCounts = await db.FreightLanes.AsNoTracking()
            .GroupBy(l => l.TariffId)
            .Select(g => new { TariffId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TariffId, x => x.Count, cancellationToken);

        return tariffs.Select(t => new FreightTariffDto(
            t.Id, t.PublicId, t.Name, t.Currency, t.CustomerId, t.ValidFrom, t.ValidTo,
            t.IsActive, t.Priority, t.Notes, laneCounts.GetValueOrDefault(t.Id), t.Created)).ToList();
    }
}

public sealed record CreateFreightTariffCommand(
    string Name, string Currency, Guid? CustomerId, DateOnly? ValidFrom, DateOnly? ValidTo,
    int Priority, string? Notes) : IRequest<Guid>;

internal sealed class CreateFreightTariffHandler(IApplicationDbContext db)
    : IRequestHandler<CreateFreightTariffCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateFreightTariffCommand request, CancellationToken cancellationToken)
    {
        var tariff = FreightTariff.Create(
            request.Name, request.Currency, request.CustomerId,
            request.ValidFrom, request.ValidTo, request.Priority, request.Notes);

        db.FreightTariffs.Add(tariff);
        await db.SaveChangesAsync(cancellationToken);
        return tariff.Id;
    }
}

public sealed record UpdateFreightTariffCommand(
    Guid Id, string Name, string Currency, DateOnly? ValidFrom, DateOnly? ValidTo,
    int Priority, string? Notes, bool IsActive) : IRequest<bool>;

internal sealed class UpdateFreightTariffHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateFreightTariffCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateFreightTariffCommand request, CancellationToken cancellationToken)
    {
        var tariff = await db.FreightTariffs.FirstOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (tariff is null) return false;

        tariff.Update(request.Name, request.Currency, request.ValidFrom, request.ValidTo,
            request.Priority, request.Notes);
        tariff.SetActive(request.IsActive);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteFreightTariffCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteFreightTariffHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<DeleteFreightTariffCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFreightTariffCommand request, CancellationToken cancellationToken)
    {
        var tariff = await db.FreightTariffs.FirstOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (tariff is null) return false;

        var now = dateTime.Now;
        tariff.Deleted = now;

        // Satırlar ve kademeler tarifeyle birlikte gider; yoksa yetim kayıtlar teklifte
        // eşleşmeye devam eder.
        var lanes = await db.FreightLanes.Where(l => l.TariffId == tariff.Id).ToListAsync(cancellationToken);
        var laneIds = lanes.Select(l => l.Id).ToList();
        var brackets = await db.FreightBrackets
            .Where(b => laneIds.Contains(b.LaneId)).ToListAsync(cancellationToken);

        foreach (var lane in lanes) lane.Deleted = now;
        foreach (var bracket in brackets) bracket.Deleted = now;

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Güzergâh satırları ───────────────────────────────────────────────────────
public sealed record GetFreightLanesQuery(Guid TariffId) : IRequest<IReadOnlyList<FreightLaneDto>>;

internal sealed class GetFreightLanesHandler(IApplicationDbContext db)
    : IRequestHandler<GetFreightLanesQuery, IReadOnlyList<FreightLaneDto>>
{
    public async ValueTask<IReadOnlyList<FreightLaneDto>> Handle(
        GetFreightLanesQuery request, CancellationToken cancellationToken)
    {
        var lanes = await db.FreightLanes.AsNoTracking()
            .Where(l => l.TariffId == request.TariffId)
            .OrderBy(l => l.OriginCity).ThenBy(l => l.DestinationCity)
            .ToListAsync(cancellationToken);

        var laneIds = lanes.Select(l => l.Id).ToList();
        var brackets = await db.FreightBrackets.AsNoTracking()
            .Where(b => laneIds.Contains(b.LaneId))
            .OrderBy(b => b.MinQuantity)
            .ToListAsync(cancellationToken);

        return lanes.Select(l => new FreightLaneDto(
            l.Id, l.TariffId, l.OriginCity, l.DestinationCity, l.Mode, l.Basis,
            l.MinimumCharge, l.TransitDays, l.Notes,
            brackets.Where(b => b.LaneId == l.Id)
                .Select(b => new FreightBracketDto(b.Id, b.MinQuantity, b.MaxQuantity, b.UnitPrice, b.FlatPrice))
                .ToList())).ToList();
    }
}

public sealed record UpsertFreightLaneCommand(
    Guid TariffId, Guid? LaneId, string? OriginCity, string? DestinationCity,
    FreightBasis Basis, TransportMode? Mode, long MinimumCharge, int? TransitDays, string? Notes)
    : IRequest<Guid?>;

internal sealed class UpsertFreightLaneHandler(IApplicationDbContext db)
    : IRequestHandler<UpsertFreightLaneCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(UpsertFreightLaneCommand request, CancellationToken cancellationToken)
    {
        var tariff = await db.FreightTariffs
            .FirstOrDefaultAsync(t => t.Id == request.TariffId, cancellationToken);

        if (tariff is null) return null;

        FreightLane lane;

        if (request.LaneId is { } laneId)
        {
            var existing = await db.FreightLanes
                .FirstOrDefaultAsync(l => l.Id == laneId && l.TariffId == request.TariffId, cancellationToken);

            if (existing is null) return null;

            existing.Update(request.OriginCity, request.DestinationCity, request.Basis,
                request.Mode, request.MinimumCharge, request.TransitDays, request.Notes);

            lane = existing;
        }
        else
        {
            lane = FreightLane.Create(
                request.TariffId, request.OriginCity, request.DestinationCity, request.Basis,
                request.Mode, request.MinimumCharge, request.TransitDays, request.Notes);

            lane.CompanyId = tariff.CompanyId;
            db.FreightLanes.Add(lane);
        }

        await db.SaveChangesAsync(cancellationToken);
        return lane.Id;
    }
}

public sealed record DeleteFreightLaneCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteFreightLaneHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<DeleteFreightLaneCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFreightLaneCommand request, CancellationToken cancellationToken)
    {
        var lane = await db.FreightLanes.FirstOrDefaultAsync(l => l.Id == request.Id, cancellationToken);
        if (lane is null) return false;

        var now = dateTime.Now;
        lane.Deleted = now;

        var brackets = await db.FreightBrackets
            .Where(b => b.LaneId == lane.Id).ToListAsync(cancellationToken);
        foreach (var bracket in brackets) bracket.Deleted = now;

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Kademeler ────────────────────────────────────────────────────────────────
public sealed record UpsertFreightBracketCommand(
    Guid LaneId, Guid? BracketId, double MinQuantity, double? MaxQuantity,
    long UnitPrice, long? FlatPrice) : IRequest<Guid?>;

internal sealed class UpsertFreightBracketHandler(IApplicationDbContext db)
    : IRequestHandler<UpsertFreightBracketCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(
        UpsertFreightBracketCommand request, CancellationToken cancellationToken)
    {
        var lane = await db.FreightLanes.FirstOrDefaultAsync(l => l.Id == request.LaneId, cancellationToken);
        if (lane is null) return null;

        FreightBracket bracket;

        if (request.BracketId is { } bracketId)
        {
            var existing = await db.FreightBrackets
                .FirstOrDefaultAsync(b => b.Id == bracketId && b.LaneId == request.LaneId, cancellationToken);

            if (existing is null) return null;

            existing.Update(request.MinQuantity, request.MaxQuantity, request.UnitPrice, request.FlatPrice);
            bracket = existing;
        }
        else
        {
            bracket = FreightBracket.Create(
                request.LaneId, request.MinQuantity, request.MaxQuantity, request.UnitPrice, request.FlatPrice);

            bracket.CompanyId = lane.CompanyId;
            db.FreightBrackets.Add(bracket);
        }

        await db.SaveChangesAsync(cancellationToken);
        return bracket.Id;
    }
}

public sealed record DeleteFreightBracketCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteFreightBracketHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<DeleteFreightBracketCommand, bool>
{
    public async ValueTask<bool> Handle(
        DeleteFreightBracketCommand request, CancellationToken cancellationToken)
    {
        var bracket = await db.FreightBrackets.FirstOrDefaultAsync(b => b.Id == request.Id, cancellationToken);
        if (bracket is null) return false;

        bracket.Deleted = dateTime.Now;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Sorgu (fiyat çözümleme) ──────────────────────────────────────────────────
public sealed record FreightQuoteResultDto(
    bool Matched, long Amount, string Currency, string? TariffName, string? Description,
    string? OriginCity, string? DestinationCity, FreightBasis? Basis, double Quantity,
    bool MinimumApplied, int? TransitDays);

public sealed record QuoteFreightQuery(
    string? OriginCity, string? DestinationCity, TransportMode? Mode,
    double WeightKg, double VolumeM3, double Desi, int PalletCount,
    Guid? CustomerId, DateOnly? On) : IRequest<FreightQuoteResultDto>;

internal sealed class QuoteFreightHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<QuoteFreightQuery, FreightQuoteResultDto>
{
    public async ValueTask<FreightQuoteResultDto> Handle(
        QuoteFreightQuery request, CancellationToken cancellationToken)
    {
        var on = request.On ?? DateOnly.FromDateTime(dateTime.Now);

        var match = await FreightTariffLookup.ResolveAsync(
            db,
            new FreightQuery(
                request.OriginCity, request.DestinationCity, request.Mode,
                request.WeightKg, request.VolumeM3, request.Desi, request.PalletCount, on),
            request.CustomerId, cancellationToken);

        if (match is null)
            return new FreightQuoteResultDto(
                false, 0, "TRY", null, null, request.OriginCity, request.DestinationCity,
                null, 0, false, null);

        return new FreightQuoteResultDto(
            true, match.Amount, match.Tariff.Currency, match.Tariff.Name, match.Description,
            match.Lane.OriginCity, match.Lane.DestinationCity, match.Lane.Basis,
            match.Quantity, match.MinimumApplied, match.Lane.TransitDays);
    }
}

/// <summary>
/// Tarife verisini yükleyip saf çözümleyiciye devreden yardımcı. Teklif akışı ve panel
/// sorgusu aynı yolu kullansın diye tek yerde toplandı.
///
/// <para>Aday seçimi (yürürlük, müşteri kapsamı) burada yapıldığı için dışarıya açık:
/// eşleştirme kurallarından ayrı olarak bu filtrenin de test edilmesi gerekir.</para>
/// </summary>
public static class FreightTariffLookup
{
    public static async Task<FreightMatch?> ResolveAsync(
        IApplicationDbContext db, FreightQuery query, Guid? customerId, CancellationToken ct)
    {
        // Aday tarifeler: genel liste + varsa müşteriye özel olan. Başka müşterinin
        // tarifesiyle fiyat vermek sözleşme ihlali olur.
        var tariffs = await db.FreightTariffs.AsNoTracking()
            .Where(t => t.IsActive && (t.CustomerId == null || t.CustomerId == customerId))
            .ToListAsync(ct);

        if (tariffs.Count == 0) return null;

        var tariffIds = tariffs.Select(t => t.Id).ToList();

        var lanes = await db.FreightLanes.AsNoTracking()
            .Where(l => tariffIds.Contains(l.TariffId))
            .ToListAsync(ct);

        if (lanes.Count == 0) return null;

        var laneIds = lanes.Select(l => l.Id).ToList();
        var brackets = await db.FreightBrackets.AsNoTracking()
            .Where(b => laneIds.Contains(b.LaneId))
            .ToListAsync(ct);

        var lanesByTariff = lanes
            .GroupBy(l => l.TariffId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<FreightLane>)g.ToList());

        var bracketsByLane = brackets
            .GroupBy(b => b.LaneId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<FreightBracket>)g.ToList());

        return FreightTariffResolver.Resolve(tariffs, lanesByTariff, bracketsByLane, query);
    }
}
