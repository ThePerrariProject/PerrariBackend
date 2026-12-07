using System.Net;
using Perrari.Api.IntegrationTests.Infrastructure;
using Perrari.Application.Common;
using Perrari.Application.DTOs.Clientes;

namespace Perrari.Api.IntegrationTests.Clients;

[Collection(IntegrationCollection.Name)]
public class ClientsTests(ApiFixture fixture) : IntegrationTestBase(fixture)
{
    // ---------- Alta y normalizacion ----------

    [Fact]
    public async Task Crear_cliente_normaliza_RFC_telefono_y_correo()
    {
        var rfc = Builders.NewRfc();

        var response = await Admin.Http
            .PostJsonAsync("/api/clients", new CreateClientDto("Juan Perez", rfc.ToLowerInvariant(), "(55) 1234-5678", "JUAN.Perez@Correo.TEST"))
            .ExpectAsync(HttpStatusCode.Created);
        var client = await response.ReadAsync<ClientDetailDto>();

        Assert.Equal(rfc, client.Rfc);                       // mayusculas
        Assert.Equal("5512345678", client.Phone);            // solo digitos
        Assert.Equal("juan.perez@correo.test", client.Email); // minusculas
        Assert.True(client.IsActive);
        Assert.NotNull(response.Headers.Location);

        // Lo guardado en la base tambien esta normalizado
        var stored = await Admin.Http.GetAsync($"/api/clients/{client.Id}").ExpectAsync(HttpStatusCode.OK);
        var detail = await stored.ReadAsync<ClientDetailDto>();
        Assert.Equal(rfc, detail.Rfc);
        Assert.Equal("5512345678", detail.Phone);
    }

    [Fact]
    public async Task Crear_cliente_con_datos_invalidos_responde_400_con_errores_por_campo()
    {
        var response = await Admin.Http
            .PostJsonAsync("/api/clients", new CreateClientDto("", "RFC-INVALIDO", "123", "no-es-correo"))
            .ExpectAsync(HttpStatusCode.BadRequest);

        var problem = await response.ReadProblemAsync();

        Assert.True(problem.HasErrorFor("Name"));
        Assert.True(problem.HasErrorFor("Rfc"));
        Assert.True(problem.HasErrorFor("Phone"));
        Assert.True(problem.HasErrorFor("Email"));
    }

    [Fact]
    public async Task Crear_cliente_con_RFC_de_fecha_inexistente_responde_400()
    {
        var response = await Admin.Http
            .PostJsonAsync("/api/clients", new CreateClientDto("Ana", "ABCD991345XYZ", "5512345678", "ana@correo.test"))
            .ExpectAsync(HttpStatusCode.BadRequest);

        Assert.True((await response.ReadProblemAsync()).HasErrorFor("Rfc"));
    }

    [Fact]
    public async Task Los_RFC_genericos_son_validos()
    {
        await Admin.Http
            .PostJsonAsync("/api/clients", new CreateClientDto("Publico en general", "XAXX010101000", "5512345678", "publico@correo.test"))
            .ExpectAsync(HttpStatusCode.Created);
    }

    // ---------- RFC duplicado ----------

    [Fact]
    public async Task RFC_duplicado_responde_409_aunque_cambie_el_formato()
    {
        var rfc = Builders.NewRfc();
        await Builders.CreateClientAsync(Admin, rfc: rfc);

        await Admin.Http
            .PostJsonAsync("/api/clients", new CreateClientDto("Otro", rfc.ToLowerInvariant(), "5599999999", "otro@correo.test"))
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Dos_altas_simultaneas_con_el_mismo_RFC_dejan_un_201_y_un_409()
    {
        var rfc = Builders.NewRfc();
        var seller = await NewSellerAsync();

        var attempts = Enumerable.Range(0, 2)
            .Select(i => (i == 0 ? Admin : seller).Http
                .PostJsonAsync("/api/clients", new CreateClientDto($"Cliente {i}", rfc, "5512345678", $"c{i}@correo.test")))
            .ToArray();

        var responses = await Task.WhenAll(attempts);
        var codes = responses.Select(r => r.StatusCode).OrderBy(c => (int)c).ToArray();

        Assert.Equal(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }, codes);

        var list = await (await Admin.Http.GetAsync($"/api/clients?search={rfc}").ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<PagedResult<ClientListItemDto>>();
        Assert.Equal(1, list.TotalCount);
    }

    // ---------- Edicion y desactivacion ----------

    [Fact]
    public async Task Editar_cliente_actualiza_y_normaliza()
    {
        var created = await Builders.CreateClientAsync(Admin);
        var newRfc = Builders.NewRfc();

        var response = await Admin.Http
            .PutJsonAsync($"/api/clients/{created.Id}", new UpdateClientDto("Nombre Nuevo", newRfc.ToLowerInvariant(), "55 8765 4321", "NUEVO@correo.test"))
            .ExpectAsync(HttpStatusCode.OK);
        var updated = await response.ReadAsync<ClientDetailDto>();

        Assert.Equal("Nombre Nuevo", updated.Name);
        Assert.Equal(newRfc, updated.Rfc);
        Assert.Equal("5587654321", updated.Phone);
        Assert.Equal("nuevo@correo.test", updated.Email);
    }

    [Fact]
    public async Task Editar_con_el_RFC_de_otro_cliente_responde_409()
    {
        var a = await Builders.CreateClientAsync(Admin);
        var b = await Builders.CreateClientAsync(Admin);

        await Admin.Http
            .PutJsonAsync($"/api/clients/{a.Id}", new UpdateClientDto(a.Name, b.Rfc, a.Phone, a.Email))
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Editar_un_cliente_desactivado_responde_409()
    {
        var created = await Builders.CreateClientAsync(Admin);
        await Admin.Http.PostEmptyAsync($"/api/clients/{created.Id}/deactivate").ExpectAsync(HttpStatusCode.NoContent);

        await Admin.Http
            .PutJsonAsync($"/api/clients/{created.Id}", new UpdateClientDto("Nuevo nombre", created.Rfc, created.Phone, created.Email))
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Desactivar_y_reactivar_cambia_IsActive()
    {
        var created = await Builders.CreateClientAsync(Admin);

        await Admin.Http.PostEmptyAsync($"/api/clients/{created.Id}/deactivate").ExpectAsync(HttpStatusCode.NoContent);
        var off = await (await Admin.Http.GetAsync($"/api/clients/{created.Id}").ExpectAsync(HttpStatusCode.OK)).ReadAsync<ClientDetailDto>();
        Assert.False(off.IsActive);

        await Admin.Http.PostEmptyAsync($"/api/clients/{created.Id}/reactivate").ExpectAsync(HttpStatusCode.NoContent);
        var on = await (await Admin.Http.GetAsync($"/api/clients/{created.Id}").ExpectAsync(HttpStatusCode.OK)).ReadAsync<ClientDetailDto>();
        Assert.True(on.IsActive);
    }

    [Fact]
    public async Task Cliente_inexistente_responde_404()
    {
        await Admin.Http.GetAsync($"/api/clients/{Guid.NewGuid()}").ExpectAsync(HttpStatusCode.NotFound);
        await Admin.Http.PostEmptyAsync($"/api/clients/{Guid.NewGuid()}/deactivate").ExpectAsync(HttpStatusCode.NotFound);
    }

    // ---------- Listado ----------

    [Fact]
    public async Task Listado_busca_por_nombre_RFC_o_correo()
    {
        var target = await Builders.CreateClientAsync(Admin, name: "Zacarias Buscado", email: "zacarias.unico@correo.test");
        await Builders.CreateClientAsync(Admin, name: "Otra Persona");

        var byName = await ListAsync("search=zacarias");
        var byRfc = await ListAsync($"search={target.Rfc}");
        var byEmail = await ListAsync("search=zacarias.unico");

        Assert.Equal(target.Id, Assert.Single(byName.Items).Id);
        Assert.Equal(target.Id, Assert.Single(byRfc.Items).Id);
        Assert.Equal(target.Id, Assert.Single(byEmail.Items).Id);
    }

    [Fact]
    public async Task Listado_filtra_por_activos_e_inactivos()
    {
        var active = await Builders.CreateClientAsync(Admin);
        var inactive = await Builders.CreateClientAsync(Admin);
        await Admin.Http.PostEmptyAsync($"/api/clients/{inactive.Id}/deactivate").ExpectAsync(HttpStatusCode.NoContent);

        var onlyActive = await ListAsync("isActive=true");
        var onlyInactive = await ListAsync("isActive=false");
        var all = await ListAsync("");

        Assert.Equal(active.Id, Assert.Single(onlyActive.Items).Id);
        Assert.Equal(inactive.Id, Assert.Single(onlyInactive.Items).Id);
        Assert.Equal(2, all.TotalCount);
    }

    [Fact]
    public async Task Listado_pagina_y_reporta_el_total()
    {
        for (var i = 0; i < 5; i++)
            await Builders.CreateClientAsync(Admin);

        var page1 = await ListAsync("page=1&pageSize=2");
        var page3 = await ListAsync("page=3&pageSize=2");

        Assert.Equal(5, page1.TotalCount);
        Assert.Equal(3, page1.TotalPages);
        Assert.Equal(2, page1.Items.Count);
        Assert.Single(page3.Items);
    }

    [Fact]
    public async Task Listado_con_pagina_o_tamano_invalidos_responde_400()
    {
        await Admin.Http.GetAsync("/api/clients?page=0").ExpectAsync(HttpStatusCode.BadRequest);
        await Admin.Http.GetAsync("/api/clients?pageSize=0").ExpectAsync(HttpStatusCode.BadRequest);
    }

    private async Task<PagedResult<ClientListItemDto>> ListAsync(string query)
    {
        var response = await Admin.Http.GetAsync($"/api/clients?{query}").ExpectAsync(HttpStatusCode.OK);
        return await response.ReadAsync<PagedResult<ClientListItemDto>>();
    }
}
