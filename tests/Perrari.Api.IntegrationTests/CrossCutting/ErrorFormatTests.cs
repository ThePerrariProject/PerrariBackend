using System.Net;
using System.Text;
using Perrari.Api.IntegrationTests.Infrastructure;
using Perrari.Application.DTOs.Clientes;
using Perrari.Application.DTOs.Inventarios;

namespace Perrari.Api.IntegrationTests.CrossCutting;

/// <summary>Formato de las respuestas de error: lo que el frontend espera para mostrar mensajes.</summary>
[Collection(IntegrationCollection.Name)]
public class ErrorFormatTests(ApiFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Health_responde_200_sin_autenticacion()
    {
        await Anonymous().GetAsync("/api/health").ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task El_400_trae_ProblemDetails_con_errores_por_campo()
    {
        var response = await Admin.Http
            .PostJsonAsync("/api/clients", new CreateClientDto("", "", "", ""))
            .ExpectAsync(HttpStatusCode.BadRequest);

        var json = await response.ReadJsonAsync();

        Assert.Equal(400, json.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(json.GetProperty("title").GetString()));
        Assert.True(json.TryGetProperty("traceId", out _));

        var errors = json.GetProperty("errors");
        foreach (var field in new[] { "Name", "Rfc", "Phone", "Email" })
        {
            var messages = errors.GetProperty(field);
            Assert.True(messages.GetArrayLength() >= 1, $"El campo {field} no trae mensajes.");
            Assert.False(string.IsNullOrWhiteSpace(messages[0].GetString()));
        }
    }

    [Fact]
    public async Task El_409_trae_ProblemDetails_con_el_mensaje_en_title()
    {
        var client = await Builders.CreateClientAsync(Admin);

        var response = await Admin.Http
            .PostJsonAsync("/api/clients", new CreateClientDto("Otro", client.Rfc, "5512345678", "otro@correo.test"))
            .ExpectAsync(HttpStatusCode.Conflict);

        var problem = await response.ReadProblemAsync();
        Assert.Equal(409, problem.Status);
        Assert.Equal("Ya existe un cliente con ese RFC.", problem.Title);
        Assert.Empty(problem.Errors);
    }

    [Fact]
    public async Task El_422_trae_ProblemDetails_con_el_mensaje_de_la_regla_de_negocio()
    {
        var branch = await Builders.CreateBranchAsync(Admin);
        var vehicle = await Builders.CreateVehicleAsync(Admin, branch.Id);
        await Admin.Http.PutJsonAsync($"/api/vehicles/{vehicle.Id}/status", new ChangeVehicleStatusDto("DECOMMISSIONED")).ExpectAsync(HttpStatusCode.OK);

        var response = await Admin.Http
            .PostJsonAsync($"/api/vehicles/{vehicle.Id}/transfer", new TransferVehicleDto((await Builders.CreateBranchAsync(Admin)).Id))
            .ExpectAsync(HttpStatusCode.UnprocessableEntity);

        var problem = await response.ReadProblemAsync();
        Assert.Equal(422, problem.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.Title));
    }

    [Fact]
    public async Task El_404_trae_ProblemDetails()
    {
        var response = await Admin.Http.GetAsync($"/api/clients/{Guid.NewGuid()}").ExpectAsync(HttpStatusCode.NotFound);

        var problem = await response.ReadProblemAsync();
        Assert.Equal(404, problem.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.Title));
    }

    [Fact]
    public async Task El_423_de_cuenta_bloqueada_trae_ProblemDetails()
    {
        var user = await CreateUserRawAsync("SELLER");
        for (var i = 0; i < 5; i++)
            await Anonymous().PostJsonAsync("/api/auth/login", new Perrari.Application.DTOs.Auth.LoginDto(user.Email, "Incorrecta!123456"));

        var response = await Anonymous()
            .PostJsonAsync("/api/auth/login", new Perrari.Application.DTOs.Auth.LoginDto(user.Email, user.Password))
            .ExpectAsync(HttpStatusCode.Locked);

        Assert.Equal(423, (await response.ReadProblemAsync()).Status);
    }

    [Fact]
    public async Task El_403_no_trae_cuerpo_y_el_401_tampoco_filtra_datos()
    {
        var seller = await NewSellerAsync();

        var forbidden = await seller.Http.GetAsync("/api/audit-logs").ExpectAsync(HttpStatusCode.Forbidden);
        Assert.Empty(await forbidden.Content.ReadAsStringAsync());

        var unauthorized = await Anonymous().GetAsync("/api/clients").ExpectAsync(HttpStatusCode.Unauthorized);
        Assert.DoesNotContain("Exception", await unauthorized.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Un_cuerpo_JSON_mal_formado_responde_400_y_no_500()
    {
        using var content = new StringContent("{ esto no es json", Encoding.UTF8, "application/json");

        var response = await Admin.Http.PostAsync("/api/clients", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Un_guid_mal_formado_en_la_ruta_responde_404_y_no_500()
    {
        var response = await Admin.Http.GetAsync("/api/clients/no-es-un-guid");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Los_errores_no_exponen_trazas_internas()
    {
        var response = await Admin.Http.GetAsync($"/api/vehicles/{Guid.NewGuid()}");
        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("StackTrace", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("   at Perrari.", body);
    }
}
