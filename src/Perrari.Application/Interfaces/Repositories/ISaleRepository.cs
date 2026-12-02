using Perrari.Domain.Entities.Clientes;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Ventas;

namespace Perrari.Application.Interfaces.Repositories;

/// <summary>Venta con su cliente, vehículo, asesor y folio de cotización, lista para armar un DTO.</summary>
public record SaleRow(Sale Sale, Client Client, Vehicle Vehicle, string? AdvisorName, string? QuotationNumber);

/// <summary>FromUtc se incluye y ToUtcExclusive no.</summary>
public record SaleSearchCriteria(
    string? Search, Guid? ClientId, Guid? VehicleId, Guid? UserId, string? Status, string? PaymentMethod,
    DateTime? FromUtc, DateTime? ToUtcExclusive, int Page, int PageSize);

public interface ISaleRepository
{
    /// <summary>Entidad con seguimiento, para modificarla.</summary>
    Task<Sale?> GetByIdAsync(Guid id, CancellationToken ct = default);

    /// <summary>Lectura sin seguimiento, siempre fresca desde la base.</summary>
    Task<SaleRow?> GetRowAsync(Guid id, CancellationToken ct = default);

    Task<(IReadOnlyList<SaleRow> Items, int TotalCount)> SearchAsync(SaleSearchCriteria criteria, CancellationToken ct = default);

    Task AddAsync(Sale sale, CancellationToken ct = default);

    /// <summary>Último consecutivo usado con ese prefijo (ej. "VTA-2026-"). 0 si no hay.</summary>
    Task<int> GetLastSequenceAsync(string prefix, CancellationToken ct = default);
}
