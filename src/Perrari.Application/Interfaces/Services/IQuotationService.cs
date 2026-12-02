using Perrari.Application.Common;
using Perrari.Application.DTOs.Ventas;

namespace Perrari.Application.Interfaces.Services;

public interface IQuotationService
{
    Task<QuotationSimulationDto> SimulateAsync(SimulateQuotationDto dto, CancellationToken ct = default);

    Task<QuotationDetailDto> CreateAsync(CreateQuotationDto dto, CancellationToken ct = default);

    Task<PagedResult<QuotationListItemDto>> ListAsync(QuotationListQueryDto query, CancellationToken ct = default);

    Task<QuotationDetailDto> GetAsync(Guid id, CancellationToken ct = default);

    Task<QuotationDetailDto> CancelAsync(Guid id, CancellationToken ct = default);
}
