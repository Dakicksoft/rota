using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Rota.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Çok-kiracılık <b>yazma</b> tarafı: eklenen <see cref="ICompanyScoped"/> entity'lere aktif
/// şirketin (tenant) <c>CompanyId</c>'sini otomatik atar. Okuma tarafı
/// <see cref="ApplicationDbContext"/> içindeki global query filter ile sağlanır.
/// </summary>
public sealed class TenantInterceptor(ICurrentUserAccessor currentUser) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ApplyTenant(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData, InterceptionResult<int> result)
    {
        ApplyTenant(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    private void ApplyTenant(DbContext? context)
    {
        if (context is null || currentUser.CompanyId is not { } companyId)
            return;

        foreach (var entry in context.ChangeTracker.Entries<ICompanyScoped>())
        {
            if (entry.State == EntityState.Added && entry.Entity.CompanyId == Guid.Empty)
                entry.Entity.CompanyId = companyId;
        }
    }
}
