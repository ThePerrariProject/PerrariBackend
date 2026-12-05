using FluentValidation;
using Perrari.Application.Common;
using Perrari.Application.Common.Exceptions;
using Perrari.Application.DTOs.Ventas;
using Perrari.Application.Interfaces.Repositories;
using Perrari.Application.Interfaces.Services;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Ventas;
using Perrari.Domain.Exceptions;

namespace Perrari.Application.Services;

public class QuotationService(
    IQuotationRepository quotations,
    IClientRepository clients,
    IVehicleRepository vehicles,
    IUnitOfWork unitOfWork,
    ICurrentUserService currentUser,
    TimeProvider timeProvider,
    SalesSettings settings,
    IValidator<SimulateQuotationDto> simulateValidator,
    IValidator<CreateQuotationDto> createValidator,
    IValidator<QuotationListQueryDto> listValidator) : IQuotationService
{
    private const string MsgNotFound = "Cotización no encontrada.";
    private const string MsgClientNotFound = "Cliente no encontrado.";
    private const string MsgVehicleNotFound = "Vehículo no encontrado.";

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    private Guid CurrentUserId => currentUser.UserId ?? throw new UnauthorizedException("No se pudo identificar al usuario.");

    // ---------- Simulador ----------

    public async Task<QuotationSimulationDto> SimulateAsync(SimulateQuotationDto dto, CancellationToken ct = default)
    {
        await simulateValidator.ValidateAndThrowAsync(dto, ct);

        var vehicle = await GetVehicleAsync(dto.VehicleId, ct);
        var total = PriceOf(vehicle);
        var down = SalesRules.ResolveQuotationDownPayment(dto.DownPayment, dto.TermMonths, total);

        return new QuotationSimulationDto(
            vehicle.Id, total, down,
            FinancingCalculator.AmountToFinance(total, down),
            dto.TermMonths,
            FinancingCalculator.MonthlyPayment(total, down, dto.TermMonths, settings.AnnualInterestRate),
            settings.AnnualInterestRate);
    }

    // ---------- Alta ----------

    public async Task<QuotationDetailDto> CreateAsync(CreateQuotationDto dto, CancellationToken ct = default)
    {
        await createValidator.ValidateAndThrowAsync(dto, ct);

        var now = Now;
        var today = SalesRules.Today(now);
        var userId = CurrentUserId;

        var client = await clients.GetByIdAsync(dto.ClientId, ct) ?? throw new NotFoundException(MsgClientNotFound);
        if (!client.IsActive)
            throw new DomainException("El cliente está desactivado.");

        var vehicle = await GetVehicleAsync(dto.VehicleId, ct);
        if (vehicle.Status != VehicleStatuses.Available)
            throw new ConflictException("El vehículo no está disponible para cotizar.");

        var validUntil = dto.ValidUntil ?? today.AddDays(settings.QuotationValidDays);
        if (validUntil < today)
            throw SalesRules.FieldError("ValidUntil", "La vigencia no puede estar en el pasado.");

        var total = PriceOf(vehicle);
        var down = SalesRules.ResolveQuotationDownPayment(dto.DownPayment, dto.TermMonths, total);

        var prefix = DocumentNumbers.Prefix(DocumentNumbers.QuotationPrefix, now.Year);
        var number = DocumentNumbers.Format(DocumentNumbers.QuotationPrefix, now.Year, await quotations.GetLastSequenceAsync(prefix, ct) + 1);

        var quotation = Quotation.Create(number, client.Id, vehicle.Id, userId, total, down, dto.TermMonths, validUntil, now);

        await quotations.AddAsync(quotation, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return ToDetail(await GetRowAsync(quotation.Id, ct), today);
    }

    // ---------- Consultas ----------

    public async Task<PagedResult<QuotationListItemDto>> ListAsync(QuotationListQueryDto query, CancellationToken ct = default)
    {
        await listValidator.ValidateAndThrowAsync(query, ct);

        var today = SalesRules.Today(Now);
        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim();

        var (items, total) = await quotations.SearchAsync(
            new QuotationSearchCriteria(search, query.ClientId, query.VehicleId, query.UserId, query.Status, today, query.Page, query.PageSize), ct);

        var rows = items.Select(r => new QuotationListItemDto(
                r.Quotation.Id, r.Quotation.QuotationNumber,
                r.Quotation.ClientId, r.ClientName,
                r.Vehicle.Id, r.Vehicle.Vin, r.Vehicle.Brand, r.Vehicle.Model,
                r.Quotation.TotalAmount, r.Quotation.DownPayment, r.Quotation.TermMonths,
                r.Quotation.ValidUntil, r.Quotation.EffectiveStatus(today), r.Quotation.CreatedAt))
            .ToList();

        return new PagedResult<QuotationListItemDto>(rows, query.Page, query.PageSize, total);
    }

    public async Task<QuotationDetailDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDetail(await GetRowAsync(id, ct), SalesRules.Today(Now));

    // ---------- Cancelación ----------

    public async Task<QuotationDetailDto> CancelAsync(Guid id, CancellationToken ct = default)
    {
        var today = SalesRules.Today(Now);
        var quotation = await quotations.GetByIdAsync(id, ct) ?? throw new NotFoundException(MsgNotFound);

        if (quotation.UnusableReason(today) is { } reason)
            throw new ConflictException(reason);

        quotation.Cancel(today);
        await unitOfWork.SaveChangesAsync(ct);

        return ToDetail(await GetRowAsync(id, ct), today);
    }

    // ---------- Apoyo ----------

    private async Task<Vehicle> GetVehicleAsync(Guid id, CancellationToken ct)
        => (await vehicles.GetRowAsync(id, ct))?.Vehicle ?? throw new NotFoundException(MsgVehicleNotFound);

    private static decimal PriceOf(Vehicle vehicle)
        => vehicle.SalePrice > 0 ? vehicle.SalePrice : throw new DomainException("El vehículo no tiene precio de venta.");

    private async Task<QuotationRow> GetRowAsync(Guid id, CancellationToken ct)
        => await quotations.GetRowAsync(id, ct) ?? throw new NotFoundException(MsgNotFound);

    private QuotationDetailDto ToDetail(QuotationRow r, DateOnly today)
    {
        var q = r.Quotation;
        return new QuotationDetailDto(
            q.Id, q.QuotationNumber,
            q.ClientId, r.ClientName, r.ClientRfc,
            r.Vehicle.Id, r.Vehicle.Vin, r.Vehicle.Brand, r.Vehicle.Model, r.Vehicle.Year, r.Vehicle.Color,
            q.UserId, r.AdvisorName,
            q.TotalAmount, q.DownPayment,
            FinancingCalculator.AmountToFinance(q.TotalAmount, q.DownPayment),
            q.TermMonths,
            FinancingCalculator.MonthlyPayment(q.TotalAmount, q.DownPayment, q.TermMonths, settings.AnnualInterestRate),
            settings.AnnualInterestRate,
            q.ValidUntil, q.EffectiveStatus(today), q.CreatedAt);
    }
}
