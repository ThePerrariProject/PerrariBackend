using System.Net;
using System.Security.Cryptography;
using Perrari.Application.DTOs.Clientes;
using Perrari.Application.DTOs.Inventarios;
using Perrari.Application.DTOs.Ventas;
using Perrari.Domain.Entities.Ventas;

namespace Perrari.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Constructores de datos de prueba. Todo se crea por la API (como lo haria el frontend), con valores
/// unicos para que ninguna prueba choque con otra.
/// </summary>
public static class Builders
{
    private const string Letters = "ABCDEFGHJKLMNPRSTUVWXYZ";
    private const string VinAlphabet = "ABCDEFGHJKLMNPRSTUVWXYZ0123456789";
    private const string AlphaNumeric = "ABCDEFGHJKLMNPRSTUVWXYZ0123456789";

    private static string Pick(string alphabet, int length)
        => string.Create(length, alphabet, (span, a) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = a[RandomNumberGenerator.GetInt32(a.Length)];
        });

    /// <summary>RFC de persona fisica con fecha valida (AAAA900101XXX).</summary>
    public static string NewRfc() => Pick(Letters, 4) + "900101" + Pick(AlphaNumeric, 3);

    public static string NewVin() => Pick(VinAlphabet, 17);

    // ---------- Clientes ----------

    public static async Task<ClientDetailDto> CreateClientAsync(
        ApiUser by, string? name = null, string? rfc = null, string phone = "5512345678", string? email = null)
    {
        var unique = Guid.NewGuid().ToString("N")[..8];
        var dto = new CreateClientDto(
            name ?? $"Cliente {unique}",
            rfc ?? NewRfc(),
            phone,
            email ?? $"cliente.{unique}@correo.test");

        var response = await by.Http.PostJsonAsync("/api/clients", dto).ExpectAsync(HttpStatusCode.Created);
        return await response.ReadAsync<ClientDetailDto>();
    }

    // ---------- Sucursales y vehiculos ----------

    public static async Task<BranchDto> CreateBranchAsync(ApiUser by, string? name = null)
    {
        var dto = new BranchInputDto(name ?? $"Sucursal {Guid.NewGuid().ToString("N")[..6]}", "Av. Principal 100", "5500000000");
        var response = await by.Http.PostJsonAsync("/api/branches", dto).ExpectAsync(HttpStatusCode.Created);
        return await response.ReadAsync<BranchDto>();
    }

    public static async Task<VehicleDetailDto> CreateVehicleAsync(
        ApiUser by, Guid branchId, decimal salePrice = 100_000m, string? vin = null, string brand = "Ferrari", string model = "Roma")
    {
        var dto = new CreateVehicleDto(
            vin ?? NewVin(), brand, model, 2024, "Rojo", Math.Round(salePrice * 0.8m, 2), salePrice, null, branchId);

        var response = await by.Http.PostJsonAsync("/api/vehicles", dto).ExpectAsync(HttpStatusCode.Created);
        return await response.ReadAsync<VehicleDetailDto>();
    }

    public static async Task<VehicleDetailDto> GetVehicleAsync(ApiUser by, Guid vehicleId)
    {
        var response = await by.Http.GetAsync($"/api/vehicles/{vehicleId}").ExpectAsync(HttpStatusCode.OK);
        return await response.ReadAsync<VehicleDetailDto>();
    }

    public static async Task<VehicleDetailDto> LockVehicleAsync(ApiUser by, Guid vehicleId)
    {
        var response = await by.Http.PostEmptyAsync($"/api/vehicles/{vehicleId}/lock").ExpectAsync(HttpStatusCode.OK);
        return await response.ReadAsync<VehicleDetailDto>();
    }

    // ---------- Cotizaciones y ventas ----------

    public static async Task<QuotationDetailDto> CreateQuotationAsync(
        ApiUser by, Guid clientId, Guid vehicleId, decimal? downPayment = null, int termMonths = 12, DateOnly? validUntil = null)
    {
        var dto = new CreateQuotationDto(clientId, vehicleId, downPayment, termMonths, validUntil);
        var response = await by.Http.PostJsonAsync("/api/quotations/create", dto).ExpectAsync(HttpStatusCode.Created);
        return await response.ReadAsync<QuotationDetailDto>();
    }

    public static Task<HttpResponseMessage> TryCloseSaleAsync(
        ApiUser by, Guid clientId, Guid vehicleId, string paymentMethod = PaymentMethods.Cash,
        decimal? downPayment = null, Guid? quotationId = null)
        => by.Http.PostJsonAsync("/api/sales", new CloseSaleDto(clientId, vehicleId, quotationId, paymentMethod, downPayment));

    public static async Task<SaleDetailDto> CloseSaleAsync(
        ApiUser by, Guid clientId, Guid vehicleId, string paymentMethod = PaymentMethods.Cash,
        decimal? downPayment = null, Guid? quotationId = null)
    {
        var response = await TryCloseSaleAsync(by, clientId, vehicleId, paymentMethod, downPayment, quotationId)
            .ExpectAsync(HttpStatusCode.Created);
        return await response.ReadAsync<SaleDetailDto>();
    }
}

/// <summary>Cliente + sucursal + vehiculo ya creados, para no repetir el armado en cada prueba de ventas.</summary>
public sealed record SalesScenario(ApiUser Seller, ClientDetailDto Client, BranchDto Branch, VehicleDetailDto Vehicle)
{
    public static async Task<SalesScenario> CreateAsync(ApiUser admin, ApiUser seller, decimal price = 100_000m)
    {
        var client = await Builders.CreateClientAsync(admin);
        var branch = await Builders.CreateBranchAsync(admin);
        var vehicle = await Builders.CreateVehicleAsync(admin, branch.Id, price);
        return new SalesScenario(seller, client, branch, vehicle);
    }

    /// <summary>Otro vehiculo en la misma sucursal.</summary>
    public async Task<VehicleDetailDto> AnotherVehicleAsync(ApiUser admin, decimal price = 100_000m)
        => await Builders.CreateVehicleAsync(admin, Branch.Id, price);
}
