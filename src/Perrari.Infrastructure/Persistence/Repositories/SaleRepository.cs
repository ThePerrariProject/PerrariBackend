using Microsoft.EntityFrameworkCore;
using Perrari.Application.Interfaces.Repositories;
using Perrari.Domain.Entities.Clientes;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Ventas;

namespace Perrari.Infrastructure.Persistence.Repositories;

public class SaleRepository(PerrariDbContext db) : ISaleRepository
{
    public Task<Sale?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => db.Sales.FirstOrDefaultAsync(s => s.Id == id, ct);

    public async Task<SaleRow?> GetRowAsync(Guid id, CancellationToken ct = default)
    {
        var j = await ToJoin(db.Sales.AsNoTracking().Where(s => s.Id == id)).FirstOrDefaultAsync(ct);
        return j is null ? null : j.ToRow();
    }

    public async Task<(IReadOnlyList<SaleRow> Items, int TotalCount)> SearchAsync(SaleSearchCriteria c, CancellationToken ct = default)
    {
        var query = db.Sales.AsNoTracking().AsQueryable();

        if (c.ClientId is { } clientId) query = query.Where(s => s.ClientId == clientId);
        if (c.VehicleId is { } vehicleId) query = query.Where(s => s.VehicleId == vehicleId);
        if (c.UserId is { } userId) query = query.Where(s => s.UserId == userId);
        if (!string.IsNullOrWhiteSpace(c.Status)) query = query.Where(s => s.Status == c.Status);
        if (!string.IsNullOrWhiteSpace(c.PaymentMethod)) query = query.Where(s => s.PaymentMethod == c.PaymentMethod);
        if (c.FromUtc is { } from) query = query.Where(s => s.SaleDate >= from);
        if (c.ToUtcExclusive is { } to) query = query.Where(s => s.SaleDate < to);

        if (!string.IsNullOrWhiteSpace(c.Search))
        {
            var escaped = c.Search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            var pattern = $"%{escaped}%";
            query = query.Where(s =>
                EF.Functions.ILike(s.SaleNumber, pattern) ||
                db.Clients.Any(cl => cl.Id == s.ClientId && (EF.Functions.ILike(cl.Name, pattern) || EF.Functions.ILike(cl.Rfc, pattern))) ||
                db.Vehicles.Any(v => v.Id == s.VehicleId && EF.Functions.ILike(v.Vin, pattern)));
        }

        var total = await query.CountAsync(ct);

        var items = await ToJoin(query)
            .Skip((c.Page - 1) * c.PageSize)
            .Take(c.PageSize)
            .ToListAsync(ct);

        return (items.Select(j => j.ToRow()).ToList(), total);
    }

    public async Task AddAsync(Sale sale, CancellationToken ct = default)
        => await db.Sales.AddAsync(sale, ct);

    /// <summary>MAX del consecutivo + 1 sin bloqueo: si dos cierres chocan, el índice único da 409 y se reintenta.</summary>
    public async Task<int> GetLastSequenceAsync(string prefix, CancellationToken ct = default)
    {
        var numbers = await db.Sales.AsNoTracking()
            .Where(s => s.SaleNumber.StartsWith(prefix))
            .Select(s => s.SaleNumber)
            .ToListAsync(ct);

        return numbers
            .Select(n => int.TryParse(n.AsSpan(prefix.Length), out var seq) ? seq : 0)
            .DefaultIfEmpty(0)
            .Max();
    }

    /// <summary>Une cada venta con cliente, vehículo, asesor y cotización (LEFT JOIN en asesor y cotización). Más reciente primero.</summary>
    private IQueryable<SaleJoin> ToJoin(IQueryable<Sale> sales)
        => from s in sales
           join c in db.Clients on s.ClientId equals c.Id
           join v in db.Vehicles on s.VehicleId equals v.Id
           join u in db.Users on s.UserId equals u.Id into advisors
           from u in advisors.DefaultIfEmpty()
           join q in db.Quotations on s.QuotationId equals (Guid?)q.Id into quotations
           from q in quotations.DefaultIfEmpty()
           orderby s.SaleDate descending, s.Id
           select new SaleJoin
           {
               Sale = s,
               Client = c,
               Vehicle = v,
               AdvisorName = u != null ? u.Username : null,
               QuotationNumber = q != null ? q.QuotationNumber : null
           };

    private sealed class SaleJoin
    {
        public Sale Sale { get; set; } = default!;
        public Client Client { get; set; } = default!;
        public Vehicle Vehicle { get; set; } = default!;
        public string? AdvisorName { get; set; }
        public string? QuotationNumber { get; set; }

        public SaleRow ToRow() => new(Sale, Client, Vehicle, AdvisorName, QuotationNumber);
    }
}
