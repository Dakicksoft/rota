using FluentValidation;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.ServiceRates.CreateServiceRate;

public sealed record RateFeeInput(long Fee, double? Min, double? Max, Guid? ZoneId, Guid? ServiceAreaId, int Priority, bool IsFallback, string? Label);
public sealed record ParcelFeeInput(long Fee, string? Size, double? MaxWeight, string? WeightUnit);
public sealed record CodConfigInput(string CalculationMethod, long? FlatFee, double? Percent);
public sealed record PeakConfigInput(string CalculationMethod, long? FlatFee, double? Percent, TimeOnly? Start, TimeOnly? End);

/// <summary>Tarife oluşturur (opsiyonel kademeli/koli ücretleri, COD ve yoğun saat ile).</summary>
public sealed record CreateServiceRateCommand(
    string ServiceName, RateCalculationMethod Method, long? BaseFee, long? PerUnitFee, string? PerUnitType,
    string? Currency, string? ServiceType, Guid? ServiceAreaId, Guid? ZoneId, Guid? OrderConfigId, int? EstimatedDays,
    CodConfigInput? Cod, PeakConfigInput? Peak,
    IReadOnlyList<RateFeeInput>? Fees, IReadOnlyList<ParcelFeeInput>? ParcelFees)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateServiceRateValidator : AbstractValidator<CreateServiceRateCommand>
{
    public CreateServiceRateValidator()
    {
        RuleFor(x => x.ServiceName).NotEmpty().WithMessage("Hizmet adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.BaseFee!.Value).GreaterThanOrEqualTo(0).When(x => x.BaseFee.HasValue);
        RuleFor(x => x.PerUnitFee!.Value).GreaterThanOrEqualTo(0).When(x => x.PerUnitFee.HasValue);
    }
}

internal sealed class CreateServiceRateHandler(IApplicationDbContext db) : IRequestHandler<CreateServiceRateCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateServiceRateCommand request, CancellationToken cancellationToken)
    {
        var currency = string.IsNullOrWhiteSpace(request.Currency) ? "TRY" : request.Currency;

        var rate = ServiceRate.Create(
            request.ServiceName, request.Method, request.BaseFee, request.PerUnitFee, request.PerUnitType,
            currency, request.ServiceType, request.ServiceAreaId, request.ZoneId, request.OrderConfigId, request.EstimatedDays);

        if (request.Cod is { } cod)
            rate.ConfigureCod(cod.CalculationMethod, cod.FlatFee, cod.Percent);
        if (request.Peak is { } peak)
            rate.ConfigurePeakHours(peak.CalculationMethod, peak.FlatFee, peak.Percent, peak.Start, peak.End);

        db.ServiceRates.Add(rate);

        if (request.Fees is { Count: > 0 })
            foreach (var f in request.Fees)
                db.ServiceRateFees.Add(ServiceRateFee.Create(
                    rate.Id, f.Fee, f.Min, f.Max, currency, f.ZoneId, f.ServiceAreaId, f.Priority, f.IsFallback, f.Label));

        if (request.ParcelFees is { Count: > 0 })
            foreach (var p in request.ParcelFees)
                db.ServiceRateParcelFees.Add(ServiceRateParcelFee.Create(
                    rate.Id, p.Fee, p.Size, p.MaxWeight, p.WeightUnit, currency: currency));

        await db.SaveChangesAsync(cancellationToken);
        return rate.Id;
    }
}
