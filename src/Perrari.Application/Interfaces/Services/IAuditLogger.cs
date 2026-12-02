namespace Perrari.Application.Interfaces.Services;

/// <summary>
/// Registra entradas explícitas en audit_logs para operaciones críticas que ejecutan SQL directo
/// (como ExecuteUpdateAsync) sin pasar por el ChangeTracker de EF Core.
/// </summary>
public interface IAuditLogger
{
    Task LogAsync(
        string tableName,
        Guid recordId,
        string action,
        object? oldValues,
        object? newValues,
        DateTime? createdAt = null,
        CancellationToken ct = default);
}
