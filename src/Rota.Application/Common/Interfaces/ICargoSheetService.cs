using Rota.Application.Features.LoadPlans;

namespace Rota.Application.Common.Interfaces;

/// <summary>Excel'den okunan yük listesi.</summary>
/// <param name="Errors">Alınamayan satırlar ve nedenleri ("5. satır: ölçü eksik").</param>
public sealed record CargoSheetResult(IReadOnlyList<ManualCargoInput> Items, IReadOnlyList<string> Errors);

/// <summary>Yük listesinin Excel şablonu ve okunması.</summary>
public interface ICargoSheetService
{
    byte[] CreateTemplate();

    /// <summary>
    /// İlk sayfayı okur. Başlıklar adlarından tanınır (sıra önemsiz); hatalı satır listeyi
    /// düşürmez, nedeniyle bildirilir.
    /// </summary>
    /// <param name="defaultUnit">Başlıkta birim yazmıyorsa ölçü birimi: <c>mm</c>, <c>cm</c> ya da <c>m</c>.</param>
    CargoSheetResult Read(Stream content, string defaultUnit);
}
