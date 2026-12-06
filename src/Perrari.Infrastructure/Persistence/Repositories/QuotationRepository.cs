using Microsoft.EntityFrameworkCore;
using Perrari.Application.Interfaces.Repositories;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Ventas;

namespace Perrari.Infrastructure.Persistence.Repositories;

public class QuotationRepository(PerrariDbContext db) : IQuotationRepository
{
    public Task<Quotation?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => db.Quotations.FirstOrDefaultAsync(q => q.Id == id, ct);

    public async Task<QuotationRow?> GetRowAsync(Guid id, CancellationToken ct = default)
    {
        var j = await ToJoin(db.Quotations.AsNoTracking().Where(q => q.Id == id)).FirstOrDefaultAsync(ct);
        return j is null ? null : j.ToRow();
    }

    public async Task<(IReadOnlyList<QuotationRow> Items, int TotalCount)> SearchAsync(QuotationSearchCriteria c, CancellationToken ct = default)
    {
        var query = db.Quotations.AsNoTracking().AsQueryable();

        if (c.ClientId is { } clientId) query = query.Where(q => q.ClientId == clientId);
        if (c.VehicleId is { } vehicleId) query = query.Where(q => q.VehicleId == vehicleId);
        if (c.UserId is { } userId) query = query.Where(q => q.UserId == userId);

        // ACTIVE y EXPIRED se calculan con la vigencia: una activa con fecha pasada se considera vencida
        var today = c.Today;
        switch (c.Status)
        {
            case QuotationStatuses.Active:
                query = query.Where(q => q.Status == QuotationStatuses.Active && q.ValidUntil >= today);
                break;
            case QuotationStatuses.Expired:
                query = query.Where(q => q.Status == QuotationStatuses.Expired
                                         || (q.Status == QuotationStatuses.Active && q.ValidUntil < today));
                break;
            case { Length: > 0 } status:
                query = query.Where(q => q.Status == status);
                break;
        }

        if (!string.IsNullOrWhiteSpace(c.Search))
        {
            var escaped = c.Search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            var pattern = $"%{escaped}%";
            query = query.Where(q =>
                EF.Functions.ILike(q.QuotationNumber, pattern) ||
                db.Clients.Any(cl => cl.Id == q.ClientId && (EF.Functions.ILike(cl.Name, pattern) || EF.Functions.ILike(cl.Rfc, pattern))) ||
                db.Vehicles.Any(v => v.Id == q.VehicleId && EF.Functions.ILike(v.Vin, pattern)));
        }

        var total = await query.CountAsync(ct);

        var items = await ToJoin(query)
            .Skip((c.Page - 1) * c.PageSize)
            .Take(c.PageSize)
            .ToListAsync(ct);

        return (items.Select(j => j.ToRow()).ToList(), total);
    }

    public async Task AddAsync(Quotation quotation, CancellationToken ct = default)
        => await db.Quotations.AddAsync(quotation, ct);

    /// <summary>MAX del consecutivo + 1 sin bloqueo: si dos altas chocan, el índice único da 409 y se reintenta.</summary>
    public async Task<int> GetLastSequenceAsync(string prefix, CancellationToken ct = default)
    {
        var numbers = await db.Quotations.AsNoTracking()
            .Where(q => q.QuotationNumber.StartsWith(prefix))
            .Select(q => q.QuotationNumber)
            .ToListAsync(ct);

        return numbers
            .Select(n => int.TryParse(n.AsSpan(prefix.Length), out var seq) ? seq : 0)
            .DefaultIfEmpty(0)
            .Max();
    }

    /// <summary>Une cada cotización con cliente, vehículo y asesor (LEFT JOIN). Más reciente primero.</summary>
    private IQueryable<QuotationJoin> ToJoin(IQueryable<Quotation> quotations)
        => from q in quotations
           join c in db.Clients on q.ClientId equals c.Id
           join v in db.Vehicles on q.VehicleId equals v.Id
           join u in db.Users on q.UserId equals u.Id into advisors
           from u in advisors.DefaultIfEmpty()
           orderby q.CreatedAt descending, q.Id
           select new QuotationJoin
           {
               Quotation = q,
               ClientName = c.Name,
               ClientRfc = c.Rfc,
               Vehicle = v,
               AdvisorName = u != null ? u.Username : null
           };

    private sealed class QuotationJoin
    {
        public Quotation Quotation { get; set; } = default!;
        public string ClientName { get; set; } = default!;
        public string ClientRfc { get; set; } = default!;
        public Vehicle Vehicle { get; set; } = default!;
        public string? AdvisorName { get; set; }

        public QuotationRow ToRow() => new(Quotation, ClientName, ClientRfc, Vehicle, AdvisorName);
    }
}
