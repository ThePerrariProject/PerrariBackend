using Perrari.Application.Common;
using Perrari.Application.Interfaces.Repositories;
using Perrari.Application.Services;
using Perrari.Application.Validators.Ventas;
using Perrari.Domain.Common;
using Perrari.Domain.Entities.Clientes;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Security;
using Perrari.Domain.Entities.Ventas;
using Xunit;

namespace Perrari.Application.Tests;

// Requiere Fakes.cs (Personal) e InventoryFakes.cs (Inventarios).

internal sealed class FakeSalesClientRepository : IClientRepository
{
    public List<Client> Store { get; } = [];

    public Task<Client?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => Task.FromResult(Store.FirstOrDefault(c => c.Id == id));

    public Task<Client?> GetByRfcAsync(string rfc, CancellationToken ct = default)
        => Task.FromResult(Store.FirstOrDefault(c => c.Rfc == rfc));

    public Task<bool> RfcExistsAsync(string rfc, Guid? excludeClientId = null, CancellationToken ct = default)
        => Task.FromResult(Store.Any(c => c.Rfc == rfc && c.Id != excludeClientId));

    public Task AddAsync(Client client, CancellationToken ct = default)
    {
        Store.Add(client);
        return Task.CompletedTask;
    }

    public Task<(IReadOnlyList<Client> Items, int TotalCount)> SearchAsync(ClientSearchCriteria criteria, CancellationToken ct = default)
        => Task.FromResult(((IReadOnlyList<Client>)Store.ToList(), Store.Count));
}

internal sealed class FakeQuotationRepository(FakeSalesClientRepository clients, FakeVehicleRepository vehicles) : IQuotationRepository
{
    public List<Quotation> Store { get; } = [];
    public Dictionary<Guid, string> UserNames { get; } = [];

    public Task<Quotation?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => Task.FromResult(Store.FirstOrDefault(q => q.Id == id));

    public Task<QuotationRow?> GetRowAsync(Guid id, CancellationToken ct = default)
        => Task.FromResult(Store.Where(q => q.Id == id).Select(ToRow).FirstOrDefault());

    public Task<(IReadOnlyList<QuotationRow> Items, int TotalCount)> SearchAsync(QuotationSearchCriteria c, CancellationToken ct = default)
    {
        var q = Store.AsEnumerable();
        if (c.ClientId is { } cl) q = q.Where(x => x.ClientId == cl);
        if (c.VehicleId is { } v) q = q.Where(x => x.VehicleId == v);
        if (c.UserId is { } u) q = q.Where(x => x.UserId == u);
        if (c.Status is { } s) q = q.Where(x => x.EffectiveStatus(c.Today) == s);
        if (c.Search is { } t) q = q.Where(x => x.QuotationNumber.Contains(t, StringComparison.OrdinalIgnoreCase));

        var list = q.OrderByDescending(x => x.CreatedAt).ToList();
        var page = list.Skip((c.Page - 1) * c.PageSize).Take(c.PageSize).Select(ToRow).ToList();
        return Task.FromResult(((IReadOnlyList<QuotationRow>)page, list.Count));
    }

    public Task AddAsync(Quotation quotation, CancellationToken ct = default)
    {
        Store.Add(quotation);
        return Task.CompletedTask;
    }

    public Task<int> GetLastSequenceAsync(string prefix, CancellationToken ct = default)
        => Task.FromResult(Store
            .Where(q => q.QuotationNumber.StartsWith(prefix))
            .Select(q => int.Parse(q.QuotationNumber[prefix.Length..]))
            .DefaultIfEmpty(0)
            .Max());

    private QuotationRow ToRow(Quotation q)
    {
        var client = clients.Store.Single(c => c.Id == q.ClientId);
        var vehicle = vehicles.Store.Single(v => v.Id == q.VehicleId);
        return new QuotationRow(q, client.Name, client.Rfc, vehicle, UserNames.GetValueOrDefault(q.UserId));
    }
}

internal sealed class FakeSaleRepository(
    FakeSalesClientRepository clients, FakeVehicleRepository vehicles, FakeQuotationRepository quotations) : ISaleRepository
{
    public List<Sale> Store { get; } = [];
    public Dictionary<Guid, string> UserNames { get; } = [];

    public Task<Sale?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => Task.FromResult(Store.FirstOrDefault(s => s.Id == id));

    public Task<SaleRow?> GetRowAsync(Guid id, CancellationToken ct = default)
        => Task.FromResult(Store.Where(s => s.Id == id).Select(ToRow).FirstOrDefault());

    public Task<(IReadOnlyList<SaleRow> Items, int TotalCount)> SearchAsync(SaleSearchCriteria c, CancellationToken ct = default)
    {
        var q = Store.AsEnumerable();
        if (c.ClientId is { } cl) q = q.Where(x => x.ClientId == cl);
        if (c.VehicleId is { } v) q = q.Where(x => x.VehicleId == v);
        if (c.UserId is { } u) q = q.Where(x => x.UserId == u);
        if (c.Status is { } s) q = q.Where(x => x.Status == s);
        if (c.PaymentMethod is { } m) q = q.Where(x => x.PaymentMethod == m);
        if (c.FromUtc is { } from) q = q.Where(x => x.SaleDate >= from);
        if (c.ToUtcExclusive is { } to) q = q.Where(x => x.SaleDate < to);
        if (c.Search is { } t) q = q.Where(x => x.SaleNumber.Contains(t, StringComparison.OrdinalIgnoreCase));

        var list = q.OrderByDescending(x => x.SaleDate).ToList();
        var page = list.Skip((c.Page - 1) * c.PageSize).Take(c.PageSize).Select(ToRow).ToList();
        return Task.FromResult(((IReadOnlyList<SaleRow>)page, list.Count));
    }

    public Task AddAsync(Sale sale, CancellationToken ct = default)
    {
        Store.Add(sale);
        return Task.CompletedTask;
    }

    public Task<int> GetLastSequenceAsync(string prefix, CancellationToken ct = default)
        => Task.FromResult(Store
            .Where(s => s.SaleNumber.StartsWith(prefix))
            .Select(s => int.Parse(s.SaleNumber[prefix.Length..]))
            .DefaultIfEmpty(0)
            .Max());

    private SaleRow ToRow(Sale s)
        => new(s,
            clients.Store.Single(c => c.Id == s.ClientId),
            vehicles.Store.Single(v => v.Id == s.VehicleId),
            UserNames.GetValueOrDefault(s.UserId),
            quotations.Store.FirstOrDefault(q => q.Id == s.QuotationId)?.QuotationNumber);
}

/// <summary>Arma todos los dobles y los servicios de Ventas. Cada prueba crea el suyo.</summary>
internal sealed class SalesHarness
{
    public static readonly DateTime Start = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
    public static readonly DateOnly Today = new(2026, 11, 10);

    public Role AdminRole { get; } = Role.Create(RoleNames.Admin, null, Start);
    public Role SellerRole { get; } = Role.Create(RoleNames.Seller, null, Start);

    public FakeBranchRepository Branches { get; } = new();
    public FakeVehicleRepository Vehicles { get; }
    public FakeSalesClientRepository Clients { get; } = new();
    public FakeQuotationRepository Quotations { get; }
    public FakeSaleRepository Sales { get; }
    public FakeUserRepository Users { get; }
    public FakeUnitOfWork Uow { get; } = new();
    public FakeCurrentUser CurrentUser { get; } = new();
    public MutableTimeProvider Time { get; } = new(Start);
    public SalesSettings Settings { get; } = new() { AnnualInterestRate = 12m, QuotationValidDays = 15 };

    public Branch Branch { get; } = Branch.Create("Maranello", null, null, Start);
    public User Ana { get; }
    public User Luis { get; }
    public User Boss { get; }

    public QuotationService QuotationService { get; }
    public SaleService SaleService { get; }

    public SalesHarness()
    {
        Branches.Store.Add(Branch);
        Vehicles = new FakeVehicleRepository(Branches);
        Quotations = new FakeQuotationRepository(Clients, Vehicles);
        Sales = new FakeSaleRepository(Clients, Vehicles, Quotations);
        Users = new FakeUserRepository([AdminRole, SellerRole]);

        Ana = AddUser("ana", SellerRole);
        Luis = AddUser("luis", SellerRole);
        Boss = AddUser("jefe", AdminRole);
        CurrentUser.UserId = Ana.Id;

        QuotationService = new QuotationService(
            Quotations, Clients, Vehicles, Uow, CurrentUser, Time, Settings,
            new SimulateQuotationDtoValidator(), new CreateQuotationDtoValidator(), new QuotationListQueryDtoValidator());

        SaleService = new SaleService(
            Sales, Quotations, Clients, Vehicles, Users, Uow, CurrentUser, Time, new InventorySettings { LockMinutes = 30 },
            new CloseSaleDtoValidator(), new CancelSaleDtoValidator(), new SaleListQueryDtoValidator());
    }

    private User AddUser(string name, Role role)
    {
        var user = User.Create(name, $"{name}@perrari.com", "hash:Secreto#Largo123", Start);
        user.AssignRole(role.Id);
        Users.AddAsync(user).GetAwaiter().GetResult();
        Vehicles.UserNames[user.Id] = name;
        Quotations.UserNames[user.Id] = name;
        Sales.UserNames[user.Id] = name;
        return user;
    }

    public Client AddClient(string name = "Cliente Uno", string rfc = "XAXX010101000", bool active = true)
    {
        var client = Client.Create(name, rfc, "5551234567", $"{rfc.ToLowerInvariant()}@correo.com", Start);
        if (!active)
            client.Deactivate(Start);
        Clients.Store.Add(client);
        return client;
    }

    public Vehicle AddVehicle(string vin = "ZFF296GTB0000001A", decimal salePrice = 320_000m)
    {
        var vehicle = Vehicle.Create(vin, "Ferrari", "296 GTB", 2025, "Rosso", 250_000m, salePrice, null, Branch.Id, Start);
        Vehicles.Store.Add(vehicle);
        return vehicle;
    }

    /// <summary>Vehículo apartado por el usuario indicado, con el reloj actual.</summary>
    public async Task<Vehicle> AddLockedVehicleAsync(Guid byUser, string vin = "ZFF296GTB0000001A", decimal salePrice = 320_000m)
    {
        var vehicle = AddVehicle(vin, salePrice);
        Assert.True(await Vehicles.TryLockAsync(vehicle.Id, byUser, Time.UtcNow, Time.UtcNow.AddMinutes(-30)));
        return vehicle;
    }
}
