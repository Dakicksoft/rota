using System.Text.Json;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;

namespace Rota.Infrastructure.Reporting;

/// <summary>İstek kapsamında son rapor sonucunu tutan basit tampon.</summary>
internal sealed class ReportResultBuffer : IReportResultBuffer
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public ReportResult? Latest { get; private set; }
    public string? LatestSpecJson { get; private set; }

    public void Set(ReportSpec spec, ReportResult result)
    {
        Latest = result;
        LatestSpecJson = JsonSerializer.Serialize(spec, Json);
    }
}
