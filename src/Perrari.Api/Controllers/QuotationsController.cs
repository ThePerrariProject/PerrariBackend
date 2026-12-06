using Microsoft.AspNetCore.Mvc;
using Perrari.Api.Extensions;
using Perrari.Application.Common;
using Perrari.Application.DTOs.Ventas;
using Perrari.Application.Interfaces.Services;

namespace Perrari.Api.Controllers;

[ApiController]
[Route("api/quotations")]
public class QuotationsController(IQuotationService quotationService) : ControllerBase
{
    [HttpGet]
    [HasPermission("SALES:READ")]
    public async Task<ActionResult<PagedResult<QuotationListItemDto>>> List(
        [FromQuery] QuotationListQueryDto query,
        CancellationToken ct)
    {
        return Ok(await quotationService.ListAsync(query, ct));
    }

    [HttpGet("{id:guid}")]
    [HasPermission("SALES:READ")]
    public async Task<ActionResult<QuotationDetailDto>> Get(Guid id, CancellationToken ct)
    {
        return Ok(await quotationService.GetAsync(id, ct));
    }

    [HttpPost("simulate")]
    [HasPermission("SALES:READ")]
    public async Task<ActionResult<QuotationSimulationDto>> Simulate(
        [FromBody] SimulateQuotationDto dto,
        CancellationToken ct)
    {
        return Ok(await quotationService.SimulateAsync(dto, ct));
    }

    [HttpPost("create")]
    [HasPermission("SALES:CREATE")]
    public async Task<ActionResult<QuotationDetailDto>> Create(
        [FromBody] CreateQuotationDto dto,
        CancellationToken ct)
    {
        var created = await quotationService.CreateAsync(dto, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPost("{id:guid}/cancel")]
    [HasPermission("SALES:UPDATE")]
    public async Task<ActionResult<QuotationDetailDto>> Cancel(Guid id, CancellationToken ct)
    {
        return Ok(await quotationService.CancelAsync(id, ct));
    }
}