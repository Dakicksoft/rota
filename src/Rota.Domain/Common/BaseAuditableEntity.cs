// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Rota.Domain.Common;

public abstract class BaseAuditableEntity : BaseEntity, IAuditableEntity
{
    public virtual DateTime? Created { get; set; }

    public virtual Guid? CreatedBy { get; set; }

    public virtual DateTime? LastModified { get; set; }

    public virtual Guid? LastModifiedBy { get; set; }
}

public interface IAuditableEntity
{
    DateTime? Created { get; set; }

    Guid? CreatedBy { get; set; }

    DateTime? LastModified { get; set; }

    Guid? LastModifiedBy { get; set; }
}
