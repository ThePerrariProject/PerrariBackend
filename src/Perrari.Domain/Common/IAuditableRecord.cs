namespace Perrari.Domain.Common;

/// <summary>
/// Variante de <see cref="IAuditable"/> para entidades sin <see cref="BaseEntity"/> (por ejemplo tablas
/// de relacion con clave compuesta) que indican explicitamente que identificador se guarda en record_id.
/// </summary>
public interface IAuditableRecord : IAuditable
{
    Guid GetAuditRecordId();
}
