using FluentValidation;
using Perrari.Application.Common;
using Perrari.Application.Common.Exceptions;
using Perrari.Application.DTOs.Ventas;
using Perrari.Application.Interfaces.Repositories;
using Perrari.Application.Interfaces.Services;
using Perrari.Domain.Common;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Ventas;
using Perrari.Domain.Exceptions;

namespace Perrari.Application.Services;

public class SaleService(
    ISaleRepository sales,
    IQuotationRepository quotations,
    IClientRepository clients,
    IVehicleRepository vehicles,
    IUserRepository users,
    IUnitOfWork unitOfWork,
    ICurrentUserService currentUser,
    TimeProvider timeProvider,
    InventorySettings inventorySettings,
    IValidator<CloseSaleDto> closeValidator,
    IValidator<CancelSaleDto> cancelValidator,
    IValidator<SaleListQueryDto> listValidator) : ISaleService
{
    private const string MsgNotFound = "Venta no encontrada.";
    private const string MsgClientNotFound = "Cliente no encontrado.";
    private const string MsgVehicleNotFound = "Vehículo no encontrado.";
    private const string MsgQuotationNotFound = "Cotización no encontrada.";

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    private Guid CurrentUserId => currentUser.UserId ?? throw new UnauthorizedException("No se pudo identificar al usuario.");

    // ---------- Consultas ----------

    public async Task<PagedResult<SaleListItemDto>> ListAsync(SaleListQueryDto query, CancellationToken ct = default)
    {
        await listValidator.ValidateAndThrowAsync(query, ct);

        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim();
        var from = query.From is { } f ? DateTime.SpecifyKind(f.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc) : (DateTime?)null;
        var toExclusive = query.To is { } t ? DateTime.SpecifyKind(t.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc) : (DateTime?)null;

        var (items, total) = await sales.SearchAsync(
            new SaleSearchCriteria(search, query.ClientId, query.VehicleId, query.UserId, query.Status, query.PaymentMethod,
                from, toExclusive, query.Page, query.PageSize), ct);

        var rows = items.Select(ToListItem).ToList();
        return new PagedResult<SaleListItemDto>(rows, query.Page, query.PageSize, total);
    }

    public async Task<PagedResult<SaleListItemDto>> ListByClientAsync(Guid clientId, SaleListQueryDto query, CancellationToken ct = default)
    {
        if (await clients.GetByIdAsync(clientId, ct) is null)
            throw new NotFoundException(MsgClientNotFound);

        query.ClientId = clientId; // la ruta manda sobre cualquier filtro enviado
        return await ListAsync(query, ct);
    }

    public async Task<SaleDetailDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDetail(await GetRowAsync(id, ct));

    public async Task<SaleReceiptDto> GetReceiptAsync(Guid id, CancellationToken ct = default)
    {
        var r = await GetRowAsync(id, ct);
        var s = r.Sale;

        return new SaleReceiptDto(
            s.SaleNumber, s.SaleDate, s.Status,
            new ReceiptClientDto(r.Client.Name, r.Client.Rfc, r.Client.Phone, r.Client.Email),
            new ReceiptVehicleDto(r.Vehicle.Vin, r.Vehicle.Brand, r.Vehicle.Model, r.Vehicle.Year, r.Vehicle.Color),
            r.QuotationNumber, s.PaymentMethod,
            s.TotalAmount, s.DownPayment, s.BalanceDue,
            r.AdvisorName, Now);
    }

    // ---------- Cierre ----------

    public async Task<SaleDetailDto> CloseAsync(CloseSaleDto dto, CancellationToken ct = default)
    {
        await closeValidator.ValidateAndThrowAsync(dto, ct);

        var now = Now;
        var today = SalesRules.Today(now);
        var userId = CurrentUserId;

        var client = await clients.GetByIdAsync(dto.ClientId, ct) ?? throw new NotFoundException(MsgClientNotFound);
        if (!client.IsActive)
            throw new DomainException("El cliente está desactivado.");

        var vehicle = await vehicles.GetByIdAsync(dto.VehicleId, ct) ?? throw new NotFoundException(MsgVehicleNotFound);
        EnsureCanBeSold(vehicle, userId, now);

        Quotation? quotation = null;
        if (dto.QuotationId is { } quotationId)
        {
            quotation = await quotations.GetByIdAsync(quotationId, ct) ?? throw new NotFoundException(MsgQuotationNotFound);

            if (quotation.ClientId != client.Id || quotation.VehicleId != vehicle.Id)
                throw new ConflictException("La cotización no corresponde al cliente y vehículo indicados.");
            if (quotation.UnusableReason(today) is { } reason)
                throw new ConflictException(reason);
        }

        var total = quotation?.TotalAmount
            ?? (vehicle.SalePrice > 0 ? vehicle.SalePrice : throw new DomainException("El vehículo no tiene precio de venta."));
        var down = dto.DownPayment ?? quotation?.DownPayment ?? 0m;

        var prefix = DocumentNumbers.Prefix(DocumentNumbers.SalePrefix, now.Year);
        var number = DocumentNumbers.Format(DocumentNumbers.SalePrefix, now.Year, await sales.GetLastSequenceAsync(prefix, ct) + 1);

        var sale = Sale.Create(number, quotation?.Id, client.Id, vehicle.Id, userId, total, down, dto.PaymentMethod, now);

        // Venta, vehículo vendido y cotización aceptada se guardan en un solo SaveChanges (una transacción)
        await sales.AddAsync(sale, ct);
        vehicle.MarkAsSold(now);
        quotation?.Accept(today);
        await unitOfWork.SaveChangesAsync(ct);

        return ToDetail(await GetRowAsync(sale.Id, ct));
    }

    // ---------- Cancelación ----------

    public async Task<SaleDetailDto> CancelAsync(Guid id, CancelSaleDto dto, CancellationToken ct = default)
    {
        await cancelValidator.ValidateAndThrowAsync(dto, ct);

        var now = Now;
        var userId = CurrentUserId;

        var sale = await sales.GetByIdAsync(id, ct) ?? throw new NotFoundException(MsgNotFound);

        if (sale.UserId != userId)
        {
            var user = await users.GetByIdAsync(userId, ct);
            if (user is null || !user.HasRole(RoleNames.Admin))
                throw new ForbiddenException("Solo el asesor que cerró la venta o un administrador puede cancelarla.");
        }

        var vehicle = await vehicles.GetByIdAsync(sale.VehicleId, ct) ?? throw new NotFoundException(MsgVehicleNotFound);

        sale.Cancel(dto.Reason);      // lanza si ya estaba cancelada
        vehicle.ReturnToStock(now);   // lanza si el vehículo ya no figura como vendido
        await unitOfWork.SaveChangesAsync(ct);

        return ToDetail(await GetRowAsync(id, ct));
    }

    // ---------- Apoyo ----------

    private void EnsureCanBeSold(Vehicle vehicle, Guid userId, DateTime now)
    {
        if (vehicle.Status == VehicleStatuses.Sold)
            throw new ConflictException("El vehículo ya fue vendido.");
        if (vehicle.Status != VehicleStatuses.Available)
            throw new ConflictException("El vehículo no está disponible para venta.");

        if (!vehicle.IsLockActive(now, inventorySettings.LockMinutes))
            throw new ConflictException("El vehículo no está apartado o el apartado venció. Apártelo antes de cerrar la venta.");
        if (vehicle.LockedByUserId != userId)
            throw new ConflictException("El vehículo está apartado por otro asesor.");
    }

    private async Task<SaleRow> GetRowAsync(Guid id, CancellationToken ct)
        => await sales.GetRowAsync(id, ct) ?? throw new NotFoundException(MsgNotFound);

    private static SaleListItemDto ToListItem(SaleRow r) => new(
        r.Sale.Id, r.Sale.SaleNumber, r.Sale.SaleDate,
        r.Client.Id, r.Client.Name,
        r.Vehicle.Id, r.Vehicle.Vin, r.Vehicle.Brand, r.Vehicle.Model,
        r.Sale.UserId, r.AdvisorName,
        r.Sale.PaymentMethod, r.Sale.TotalAmount, r.Sale.DownPayment, r.Sale.Status);

    private static SaleDetailDto ToDetail(SaleRow r)
    {
        var s = r.Sale;
        return new SaleDetailDto(
            s.Id, s.SaleNumber, s.SaleDate,
            r.Client.Id, r.Client.Name, r.Client.Rfc,
            r.Vehicle.Id, r.Vehicle.Vin, r.Vehicle.Brand, r.Vehicle.Model, r.Vehicle.Year, r.Vehicle.Color,
            s.UserId, r.AdvisorName,
            s.QuotationId, r.QuotationNumber,
            s.PaymentMethod, s.TotalAmount, s.DownPayment, s.BalanceDue,
            s.Status, s.CancellationReason, s.CreatedAt);
    }
}
