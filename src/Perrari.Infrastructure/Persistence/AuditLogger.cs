using System.Text.Json;
using Perrari.Application.Interfaces.Services;
using Perrari.Domain.Entities.Auditorias;

namespace Perrari.Infrastructure.Persistence;

public class AuditLogger(
    PerrariDbContext db,
    ICurrentUserService currentUserService,
    TimeProvider timeProvider) : IAuditLogger
{
    private const int MaxIpLength = 45;

    public async Task LogAsync(
        string tableName,
        Guid recordId,
        string action,
        object? oldValues,
        object? newValues,
        DateTime? createdAt = null,
        CancellationToken ct = default)
    {
        var rawIp = !string.IsNullOrWhiteSpace(currentUserService.IpAddress)
            ? currentUserService.IpAddress.Trim()
            : "system";
        var ipAddress = rawIp.Length > MaxIpLength ? rawIp[..MaxIpLength] : rawIp;

        var oldJson = oldValues is not null ? JsonSerializer.Serialize(oldValues) : null;
        var newJson = newValues is not null ? JsonSerializer.Serialize(newValues) : null;

        var entry = AuditLog.Create(
            tableName: tableName.Trim().ToUpperInvariant(),
            recordId: recordId,
            action: action.Trim().ToUpperInvariant(),
            oldValues: oldJson,
            newValues: newJson,
            userId: currentUserService.UserId,
            ipAddress: ipAddress,
            createdAt: createdAt ?? timeProvider.GetUtcNow().UtcDateTime);

        await db.AuditLogs.AddAsync(entry, ct);
    }
}
