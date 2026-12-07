using System.Net;
using Perrari.Api.IntegrationTests.Infrastructure;
using Perrari.Application.Common;
using Perrari.Application.DTOs.Usuarios;
using Perrari.Domain.Common;

namespace Perrari.Api.IntegrationTests.Auth;

[Collection(IntegrationCollection.Name)]
public class UsersTests(ApiFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Crear_usuario_con_rol_responde_201_y_el_usuario_puede_entrar()
    {
        var roleId = await RoleIdAsync(RoleNames.Seller);
        var password = NewPassword();

        var response = await Admin.Http
            .PostJsonAsync("/api/users", new CreateUserDto("ana", "ana@perrari.test", password, [roleId]))
            .ExpectAsync(HttpStatusCode.Created);
        var created = await response.ReadAsync<UserDetailDto>();

        Assert.Equal("ana@perrari.test", created.Email);
        Assert.True(created.IsActive);
        Assert.Contains(created.Roles, r => r.Name == RoleNames.Seller);
        Assert.NotNull(response.Headers.Location);

        var ana = await LoginAsync("ana@perrari.test", password, RoleNames.Seller);
        Assert.Contains(RoleNames.Seller, ana.Session.User.Roles);
    }

    [Fact]
    public async Task Crear_usuario_con_un_correo_repetido_responde_409()
    {
        var existing = await CreateUserRawAsync(RoleNames.Seller);
        var roleId = await RoleIdAsync(RoleNames.Seller);

        await Admin.Http
            .PostJsonAsync("/api/users", new CreateUserDto("otro", existing.Email, NewPassword(), [roleId]))
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Crear_usuario_con_datos_invalidos_responde_400_con_errores_por_campo()
    {
        var response = await Admin.Http
            .PostJsonAsync("/api/users", new CreateUserDto("", "no-es-correo", "debil", []))
            .ExpectAsync(HttpStatusCode.BadRequest);

        var problem = await response.ReadProblemAsync();

        Assert.True(problem.HasErrorFor("Username"));
        Assert.True(problem.HasErrorFor("Email"));
        Assert.True(problem.HasErrorFor("Password"));
        Assert.True(problem.HasErrorFor("RoleIds"));
    }

    [Fact]
    public async Task Crear_usuario_sin_permiso_responde_403()
    {
        var seller = await NewSellerAsync();
        var roleId = await RoleIdAsync(RoleNames.Seller);

        await seller.Http
            .PostJsonAsync("/api/users", new CreateUserDto("x", "x@perrari.test", NewPassword(), [roleId]))
            .ExpectAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Asignar_roles_cambia_los_permisos_en_el_siguiente_login()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);

        // Vendedor: no puede ver usuarios
        var asSeller = await LoginAsync(user.Email, user.Password, RoleNames.Seller);
        await asSeller.Http.GetAsync("/api/users").ExpectAsync(HttpStatusCode.Forbidden);

        var adminRoleId = await RoleIdAsync(RoleNames.Admin);
        var updated = await (await Admin.Http.PutJsonAsync($"/api/users/{user.Id}/roles", new SetUserRolesDto([adminRoleId]))
            .ExpectAsync(HttpStatusCode.OK)).ReadAsync<UserDetailDto>();

        Assert.Single(updated.Roles);
        Assert.Equal(RoleNames.Admin, updated.Roles[0].Name);

        var asAdmin = await LoginAsync(user.Email, user.Password, RoleNames.Admin);
        await asAdmin.Http.GetAsync("/api/users").ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Asignar_un_rol_que_no_existe_responde_400()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);

        await Admin.Http.PutJsonAsync($"/api/users/{user.Id}/roles", new SetUserRolesDto([Guid.NewGuid()]))
            .ExpectAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Un_administrador_no_puede_quitarse_a_si_mismo_el_rol_ni_desactivarse()
    {
        var sellerRoleId = await RoleIdAsync(RoleNames.Seller);

        await Admin.Http.PutJsonAsync($"/api/users/{Admin.Id}/roles", new SetUserRolesDto([sellerRoleId]))
            .ExpectAsync(HttpStatusCode.Conflict);

        await Admin.Http.PostEmptyAsync($"/api/users/{Admin.Id}/deactivate").ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Desactivar_y_reactivar_un_usuario()
    {
        var user = await CreateUserRawAsync(RoleNames.InventoryManager);

        await Admin.Http.PostEmptyAsync($"/api/users/{user.Id}/deactivate").ExpectAsync(HttpStatusCode.NoContent);

        var detail = await (await Admin.Http.GetAsync($"/api/users/{user.Id}").ExpectAsync(HttpStatusCode.OK)).ReadAsync<UserDetailDto>();
        Assert.False(detail.IsActive);

        await Anonymous().PostJsonAsync("/api/auth/login", new Perrari.Application.DTOs.Auth.LoginDto(user.Email, user.Password))
            .ExpectAsync(HttpStatusCode.Unauthorized);

        await Admin.Http.PostEmptyAsync($"/api/users/{user.Id}/reactivate").ExpectAsync(HttpStatusCode.NoContent);
        await LoginAsync(user.Email, user.Password, RoleNames.InventoryManager);
    }

    [Fact]
    public async Task Editar_usuario_actualiza_nombre_y_correo_y_rechaza_un_correo_ajeno()
    {
        var a = await CreateUserRawAsync(RoleNames.Seller);
        var b = await CreateUserRawAsync(RoleNames.Seller);

        var updated = await (await Admin.Http.PutJsonAsync($"/api/users/{a.Id}", new UpdateUserDto("nuevo-nombre", "nuevo@perrari.test"))
            .ExpectAsync(HttpStatusCode.OK)).ReadAsync<UserDetailDto>();

        Assert.Equal("nuevo-nombre", updated.Username);
        Assert.Equal("nuevo@perrari.test", updated.Email);

        await Admin.Http.PutJsonAsync($"/api/users/{a.Id}", new UpdateUserDto("nuevo-nombre", b.Email))
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Listar_usuarios_filtra_por_rol_y_pagina()
    {
        await CreateUserRawAsync(RoleNames.Seller);
        await CreateUserRawAsync(RoleNames.Seller);
        await CreateUserRawAsync(RoleNames.InventoryManager);

        var sellerRoleId = await RoleIdAsync(RoleNames.Seller);
        var page = await (await Admin.Http.GetAsync($"/api/users?roleId={sellerRoleId}&page=1&pageSize=1").ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<PagedResult<UserListItemDto>>();

        Assert.Equal(2, page.TotalCount);
        Assert.Single(page.Items);
        Assert.Equal(2, page.TotalPages);
    }

    [Fact]
    public async Task Obtener_un_usuario_inexistente_responde_404()
    {
        await Admin.Http.GetAsync($"/api/users/{Guid.NewGuid()}").ExpectAsync(HttpStatusCode.NotFound);
    }
}
