using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Rota.Domain.Common;

namespace Rota.Infrastructure.Persistence.Interceptors;

/// <summary>
/// <see cref="IVersioned"/> varlıklarının sürümünü her güncellemede artırır.
///
/// <para>Artırmayı servislere bırakmak, tek bir yolun unutulmasıyla korumanın sessizce
/// devre dışı kalması demekti. Burada tek yerde ve istisnasız yapılıyor.</para>
///
/// <para>EF, <c>WHERE</c> koşulunda alanın <i>özgün</i> değerini kullanır; biz güncel
/// değeri artırdığımız için karşılaştırma bozulmaz.</para>
/// </summary>
public sealed class ConcurrencyVersionInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData, InterceptionResult<int> result)
    {
        Bump(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Bump(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void Bump(DbContext? context)
    {
        if (context is null) return;

        foreach (var entry in context.ChangeTracker.Entries<IVersioned>())
        {
            if (entry.State == EntityState.Modified) entry.Entity.Version++;
        }
    }
}
