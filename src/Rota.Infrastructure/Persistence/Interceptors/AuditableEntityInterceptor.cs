using System.Globalization;
﻿using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Rota.Infrastructure.Persistence.Interceptors;
#nullable disable warnings

/// <summary>
/// Interceptor for auditing entity changes.
/// </summary>
public class AuditableEntityInterceptor : SaveChangesInterceptor
{
    private readonly ICurrentUserAccessor _currentUserAccessor;
    private readonly IDbContextFactory<ApplicationDbContext> _dbContextFactory;
    private readonly IDateTime _dateTime;
    private List<AuditTrail> _temporaryAuditTrailList = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="AuditableEntityInterceptor"/> class.
    /// </summary>
    /// <param name="currentUserService">The current user service.</param>
    /// <param name="dateTime">The date and time service.</param>
    public AuditableEntityInterceptor(IServiceProvider serviceProvider, IDateTime dateTime)
    {
        _currentUserAccessor = serviceProvider.GetRequiredService<ICurrentUserAccessor>();
        _dbContextFactory = serviceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
        _dateTime = dateTime;
    }

    /// <inheritdoc/>
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        var context = eventData.Context;
        if (context == null) return await base.SavingChangesAsync(eventData, result, cancellationToken);

        UpdateAuditableEntities(context);
        _temporaryAuditTrailList = GenerateAuditTrails(context);

        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    /// <inheritdoc/>
    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        var context = eventData.Context;
        var saveResult = await base.SavedChangesAsync(eventData, result, cancellationToken);
        if (context != null)
        {
            await FinalizeAuditTrailsAsync(context, cancellationToken);
        }

        return saveResult;
    }

    public override async Task SaveChangesFailedAsync(DbContextErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await base.SaveChangesFailedAsync(eventData, cancellationToken);
        var context = eventData.Context;
        var exception = eventData.Exception;
        if (context != null)
        {
            var errorMessage = exception.InnerException != null ? exception.InnerException.Message : exception.Message;
            foreach (var auditTrail in _temporaryAuditTrailList)
            {
                auditTrail.ErrorMessage = errorMessage;
            }

            await SaveAuditTrailsWithNewContextAsync(_temporaryAuditTrailList, cancellationToken);
        }
    }

    private void UpdateAuditableEntities(DbContext context)
    {
        var userId = _currentUserAccessor.UserId;
        var now = _dateTime.Now;

        foreach (var entry in context.ChangeTracker.Entries<IAuditableEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    SetCreationAuditInfo(entry.Entity, userId, now);
                    break;

                case EntityState.Modified:
                    SetModificationAuditInfo(entry.Entity, userId, now);
                    break;

                case EntityState.Deleted:
                    SetDeletionAuditInfo(entry, userId, now);
                    break;

                case EntityState.Unchanged when entry.HasChangedOwnedEntities():
                    SetModificationAuditInfo(entry.Entity, userId, now);
                    break;
            }
        }
    }

    private static void SetCreationAuditInfo(IAuditableEntity entity, Guid? userId, DateTime now)
    {
        entity.CreatedBy = userId;
        entity.Created = now;
    }

    private static void SetModificationAuditInfo(IAuditableEntity entity, Guid? userId, DateTime now)
    {
        entity.LastModifiedBy = userId;
        entity.LastModified = now;
    }

    /// <summary>
    /// Silme yerine damgalama (soft delete).
    ///
    /// <para><b>Neden iki alan tek tek yazılıyor:</b> eskiden burada doğrudan
    /// <c>entry.State = EntityState.Modified</c> vardı. EF'te bu atama <i>bütün</i>
    /// sütunları değişmiş sayar ve UPDATE cümlesine hepsini koyar — otuz sütunluk bir
    /// kaydı silmek otuz sütunu yeniden yazmak demekti.</para>
    ///
    /// <para><b>Somut zararı:</b> silme işlemi kendi okuduğu eski değerleri bütün sütunlara
    /// geri basıyordu, yani araya giren bir güncellemeyi sessizce siliyordu. Bir kullanıcı
    /// aracın adını değiştirirken başka biri o aracı silerse, silme işlemi adı eski hâline
    /// döndürüyordu. Çoğu varlık <see cref="IVersioned"/> değil, dolayısıyla iyimser kilit
    /// de bu durumu yakalamıyor; tek koruma UPDATE'i dar tutmak.
    /// <c>SoftDeleteTests.Damgalama_aradaki_guncellemeyi_ezmiyor</c> bu senaryoyu koruyor.</para>
    ///
    /// <para>Artık yalnızca <c>Deleted</c> ve <c>DeletedBy</c> yazılıyor. Unchanged'e
    /// çekip <c>CurrentValue</c> atamak, EF'in bu iki alanı değişmiş işaretlemesini
    /// sağlıyor; gerisi UPDATE'e girmiyor.</para>
    /// </summary>
    private static void SetDeletionAuditInfo(EntityEntry entry, Guid? userId, DateTime now)
    {
        if (entry.Entity is not ISoftDelete) return;

        entry.State = EntityState.Unchanged;

        entry.Property(nameof(ISoftDelete.Deleted)).CurrentValue = now;
        entry.Property(nameof(ISoftDelete.DeletedBy)).CurrentValue = userId;
    }

    private List<AuditTrail> GenerateAuditTrails(DbContext context)
    {
        var userId = _currentUserAccessor.UserId;
        var now = _dateTime.Now;
        var auditTrails = new List<AuditTrail>();

        foreach (var entry in context.ChangeTracker.Entries<IAuditTrial>())
        {
            if (IsValidAuditEntry(entry))
            {
                var auditTrail = CreateAuditTrail(entry, userId, now, entry.DebugView.LongView);
                auditTrails.Add(auditTrail);
            }
        }

        return auditTrails;
    }

    private static bool IsValidAuditEntry(EntityEntry entry)
    {
        return entry.Entity is not AuditTrail && entry.State != EntityState.Detached &&
               entry.State != EntityState.Unchanged;
    }

    private AuditTrail CreateAuditTrail(EntityEntry entry, Guid? userId, DateTime now, string? debugView)
    {
        var auditTrail = new AuditTrail
        {
            Id = Guid.CreateVersion7(),
            TableName = entry.Entity.GetType().Name,
            // Kiracı önce kaydın kendisinden alınır: arka plan işlerinde oturum yoktur
            // ama değiştirilen kaydın şirketi bellidir.
            CompanyId = entry.Entity is ICompanyScoped scoped && scoped.CompanyId != Guid.Empty
                ? scoped.CompanyId
                : _currentUserAccessor.CompanyId ?? Guid.Empty,
            UserId = userId,
            DateTime = now,
            AffectedColumns = new List<string>(),
            NewValues = new Dictionary<string, object?>(),
            OldValues = new Dictionary<string, object?>(),
            DebugView = debugView
        };

        foreach (var property in entry.Properties)
        {
            if (property.IsTemporary)
            {
                auditTrail.TemporaryProperties.Add(property);
                continue;
            }

            var propertyName = property.Metadata.Name;
            if (property.Metadata.IsPrimaryKey() && property.CurrentValue != null)
            {
                auditTrail.PrimaryKey[propertyName] = property.CurrentValue;
                continue;
            }

            switch (entry.State)
            {
                case EntityState.Added:
                    auditTrail.AuditType = AuditType.Create;
                    if (property.CurrentValue != null)
                        auditTrail.NewValues[propertyName] = ToJsonSafe(property.CurrentValue);
                    break;

                case EntityState.Deleted:
                    auditTrail.AuditType = AuditType.Delete;
                    if (property.OriginalValue != null)
                        auditTrail.OldValues[propertyName] = ToJsonSafe(property.OriginalValue);
                    break;

                case EntityState.Modified
                    when property.IsModified && !Equals(property.OriginalValue, property.CurrentValue):
                    auditTrail.AuditType = AuditType.Update;
                    auditTrail.AffectedColumns.Add(propertyName);
                    if (property.OriginalValue != null)
                        auditTrail.OldValues[propertyName] = ToJsonSafe(property.OriginalValue);
                    if (property.CurrentValue != null)
                        auditTrail.NewValues[propertyName] = ToJsonSafe(property.CurrentValue);
                    break;
            }
        }

        return auditTrail;
    }

    /// <summary>
    /// Değeri jsonb'ye yazılabilir hâle getirir.
    ///
    /// <para><b>Neden gerekli:</b> denetim değerleri jsonb sütununa serileştirilir.
    /// Coğrafi <c>Point</c> gibi karmaşık tiplerin Z koordinatı <c>NaN</c> gelir ve
    /// System.Text.Json bunu yazamayıp tüm kaydı düşürür — yani araç konumu güncellenen
    /// her işlem hata verirdi. Sayı olmayan her şey metne çevrilir; denetim ekranı
    /// zaten değerleri metin olarak gösterir.</para>
    /// </summary>
    private static object? ToJsonSafe(object? value) => value switch
    {
        null => null,
        double d => double.IsFinite(d) ? d : d.ToString(CultureInfo.InvariantCulture),
        float f => float.IsFinite(f) ? f : f.ToString(CultureInfo.InvariantCulture),
        string or bool or byte or sbyte or short or ushort or int or uint or long or ulong
            or decimal or Guid or DateTime or DateTimeOffset or DateOnly or TimeOnly or Enum => value,
        _ => value.ToString(),
    };

    private async Task FinalizeAuditTrailsAsync(DbContext context, CancellationToken cancellationToken)
    {
        if (_temporaryAuditTrailList.Any())
        {
            foreach (var auditTrail in _temporaryAuditTrailList)
            {
                foreach (var prop in auditTrail.TemporaryProperties)
                {
                    if (prop.Metadata.IsPrimaryKey() && prop.CurrentValue != null)
                    {
                        auditTrail.PrimaryKey[prop.Metadata.Name] = prop.CurrentValue;
                    }
                    else if (auditTrail.NewValues != null && prop.CurrentValue != null)
                    {
                        auditTrail.NewValues[prop.Metadata.Name] = prop.CurrentValue;
                    }
                }
            }

            await context.AddRangeAsync(_temporaryAuditTrailList, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            _temporaryAuditTrailList.Clear();
        }
    }

    private async Task SaveAuditTrailsWithNewContextAsync(List<AuditTrail> auditTrails,
        CancellationToken cancellationToken)
    {
        if (_temporaryAuditTrailList.Any())
        {
            foreach (var auditTrail in _temporaryAuditTrailList)
            {
                foreach (var prop in auditTrail.TemporaryProperties)
                {
                    if (prop.Metadata.IsPrimaryKey() && prop.CurrentValue != null)
                    {
                        auditTrail.PrimaryKey[prop.Metadata.Name] = prop.CurrentValue;
                    }
                    else if (auditTrail.NewValues != null && prop.CurrentValue != null)
                    {
                        auditTrail.NewValues[prop.Metadata.Name] = prop.CurrentValue;
                    }
                }
            }

            var dbcontext = _dbContextFactory.CreateDbContext();
            await dbcontext.AddRangeAsync(auditTrails, cancellationToken);
            await dbcontext.SaveChangesAsync(cancellationToken);

            _temporaryAuditTrailList.Clear();
        }
    }
}

public static class Extensions
{
    /// <summary>
    /// Checks if the entity entry has any owned entities that have been added or modified.
    /// </summary>
    /// <param name="entry">The entity entry.</param>
    /// <returns><c>true</c> if the entity entry has changed owned entities; otherwise, <c>false</c>.</returns>
    public static bool HasChangedOwnedEntities(this EntityEntry entry)
    {
        return entry.References.Any(r =>
            r.TargetEntry != null &&
            r.TargetEntry.Metadata.IsOwned() &&
            (r.TargetEntry.State == EntityState.Added || r.TargetEntry.State == EntityState.Modified));
    }
}
