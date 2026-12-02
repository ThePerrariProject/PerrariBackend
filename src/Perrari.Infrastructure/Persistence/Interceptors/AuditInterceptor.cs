using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Perrari.Application.Interfaces.Services;
using Perrari.Domain.Common;
using Perrari.Domain.Entities.Auditorias;
using Perrari.Domain.Entities.Security;

namespace Perrari.Infrastructure.Persistence.Interceptors;

public class AuditInterceptor(ICurrentUserService currentUserService, TimeProvider timeProvider) : SaveChangesInterceptor
{
    private const int MaxIpLength = 45;

    private static readonly HashSet<string> ExcludedProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "passwordhash",
        "password_hash",
        "secret",
        "secret_encrypted",
        "secretencrypted",
        "code_hash",
        "codehash",
        "token_hash",
        "tokenhash",
        "replaced_by_token_hash",
        "replacedbytokenhash",
        "security_stamp",
        "securitystamp"
    };

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is not null)
            CaptureAuditEntries(eventData.Context);

        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not null)
            CaptureAuditEntries(eventData.Context);

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    internal void CaptureAuditEntries(DbContext context)
    {
        var entries = context.ChangeTracker.Entries()
            .Where(e => e.Entity is IAuditable &&
                        !IsExcludedEntity(e.Entity) &&
                        (e.State == EntityState.Added || e.State == EntityState.Modified || e.State == EntityState.Deleted))
            .ToList();

        if (entries.Count == 0)
            return;

        var userId = currentUserService.UserId;
        var rawIp = !string.IsNullOrWhiteSpace(currentUserService.IpAddress)
            ? currentUserService.IpAddress.Trim()
            : "system";
        var ipAddress = rawIp.Length > MaxIpLength ? rawIp[..MaxIpLength] : rawIp;
        var now = timeProvider.GetUtcNow().UtcDateTime;

        var auditLogs = new List<AuditLog>();

        foreach (var entry in entries)
        {
            var tableName = (entry.Metadata.GetTableName() ?? entry.Metadata.ClrType.Name).ToUpperInvariant();
            var recordId = ResolveRecordId(entry);

            var action = entry.State switch
            {
                EntityState.Added => "INSERT",
                EntityState.Modified => "UPDATE",
                EntityState.Deleted => "DELETE",
                _ => string.Empty
            };

            if (string.IsNullOrEmpty(action))
                continue;

            var oldValues = new Dictionary<string, object?>();
            var newValues = new Dictionary<string, object?>();

            foreach (var property in entry.Properties)
            {
                var propName = property.Metadata.Name;
                var colName = property.Metadata.GetColumnName();

                if (ExcludedProperties.Contains(propName) || (colName is not null && ExcludedProperties.Contains(colName)))
                    continue;

                var key = colName ?? propName;

                switch (entry.State)
                {
                    case EntityState.Added:
                        newValues[key] = property.CurrentValue;
                        break;

                    case EntityState.Deleted:
                        oldValues[key] = property.OriginalValue;
                        break;

                    case EntityState.Modified:
                        if (property.IsModified && !Equals(property.OriginalValue, property.CurrentValue))
                        {
                            oldValues[key] = property.OriginalValue;
                            newValues[key] = property.CurrentValue;
                        }
                        break;
                }
            }

            // Si es un UPDATE pero no hubo cambios en propiedades auditables (ej. solo cambio un secreto), omitir
            if (entry.State == EntityState.Modified && oldValues.Count == 0 && newValues.Count == 0)
                continue;

            var oldJson = oldValues.Count > 0 ? JsonSerializer.Serialize(oldValues) : null;
            var newJson = newValues.Count > 0 ? JsonSerializer.Serialize(newValues) : null;

            auditLogs.Add(AuditLog.Create(
                tableName: tableName,
                recordId: recordId,
                action: action,
                oldValues: oldJson,
                newValues: newJson,
                userId: userId,
                ipAddress: ipAddress,
                createdAt: now));
        }

        if (auditLogs.Count > 0)
            context.Set<AuditLog>().AddRange(auditLogs);
    }

    private static bool IsExcludedEntity(object entity)
        => entity is AuditLog
            or AuthEvent
            or RefreshToken
            or PasswordResetToken
            or UserTotp
            or RecoveryCode;

    private static Guid ResolveRecordId(EntityEntry entry)
    {
        if (entry.Entity is IAuditableRecord auditableRecord)
        {
            var customId = auditableRecord.GetAuditRecordId();
            if (customId != Guid.Empty)
                return customId;
        }

        if (entry.Entity is BaseEntity baseEntity && baseEntity.Id != Guid.Empty)
            return baseEntity.Id;

        var primaryKey = entry.Metadata.FindPrimaryKey();
        if (primaryKey is not null)
        {
            foreach (var pkProp in primaryKey.Properties)
            {
                var propEntry = entry.Property(pkProp.Name);
                if (propEntry.CurrentValue is Guid currentGuid && currentGuid != Guid.Empty)
                    return currentGuid;
                if (propEntry.OriginalValue is Guid originalGuid && originalGuid != Guid.Empty)
                    return originalGuid;
            }
        }

        return Guid.Empty;
    }
}
