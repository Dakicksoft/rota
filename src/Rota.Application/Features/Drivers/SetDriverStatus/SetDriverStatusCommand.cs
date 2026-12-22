using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Compliance;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Drivers.SetDriverStatus;

/// <summary>
/// Sürücü durumunu değiştirir — pasife alma da bunun bir hâli.
///
/// <para>Geçmişi olan sürücü silinemiyor (bkz. <c>DeleteDriverHandler</c>); "artık görev
/// vermeyin" demenin yolu <c>inactive</c>. Durum serbest metin olarak saklandığı için
/// (<c>Driver.Status</c>) izin verilen değerler burada sınırlanıyor: doğrulama olmasa
/// ekranlar tanımadığı bir durumu ham kod olarak gösterirdi.</para>
///
/// <para><b>Durum aynı zamanda çalışma-dinlenme kaydı üretir.</b> Sürücü "molada"
/// dediğinde bunun takograf karşılığı bir kayda dönüşmesi şart: dönüşmezse AETR ekranı
/// molayı hiç görmez, sürücü molasını vermiş olduğu hâlde sefere çıkamaz.</para>
/// </summary>
/// <param name="Source">
/// Kaydın kaynağı. Mobil uygulamadan gelen değişiklik sürücünün kendi beyanı
/// (<see cref="DutySource.Driver"/>), konsoldan gelen operasyon girişidir
/// (<see cref="DutySource.Manual"/>) — denetimde ikisi ayrı ağırlık taşır.
/// </param>
public sealed record SetDriverStatusCommand(
    Guid Id, string Status, DutySource Source = DutySource.Manual)
    : IRequest<bool>, IRequiresValidation;

public sealed class SetDriverStatusValidator : AbstractValidator<SetDriverStatusCommand>
{
    /// <summary>StatusLabels.Driver ile aynı küme; oradaki her değerin Türkçe karşılığı var.</summary>
    private static readonly string[] Allowed =
        ["available", "assigned", "driving", "resting", "off-duty", "inactive"];

    public SetDriverStatusValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Status)
            .NotEmpty().WithMessage("Durum zorunludur.")
            .Must(s => Allowed.Contains(s?.Trim().ToLowerInvariant()))
            .WithMessage($"Geçersiz durum. Beklenen: {string.Join(", ", Allowed)}.");
    }
}

internal sealed class SetDriverStatusHandler(IApplicationDbContext db, IDrivingHoursService hours)
    : IRequestHandler<SetDriverStatusCommand, bool>
{
    public async ValueTask<bool> Handle(SetDriverStatusCommand request, CancellationToken cancellationToken)
    {
        var driver = await db.Drivers.FirstOrDefaultAsync(d => d.Id == request.Id, cancellationToken);
        if (driver is null) return false;

        driver.SetStatus(request.Status);
        await db.SaveChangesAsync(cancellationToken);

        if (DutyRecord.ActivityForDriverStatus(request.Status) is { } activity)
        {
            await hours.StartActivityAsync(
                driver.Id, activity, source: request.Source, ct: cancellationToken);
        }
        else if (request.Status.Trim().ToLowerInvariant() == "inactive")
        {
            // Pasife alınan sürücünün açık kaydı kapatılmazsa sonsuza dek "sürüyor"
            // sayılır ve haftalık toplamı şişirmeye devam eder.
            await hours.CloseActivityAsync(driver.Id, ct: cancellationToken);
        }

        return true;
    }
}
