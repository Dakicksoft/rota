// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

using Rota.Domain.Common;

namespace Rota.Domain.Entities;

public class ApiCallLog : BaseEntity
{
    public Guid UserId { get; set; }
    public string Endpoint { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string? CardId { get; set; }
    public DateTime CallTime { get; set; }
    public int ResponseCode { get; set; }
    public double ResponseTimeMs { get; set; }
    public string? ErrorMessage { get; set; }
    public string IpAddress { get; set; } = string.Empty;
}
