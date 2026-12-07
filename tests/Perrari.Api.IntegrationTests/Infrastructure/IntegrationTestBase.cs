using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Perrari.Application.DTOs.Auth;
using Perrari.Application.DTOs.Usuarios;
using Perrari.Domain.Common;
using Perrari.Infrastructure.Persistence;

namespace Perrari.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Base de todas las pruebas: reinicia la base antes de cada prueba y deja al administrador con sesion iniciada.
/// Las pruebas no dependen del orden: cada una arma sus propios datos.
/// </summary>
public abstract class IntegrationTestBase(ApiFixture fixture) : IAsyncLifetime
{
    private sealed record RoleLite(Guid Id, string Name);

    private Dictionary<string, Guid>? _roleIds;

    protected ApiFixture Fixture => fixture;
    protected TestClock Clock => fixture.Clock;
    protected FakeEmailQueue Emails => fixture.Emails;

    protected ApiUser Admin { get; private set; } = default!;

    public virtual async Task InitializeAsync()
    {
        _roleIds = null;
        await fixture.ResetAsync();
        Admin = await LoginAsync(ApiFixture.AdminEmail, ApiFixture.AdminPassword, RoleNames.Admin);
    }

    public virtual Task DisposeAsync() => Task.CompletedTask;

    // ---------- Clientes HTTP ----------

    /// <summary>Cliente sin sesion.</summary>
    protected HttpClient Anonymous() => fixture.CreateClient();

    /// <summary>Cliente con un token cualquiera (por ejemplo uno manipulado o vencido).</summary>
    protected HttpClient WithToken(string token)
    {
        var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    protected async Task<ApiUser> LoginAsync(string email, string password, string role = "")
    {
        var anonymous = fixture.CreateClient();
        var response = await anonymous.PostJsonAsync("/api/auth/login", new LoginDto(email, password)).ExpectAsync(HttpStatusCode.OK);
        var login = await response.ReadAsync<LoginResponseDto>();

        if (login.Session is null)
            throw new InvalidOperationException("El usuario tiene 2FA activo; use el flujo de dos pasos.");

        return ToUser(login.Session, password, role);
    }

    protected ApiUser ToUser(AuthSessionDto session, string password, string role = "")
    {
        var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        return new ApiUser
        {
            Http = client,
            Id = session.User.Id,
            Email = session.User.Email,
            Password = password,
            Role = role,
            Session = session
        };
    }

    // ---------- Usuarios ----------

    protected async Task<Guid> RoleIdAsync(string roleName)
    {
        if (_roleIds is null)
        {
            var response = await Admin.Http.GetAsync("/api/roles").ExpectAsync(HttpStatusCode.OK);
            var roles = await response.ReadAsync<List<RoleLite>>();
            _roleIds = roles.ToDictionary(r => r.Name, r => r.Id);
        }

        return _roleIds[roleName];
    }

    public static string NewPassword() => "Pw1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(10));

    /// <summary>Crea un usuario con el rol indicado (lo hace el admin por la API) y inicia su sesion.</summary>
    protected async Task<ApiUser> CreateUserAsync(string roleName, string? tag = null)
    {
        var created = await CreateUserRawAsync(roleName, tag);
        return await LoginAsync(created.Email, created.Password, roleName);
    }

    /// <summary>Crea el usuario sin iniciar sesion. Devuelve su correo y contrasena.</summary>
    protected async Task<(Guid Id, string Email, string Password)> CreateUserRawAsync(string roleName, string? tag = null)
    {
        var suffix = tag ?? Guid.NewGuid().ToString("N")[..8];
        var email = $"{roleName.ToLowerInvariant().Replace('_', '.')}.{suffix}@perrari.test";
        var password = NewPassword();

        var dto = new CreateUserDto($"{roleName.ToLowerInvariant()}-{suffix}", email, password, [await RoleIdAsync(roleName)]);
        var response = await Admin.Http.PostJsonAsync("/api/users", dto).ExpectAsync(HttpStatusCode.Created);
        var detail = await response.ReadAsync<UserDetailDto>();

        return (detail.Id, email, password);
    }

    protected Task<ApiUser> NewSellerAsync(string? tag = null) => CreateUserAsync(RoleNames.Seller, tag);
    protected Task<ApiUser> NewInventoryManagerAsync(string? tag = null) => CreateUserAsync(RoleNames.InventoryManager, tag);

    // ---------- Base de datos (solo para verificar resultados) ----------

    protected async Task<T> QueryDbAsync<T>(Func<PerrariDbContext, Task<T>> query)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PerrariDbContext>();
        return await query(db);
    }

    protected async Task ExecuteDbAsync(Func<PerrariDbContext, Task> action)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PerrariDbContext>();
        await action(db);
    }
}
