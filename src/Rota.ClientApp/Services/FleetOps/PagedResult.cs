namespace Rota.ClientApp.Services.FleetOps;

/// <summary>API'nin <c>PaginatedResult&lt;T&gt;</c> yanıtının ClientApp karşılığı.</summary>
public sealed class PagedResult<T>
{
    public List<T> Items { get; set; } = new();
    public int TotalItems { get; set; }
    public int CurrentPage { get; set; }
    public int TotalPages { get; set; }
}
