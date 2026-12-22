using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Analytics.GetSetupStatus;

/// <summary>
/// Yeni şirketin ilk teslimata kadar tamamlaması gereken adımların durumu.
///
/// <para>Her alan "bu adım tamamlandı mı" sorusunun yanıtı. Sayı değil boolean
/// tutuluyor: kontrol paneli "kaç araç var" bilgisini zaten metriklerden alıyor,
/// burada sorulan tek şey adımın kapanıp kapanmadığı. Bu sayede sorgu beş
/// <c>EXISTS</c> ifadesine iniyor — <c>COUNT</c> tabloyu tararken EXISTS ilk
/// satırda duruyor.</para>
/// </summary>
public sealed record SetupStatusDto(
    bool HasVehicle,
    bool HasDriver,
    bool HasPlace,
    bool HasServiceRate,
    bool HasOrder)
{
    /// <summary>Tamamlanan adım sayısı — ilerleme çubuğu bunu kullanıyor.</summary>
    public int CompletedSteps =>
        (HasVehicle ? 1 : 0) + (HasDriver ? 1 : 0) + (HasPlace ? 1 : 0) +
        (HasServiceRate ? 1 : 0) + (HasOrder ? 1 : 0);

    public int TotalSteps => 5;

    /// <summary>
    /// Hepsi tamamlandıysa kurulum kartı gösterilmiyor. Kullanıcının bir daha
    /// görmek istemesi beklenmiyor; rehber menüde kalıcı olarak duruyor.
    /// </summary>
    public bool IsComplete => CompletedSteps == TotalSteps;
}

public sealed record GetSetupStatusQuery : IRequest<SetupStatusDto>;

internal sealed class GetSetupStatusHandler(IApplicationDbContext db)
    : IRequestHandler<GetSetupStatusQuery, SetupStatusDto>
{
    public async ValueTask<SetupStatusDto> Handle(GetSetupStatusQuery request, CancellationToken cancellationToken)
    {
        // Sorgular sırayla çalışıyor: EF Core'da tek DbContext eşzamanlı sorguya
        // izin vermiyor. Beşi de EXISTS olduğu için toplam maliyet ihmal edilebilir.
        var hasVehicle = await db.Vehicles.AsNoTracking().AnyAsync(cancellationToken);
        var hasDriver = await db.Drivers.AsNoTracking().AnyAsync(cancellationToken);
        var hasPlace = await db.Places.AsNoTracking().AnyAsync(cancellationToken);
        var hasServiceRate = await db.ServiceRates.AsNoTracking().AnyAsync(cancellationToken);
        var hasOrder = await db.Orders.AsNoTracking().AnyAsync(cancellationToken);

        return new SetupStatusDto(hasVehicle, hasDriver, hasPlace, hasServiceRate, hasOrder);
    }
}
