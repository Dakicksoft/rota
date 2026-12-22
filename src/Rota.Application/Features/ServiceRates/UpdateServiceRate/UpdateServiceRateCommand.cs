using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.ServiceRates.CreateServiceRate;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.ServiceRates.UpdateServiceRate;

/// <summary>
/// Tarifenin fiyatlandırma çekirdeğini günceller.
///
/// <para><b>Neden gerekiyordu:</b> uçlar arasında güncelleme yoktu; bir fiyatı değiştirmenin
/// tek yolu silip yeniden yaratmaktı. O da tarifeye bağlı kayıtların izini koparıyor ve
/// tarifeyi yeni bir kimlikle döndürüyordu.</para>
///
/// <para>Değişiklik geçmişi bozmuyor: <c>ServiceQuote</c> hesapladığı tutarı kendi içinde
/// saklıyor, yani verilmiş teklifler tarife değişse de tutarını koruyor. Kimin ne zaman
/// değiştirdiği denetim izinden geliyor.</para>
/// </summary>
/// <param name="Cod">Null verilirse kapıda ödeme ücreti kaldırılır.</param>
/// <param name="Peak">Null verilirse yoğun saat ücreti kaldırılır.</param>
/// <param name="Fees">
/// Mesafe/bölge kademeleri. Verilirse mevcut kademelerin <b>tamamının</b> yerine geçer;
/// null ise kademelere dokunulmaz. Boş liste kademeleri siler.
/// </param>
/// <param name="ParcelFees">Koli kademeleri; <paramref name="Fees"/> ile aynı kural.</param>
public sealed record UpdateServiceRateCommand(
    Guid Id, string ServiceName, RateCalculationMethod Method,
    long? BaseFee, long? PerUnitFee, string? PerUnitType,
    string? ServiceType = null, int? EstimatedDays = null,
    CodConfigInput? Cod = null, PeakConfigInput? Peak = null,
    IReadOnlyList<RateFeeInput>? Fees = null,
    IReadOnlyList<ParcelFeeInput>? ParcelFees = null) : IRequest<bool>, IRequiresValidation;

public sealed class UpdateServiceRateValidator : AbstractValidator<UpdateServiceRateCommand>
{
    private static readonly string[] Methods = ["flat", "percent"];

    public UpdateServiceRateValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.ServiceName).NotEmpty().WithMessage("Hizmet adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.BaseFee!.Value).GreaterThanOrEqualTo(0).When(x => x.BaseFee.HasValue);
        RuleFor(x => x.PerUnitFee!.Value).GreaterThanOrEqualTo(0).When(x => x.PerUnitFee.HasValue);

        // Hesaplama yöntemi motorun tanıdığı iki değerden biri olmalı: tanınmayan değer
        // "percent" sayılmadığı için sessizce sabit ücrete düşerdi ve tarife, yüzde
        // tanımlandığı hâlde sıfır ücret keserdi.
        When(x => x.Cod is not null, () =>
        {
            RuleFor(x => x.Cod!.CalculationMethod)
                .Must(m => Methods.Contains(m?.Trim().ToLowerInvariant()))
                .WithMessage("Kapıda ödeme yöntemi 'flat' ya da 'percent' olmalı.");

            RuleFor(x => x.Cod!.FlatFee!.Value).GreaterThanOrEqualTo(0)
                .When(x => x.Cod!.FlatFee.HasValue);

            RuleFor(x => x.Cod!.Percent!.Value).InclusiveBetween(0, 100)
                .When(x => x.Cod!.Percent.HasValue);
        });

        When(x => x.Peak is not null, () =>
        {
            RuleFor(x => x.Peak!.CalculationMethod)
                .Must(m => Methods.Contains(m?.Trim().ToLowerInvariant()))
                .WithMessage("Yoğun saat yöntemi 'flat' ya da 'percent' olmalı.");

            RuleFor(x => x.Peak!.FlatFee!.Value).GreaterThanOrEqualTo(0)
                .When(x => x.Peak!.FlatFee.HasValue);

            RuleFor(x => x.Peak!.Percent!.Value).InclusiveBetween(0, 100)
                .When(x => x.Peak!.Percent.HasValue);

            // Pencerenin bir ucu verilip diğeri boş bırakılırsa motor pencereyi tanımsız
            // sayıp ücreti her saat uyguluyor — kullanıcı ise sınırladığını sanıyor.
            RuleFor(x => x.Peak!)
                .Must(p => p.Start.HasValue == p.End.HasValue)
                .WithMessage("Yoğun saat penceresinin başlangıcı ve bitişi birlikte verilmeli.");
        });

        // Ters aralık sessizce hiçbir mesafeye uymaz: kademe tanımlanmış görünür ama
        // motor onu hiç seçmez ve fiyat taban ücrete düşer.
        RuleForEach(x => x.Fees!)
            .Must(f => f.Min is null || f.Max is null || f.Min <= f.Max)
            .WithMessage("Kademenin alt sınırı üst sınırından büyük olamaz.")
            .When(x => x.Fees is not null);

        RuleForEach(x => x.Fees!)
            .Must(f => f.Fee >= 0).WithMessage("Kademe ücreti negatif olamaz.")
            .When(x => x.Fees is not null);

        RuleForEach(x => x.ParcelFees!)
            .Must(p => p.Fee >= 0).WithMessage("Koli kademesi ücreti negatif olamaz.")
            .When(x => x.ParcelFees is not null);

        // Boyut ya da ağırlık sınırı olmayan kademe her koliye uyar; birden fazlası
        // varsa hangisinin seçileceği kayıt sırasına kalır.
        RuleFor(x => x.ParcelFees!)
            .Must(list => list.Count(p => string.IsNullOrWhiteSpace(p.Size) && p.MaxWeight is null) <= 1)
            .WithMessage("En çok bir kademe sınırsız (boyutsuz ve ağırlıksız) olabilir.")
            .When(x => x.ParcelFees is not null);
    }
}

internal sealed class UpdateServiceRateHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateServiceRateCommand, bool>
{
    public async ValueTask<bool> Handle(
        UpdateServiceRateCommand request, CancellationToken cancellationToken)
    {
        var rate = await db.ServiceRates.FirstOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (rate is null) return false;

        rate.Update(
            request.ServiceName, request.Method, request.BaseFee, request.PerUnitFee,
            request.PerUnitType, request.ServiceType, request.EstimatedDays);

        // Null = kaldır. Ekranda anahtarı kapatmanın karşılığı bu; yalnızca "varsa
        // güncelle" deseydik kapatma yolu yine olmazdı.
        if (request.Cod is { } cod)
            rate.ConfigureCod(cod.CalculationMethod, cod.FlatFee, cod.Percent);
        else
            rate.ClearCod();

        if (request.Peak is { } peak)
            rate.ConfigurePeakHours(peak.CalculationMethod, peak.FlatFee, peak.Percent, peak.Start, peak.End);
        else
            rate.ClearPeakHours();

        // Kademeler toptan değişiyor: satır satır eşleştirme, ekranda silinen bir
        // kademenin veritabanında kalmasına yol açardı. Null gelirse dokunulmuyor —
        // kademesiz yöntemlerde güncelleme mevcut satırları silmemeli.
        if (request.Fees is { } fees)
        {
            db.ServiceRateFees.RemoveRange(
                await db.ServiceRateFees.Where(f => f.ServiceRateId == rate.Id).ToListAsync(cancellationToken));

            foreach (var f in fees)
                db.ServiceRateFees.Add(ServiceRateFee.Create(
                    rate.Id, f.Fee, f.Min, f.Max, rate.Currency,
                    f.ZoneId, f.ServiceAreaId, f.Priority, f.IsFallback, f.Label));
        }

        if (request.ParcelFees is { } parcelFees)
        {
            db.ServiceRateParcelFees.RemoveRange(
                await db.ServiceRateParcelFees.Where(p => p.ServiceRateId == rate.Id).ToListAsync(cancellationToken));

            foreach (var p in parcelFees)
                db.ServiceRateParcelFees.Add(ServiceRateParcelFee.Create(
                    rate.Id, p.Fee, p.Size, p.MaxWeight, p.WeightUnit, currency: rate.Currency));
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
