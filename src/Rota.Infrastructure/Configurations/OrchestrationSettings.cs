namespace Rota.Infrastructure.Configurations;

/// <summary>Orkestrasyon (rota optimizasyonu) yapılandırması. <c>appsettings</c> <c>Orchestration</c> bölümü.</summary>
public sealed class OrchestrationSettings
{
    public const string Key = "Orchestration";

    /// <summary><c>greedy</c> (yerleşik, varsayılan) | <c>vroom</c> (harici VROOM sunucusu).</summary>
    public string Optimizer { get; set; } = "greedy";

    public string VroomBaseUrl { get; set; } = "http://localhost:3000";
}
