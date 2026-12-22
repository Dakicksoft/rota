// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.


using Rota.Domain.Common;
using Rota.Domain.Identities;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Rota.Domain.Entities;

/// <summary>
/// Değişiklik kaydı: kim, ne zaman, hangi kaydın hangi alanını değiştirdi.
///
/// <para><b>Kiracı kapsamı şart:</b> denetim izi ekranı olmadan bu tablo görünmüyordu.
/// Görünür hâle geldiği anda başka şirketin kaydını göstermemesi gerekir; bu yüzden
/// <see cref="ICompanyScoped"/> uygulanır ve global filtre devreye girer.</para>
/// </summary>
public class AuditTrail : IEntity<Guid>, ICompanyScoped
{
    public Guid Id { get; set; }

    /// <summary>Değişikliğin ait olduğu şirket; sistem bağlamında boş kalabilir.</summary>
    public Guid CompanyId { get; set; }

    public Guid? UserId { get; set; }
    public virtual ApplicationUser? Owner { get; set; }
    public AuditType AuditType { get; set; }
    public string? TableName { get; set; }
    public DateTime DateTime { get; set; }
    public Dictionary<string, object?>? OldValues { get; set; }
    public Dictionary<string, object?>? NewValues { get; set; }
    public List<string>? AffectedColumns { get; set; }
    public Dictionary<string, object> PrimaryKey { get; set; } = new();
    public List<PropertyEntry> TemporaryProperties { get; } = new();
    public bool HasTemporaryProperties => TemporaryProperties.Any();
    public string? DebugView { get; set; }
    public string? ErrorMessage { get; set; }
}

public enum AuditType
{
    None,
    Create,
    Update,
    Delete,

    /// <summary>
    /// Okuma erişimi. Yalnızca özel nitelikli veri için yazılır: sürücü sağlık raporu
    /// gibi belgelerde "kim ne zaman indirdi" sorusunun cevabı KVKK kapsamında
    /// gerekli, değişiklik izinden ayrı bir kayıttır.
    /// </summary>
    Access
}
