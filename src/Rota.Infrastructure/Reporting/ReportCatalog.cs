using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;

namespace Rota.Infrastructure.Reporting;

/// <summary>
/// Anlamsal katalog — bütün veri kümelerinin tek kaydı.
///
/// <para>Kümeler durumsuz: kaynak sorgu her çalıştırmada verilen <c>DbContext</c> üzerinden
/// kuruluyor. Bu yüzden katalog tekil (singleton) olarak kaydedilebiliyor ve tanım listesi
/// istek başına yeniden üretilmiyor.</para>
/// </summary>
internal sealed class ReportCatalog : IReportCatalog
{
    private readonly Dictionary<string, ReportDatasetBase> _datasets;
    private readonly List<ReportDatasetInfo> _described;

    public ReportCatalog()
    {
        var datasets = OperationsDatasets.All()
            .Concat(FleetDatasets.All())
            .Concat(FinanceDatasets.All())
            .Concat(InventoryDatasets.All())
            .ToList();

        _datasets = datasets.ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);
        _described = datasets.Select(d => d.Describe()).ToList();
    }

    public IReadOnlyList<ReportDatasetInfo> All => _described;

    public IReadOnlyList<ReportDatasetInfo> AvailableFor(IEnumerable<string> permissions)
    {
        var granted = permissions.ToHashSet(StringComparer.OrdinalIgnoreCase);

        return _described
            .Where(d => PermissionMatcher.IsGranted(granted, d.RequiredPermission))
            .ToList();
    }

    public ReportDatasetInfo? Find(string key) =>
        _datasets.TryGetValue(key ?? "", out var dataset) ? dataset.Describe() : null;

    /// <summary>Çalıştırılabilir küme — yalnızca motor kullanır.</summary>
    internal ReportDatasetBase? Resolve(string? key) =>
        key is not null && _datasets.TryGetValue(key, out var dataset) ? dataset : null;
}
