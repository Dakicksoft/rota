using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Application.Pipeline;
using Rota.Domain.Packing;

namespace Rota.Application.Features.LoadPlans;

/// <summary>Bir palet tipinin bu yük ve araçla sonucu.</summary>
/// <param name="LooseCount">Palete sığmayıp araca tek başına giden koli.</param>
/// <param name="LeftBehindCount">Araca giremeyen koli (kalan paletlerin içindekiler dahil).</param>
/// <param name="IsEstimate">Hızlı arama sonucu; plan üretilirken biraz daha iyi çıkabilir.</param>
public sealed record PalletFitDto(
    string Code, string Name, int LengthMm, int WidthMm,
    int PalletCount, double AverageFillPercent, int LooseCount, int LeftBehindCount,
    double LoadingMetres, double TotalWeightKg, bool IsEstimate, bool Recommended);

/// <summary>"Hangi palete dizelim?" — plan kaydetmeden, yükü bütün palet standartlarıyla dener.</summary>
public sealed record ComparePalletsQuery(
    Guid VehicleId, PalletizingOptions Palletizing,
    IReadOnlyList<ManualCargoInput>? Items = null, Guid? OrderId = null, Guid? ManifestId = null,
    PackingOptions? Options = null, IReadOnlyList<ManifestOrderChoice>? Orders = null)
    : IRequest<IReadOnlyList<PalletFitDto>?>, IRequiresValidation;

public sealed class ComparePalletsValidator : AbstractValidator<ComparePalletsQuery>
{
    public ComparePalletsValidator()
    {
        RuleFor(x => x.VehicleId).NotEmpty().WithMessage("Araç zorunludur.");
        RuleFor(x => x.Palletizing).NotNull().WithMessage("Paletleme seçenekleri zorunludur.");
        RuleFor(x => x).Must(x => (x.Items is { Count: > 0 } ? 1 : 0) + (x.OrderId is null ? 0 : 1)
                                  + (x.ManifestId is null ? 0 : 1) == 1)
            .WithMessage("Kalem listesi, sipariş ya da sefer planından tam olarak biri verilmelidir.");
        RuleFor(x => x.Items!).Must(items => items.Count <= 300)
            .When(x => x.Items is not null).WithMessage("En fazla 300 kalem girilebilir.");
        RuleFor(x => x.Items!).Must(items => items.Sum(i => (long)Math.Max(1, i.Quantity)) <= 2_000)
            .When(x => x.Items is not null).WithMessage("Toplam parça adedi 2000'i aşamaz.");
    }
}

internal sealed class ComparePalletsHandler(IApplicationDbContext db, IBinPackingEngine engine)
    : IRequestHandler<ComparePalletsQuery, IReadOnlyList<PalletFitDto>?>
{
    public async ValueTask<IReadOnlyList<PalletFitDto>?> Handle(
        ComparePalletsQuery request, CancellationToken cancellationToken)
    {
        var vehicle = await db.Vehicles.AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == request.VehicleId, cancellationToken);
        if (vehicle?.CargoBay is not { } bay) return null;

        var items = await LoadPlanBuilder.ReadSourceAsync(
            db, request.Items, request.OrderId, request.ManifestId, cancellationToken, request.Orders);
        if (items is null || items.Count == 0) return null;

        var choices = await Palletizer.CompareAsync(
            engine, items, request.Palletizing.Normalized(), (request.Options ?? PackingOptions.Default).Normalized().WithoutDeepSearch(),
            LoadPlanBuilder.SpecOf(vehicle, bay), cancellationToken);

        return choices.Select((c, index) => new PalletFitDto(
            c.Load.Type.Code, c.Load.Type.Name, c.Load.Type.LengthMm, c.Load.Type.WidthMm,
            c.Load.Pallets.Count,
            c.Load.Pallets.Count == 0 ? 0 : Math.Round(c.Load.Pallets.Average(p => p.FillPercent), 1),
            c.Load.LooseCount, c.LeftBehindUnits, c.LoadingMetres, c.Result.TotalWeightKg,
            IsEstimate: !c.IsDeep, Recommended: index == 0 && c.Load.Pallets.Count > 0)).ToList();
    }
}
