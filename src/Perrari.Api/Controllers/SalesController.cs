using Microsoft.AspNetCore.Mvc;
using Perrari.Api.Extensions;
using Perrari.Application.Common;
using Perrari.Application.DTOs.Ventas;
using Perrari.Application.Interfaces.Services;

namespace Perrari.Api.Controllers;

[ApiController]
[Route("api/sales")]
public class SalesController(ISaleService saleService) : ControllerBase
{
    [HttpGet]
    [HasPermission("SALES:READ")]
    public async Task<ActionResult<PagedResult<SaleListItemDto>>> List(
        [FromQuery] SaleListQueryDto query,
        CancellationToken ct)
    {
        return Ok(await saleService.ListAsync(query, ct));
    }

    [HttpGet("{id:guid}")]
    [HasPermission("SALES:READ")]
    public async Task<ActionResult<SaleDetailDto>> Get(Guid id, CancellationToken ct)
    {
        return Ok(await saleService.GetAsync(id, ct));
    }

    [HttpGet("{id:guid}/receipt")]
    [HasPermission("SALES:READ")]
    public async Task<ActionResult<SaleReceiptDto>> Receipt(Guid id, CancellationToken ct)
    {
        return Ok(await saleService.GetReceiptAsync(id, ct));
    }

    /// <summary>Historial de ventas de un cliente. Ruta absoluta para quedar bajo /api/clients.</summary>
    [HttpGet("/api/clients/{clientId:guid}/sales")]
    [HasPermission("SALES:READ")]
    public async Task<ActionResult<PagedResult<SaleListItemDto>>> ByClient(
        Guid clientId,
        [FromQuery] SaleListQueryDto query,
        CancellationToken ct)
    {
        return Ok(await saleService.ListByClientAsync(clientId, query, ct));
    }

    [HttpPost]
    [HasPermission("SALES:CREATE")]
    public async Task<ActionResult<SaleDetailDto>> Close(
        [FromBody] CloseSaleDto dto,
        CancellationToken ct)
    {
        var created = await saleService.CloseAsync(dto, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPost("{id:guid}/cancel")]
    [HasPermission("SALES:DELETE")]
    public async Task<ActionResult<SaleDetailDto>> Cancel(
        Guid id,
        [FromBody] CancelSaleDto dto,
        CancellationToken ct)
    {
        return Ok(await saleService.CancelAsync(id, dto, ct));
    }
}
