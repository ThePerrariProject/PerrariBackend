using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Ventas;

namespace Perrari.Application.Interfaces.Repositories;

/// <summary>Cotización con los datos de su cliente, vehículo y asesor, lista para armar un DTO.</summary>
public record QuotationRow(Quotation Quotation, string ClientName, string ClientRfc, Vehicle Vehicle, string? AdvisorName);

/// <summary>Today sirve para que ACTIVE y EXPIRED tomen en cuenta la vigencia.</summary>
public record QuotationSearchCriteria(
    string? Search, Guid? ClientId, Guid? VehicleId, Guid? UserId, string? Status, DateOnly Today, int Page, int PageSize);

public interface IQuotationRepository
{
    /// <summary>Entidad con seguimiento, para modificarla.</summary>
    Task<Quotation?> GetByIdAsync(Guid id, CancellationToken ct = default);

    /// <summary>Lectura sin seguimiento, siempre fresca desde la base.</summary>
    Task<QuotationRow?> GetRowAsync(Guid id, CancellationToken ct = default);

    Task<(IReadOnlyList<QuotationRow> Items, int TotalCount)> SearchAsync(QuotationSearchCriteria criteria, CancellationToken ct = default);

    Task AddAsync(Quotation quotation, CancellationToken ct = default);

    /// <summary>Último consecutivo usado con ese prefijo (ej. "COT-2026-"). 0 si no hay.</summary>
    Task<int> GetLastSequenceAsync(string prefix, CancellationToken ct = default);
}
