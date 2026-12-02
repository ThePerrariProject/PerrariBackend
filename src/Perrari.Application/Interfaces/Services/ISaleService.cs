using Perrari.Application.Common;
using Perrari.Application.DTOs.Ventas;

namespace Perrari.Application.Interfaces.Services;

public interface ISaleService
{
    Task<PagedResult<SaleListItemDto>> ListAsync(SaleListQueryDto query, CancellationToken ct = default);

    Task<PagedResult<SaleListItemDto>> ListByClientAsync(Guid clientId, SaleListQueryDto query, CancellationToken ct = default);

    Task<SaleDetailDto> GetAsync(Guid id, CancellationToken ct = default);

    Task<SaleReceiptDto> GetReceiptAsync(Guid id, CancellationToken ct = default);

    /// <summary>Cierra la venta de un vehículo apartado por quien la cierra, en una sola transacción.</summary>
    Task<SaleDetailDto> CloseAsync(CloseSaleDto dto, CancellationToken ct = default);

    /// <summary>Solo el administrador o el asesor que cerró la venta. El vehículo vuelve a AVAILABLE.</summary>
    Task<SaleDetailDto> CancelAsync(Guid id, CancelSaleDto dto, CancellationToken ct = default);
}