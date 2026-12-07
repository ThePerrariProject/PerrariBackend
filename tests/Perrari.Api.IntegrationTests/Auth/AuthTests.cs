using System.Net;
using OtpNet;
using Perrari.Api.IntegrationTests.Infrastructure;
using Perrari.Application.DTOs.Auth;
using Perrari.Domain.Common;

namespace Perrari.Api.IntegrationTests.Auth;

[Collection(IntegrationCollection.Name)]
public class AuthTests(ApiFixture fixture) : IntegrationTestBase(fixture)
{
    private static Task<HttpResponseMessage> PostLogin(HttpClient client, string email, string password)
        => client.PostJsonAsync("/api/auth/login", new LoginDto(email, password));

    private static Task<HttpResponseMessage> PostRefresh(HttpClient client, string refreshToken)
        => client.PostJsonAsync("/api/auth/refresh", new RefreshTokenDto(refreshToken));

    // ---------- Login ----------

    [Fact]
    public async Task Login_con_credenciales_correctas_entrega_sesion_con_rol_y_tokens()
    {
        var response = await PostLogin(Anonymous(), ApiFixture.AdminEmail, ApiFixture.AdminPassword).ExpectAsync(HttpStatusCode.OK);
        var login = await response.ReadAsync<LoginResponseDto>();

        Assert.False(login.RequiresTwoFactor);
        Assert.Null(login.TwoFactorToken);
        Assert.NotNull(login.Session);
        Assert.False(string.IsNullOrWhiteSpace(login.Session!.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(login.Session.RefreshToken));
        Assert.Contains(RoleNames.Admin, login.Session.User.Roles);
        Assert.Equal(ApiFixture.AdminEmail, login.Session.User.Email);
    }

    [Fact]
    public async Task Me_devuelve_el_perfil_del_usuario_autenticado()
    {
        var response = await Admin.Http.GetAsync("/api/auth/me").ExpectAsync(HttpStatusCode.OK);
        var me = await response.ReadAsync<UserDto>();

        Assert.Equal(Admin.Id, me.Id);
        Assert.Equal(ApiFixture.AdminEmail, me.Email);
    }

    [Fact]
    public async Task Login_con_contrasena_incorrecta_y_con_correo_inexistente_responden_igual_401()
    {
        var wrongPassword = await PostLogin(Anonymous(), ApiFixture.AdminEmail, "Incorrecta!123456")
            .ExpectAsync(HttpStatusCode.Unauthorized);
        var unknownEmail = await PostLogin(Anonymous(), "nadie@perrari.test", "Incorrecta!123456")
            .ExpectAsync(HttpStatusCode.Unauthorized);

        var a = await wrongPassword.ReadProblemAsync();
        var b = await unknownEmail.ReadProblemAsync();

        Assert.Equal(a.Title, b.Title); // no se revela si la cuenta existe
    }

    [Fact]
    public async Task Login_de_usuario_desactivado_responde_401_como_si_no_existiera()
    {
        var seller = await CreateUserRawAsync(RoleNames.Seller);
        await Admin.Http.PostEmptyAsync($"/api/users/{seller.Id}/deactivate").ExpectAsync(HttpStatusCode.NoContent);

        await PostLogin(Anonymous(), seller.Email, seller.Password).ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Cinco_intentos_fallidos_bloquean_la_cuenta_con_423_y_el_bloqueo_vence_a_los_15_minutos()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);

        for (var i = 1; i <= 5; i++)
            await PostLogin(Anonymous(), user.Email, "Incorrecta!123456").ExpectAsync(HttpStatusCode.Unauthorized);

        // Bloqueada: ni siquiera la contrasena correcta entra
        await PostLogin(Anonymous(), user.Email, user.Password).ExpectAsync(HttpStatusCode.Locked);

        Clock.Advance(TimeSpan.FromMinutes(14));
        await PostLogin(Anonymous(), user.Email, user.Password).ExpectAsync(HttpStatusCode.Locked);

        Clock.Advance(TimeSpan.FromMinutes(2));
        await PostLogin(Anonymous(), user.Email, user.Password).ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Un_administrador_puede_desbloquear_una_cuenta_bloqueada()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);
        for (var i = 1; i <= 5; i++)
            await PostLogin(Anonymous(), user.Email, "Incorrecta!123456");

        await PostLogin(Anonymous(), user.Email, user.Password).ExpectAsync(HttpStatusCode.Locked);

        await Admin.Http.PostEmptyAsync($"/api/users/{user.Id}/unlock").ExpectAsync(HttpStatusCode.NoContent);

        await PostLogin(Anonymous(), user.Email, user.Password).ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Login_es_limitado_a_10_peticiones_por_minuto_por_IP_con_429()
    {
        var client = Anonymous();
        client.DefaultRequestHeaders.Add(TestRemoteIpStartupFilter.HeaderName, "203.0.113.50");

        for (var i = 1; i <= 10; i++)
            await PostLogin(client, "nadie@perrari.test", "Incorrecta!123456").ExpectAsync(HttpStatusCode.Unauthorized);

        await PostLogin(client, "nadie@perrari.test", "Incorrecta!123456").ExpectAsync(HttpStatusCode.TooManyRequests);
    }

    // ---------- Refresh ----------

    [Fact]
    public async Task Refresh_entrega_una_sesion_nueva_con_otro_refresh_token()
    {
        var first = Admin.Session;

        var response = await PostRefresh(Anonymous(), first.RefreshToken).ExpectAsync(HttpStatusCode.OK);
        var second = await response.ReadAsync<AuthSessionDto>();

        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        Assert.NotEqual(first.AccessToken, second.AccessToken);

        // El access token nuevo sirve
        await WithToken(second.AccessToken).GetAsync("/api/auth/me").ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refresh_rechaza_un_token_ya_reemplazado_y_cierra_todas_las_sesiones_del_usuario()
    {
        var first = Admin.Session;

        var second = await (await PostRefresh(Anonymous(), first.RefreshToken).ExpectAsync(HttpStatusCode.OK)).ReadAsync<AuthSessionDto>();

        // Reusar el viejo = posible robo: 401 y se revocan todas las sesiones
        await PostRefresh(Anonymous(), first.RefreshToken).ExpectAsync(HttpStatusCode.Unauthorized);

        // El token nuevo tambien quedo revocado
        await PostRefresh(Anonymous(), second.RefreshToken).ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_con_un_token_inventado_responde_401()
    {
        await PostRefresh(Anonymous(), Convert.ToBase64String(Guid.NewGuid().ToByteArray())).ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_vencido_a_las_8_horas_responde_401()
    {
        var token = Admin.Session.RefreshToken;

        Clock.Advance(TimeSpan.FromHours(8).Add(TimeSpan.FromMinutes(1)));

        await PostRefresh(Anonymous(), token).ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_revoca_el_refresh_token()
    {
        var token = Admin.Session.RefreshToken;

        await Anonymous().PostJsonAsync("/api/auth/logout", new RefreshTokenDto(token)).ExpectAsync(HttpStatusCode.NoContent);

        await PostRefresh(Anonymous(), token).ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Desactivar_un_usuario_cierra_sus_sesiones()
    {
        var seller = await NewSellerAsync();

        await Admin.Http.PostEmptyAsync($"/api/users/{seller.Id}/deactivate").ExpectAsync(HttpStatusCode.NoContent);

        await PostRefresh(Anonymous(), seller.Session.RefreshToken).ExpectAsync(HttpStatusCode.Unauthorized);
    }

    // ---------- 401 / 403 ----------

    [Fact]
    public async Task Sin_token_los_endpoints_protegidos_responden_401()
    {
        await Anonymous().GetAsync("/api/clients").ExpectAsync(HttpStatusCode.Unauthorized);
        await Anonymous().GetAsync("/api/vehicles").ExpectAsync(HttpStatusCode.Unauthorized);
        await Anonymous().GetAsync("/api/auth/me").ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Con_un_token_manipulado_responde_401()
    {
        var tampered = Admin.Session.AccessToken[..^3] + "abc";

        await WithToken(tampered).GetAsync("/api/clients").ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task El_token_temporal_de_2FA_no_sirve_como_access_token()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);
        var seller = await LoginAsync(user.Email, user.Password, RoleNames.Seller);
        await EnableTwoFactorAsync(seller);

        var login = await (await PostLogin(Anonymous(), user.Email, user.Password).ExpectAsync(HttpStatusCode.OK)).ReadAsync<LoginResponseDto>();

        Assert.True(login.RequiresTwoFactor);
        await WithToken(login.TwoFactorToken!).GetAsync("/api/clients").ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Con_token_valido_pero_sin_permiso_responde_403_sin_cuerpo()
    {
        var seller = await NewSellerAsync();

        var response = await seller.Http.GetAsync("/api/users").ExpectAsync(HttpStatusCode.Forbidden);

        Assert.Equal(0, (await response.Content.ReadAsByteArrayAsync()).Length);
    }

    // ---------- Cambio de contrasena ----------

    [Fact]
    public async Task Cambiar_contrasena_con_la_actual_incorrecta_responde_400_en_el_campo()
    {
        var seller = await NewSellerAsync();

        var response = await seller.Http
            .PostJsonAsync("/api/auth/change-password", new ChangePasswordDto("Incorrecta!123456", NewPassword()))
            .ExpectAsync(HttpStatusCode.BadRequest);

        Assert.True((await response.ReadProblemAsync()).HasErrorFor("CurrentPassword"));
    }

    [Fact]
    public async Task Cambiar_contrasena_permite_entrar_con_la_nueva_y_ya_no_con_la_anterior()
    {
        var seller = await NewSellerAsync();
        var newPassword = NewPassword();

        await seller.Http.PostJsonAsync("/api/auth/change-password", new ChangePasswordDto(seller.Password, newPassword))
            .ExpectAsync(HttpStatusCode.NoContent);

        await PostLogin(Anonymous(), seller.Email, seller.Password).ExpectAsync(HttpStatusCode.Unauthorized);
        await PostLogin(Anonymous(), seller.Email, newPassword).ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Cambiar_contrasena_con_una_debil_responde_400()
    {
        var seller = await NewSellerAsync();

        var response = await seller.Http
            .PostJsonAsync("/api/auth/change-password", new ChangePasswordDto(seller.Password, "corta"))
            .ExpectAsync(HttpStatusCode.BadRequest);

        Assert.True((await response.ReadProblemAsync()).HasErrorFor("NewPassword"));
    }

    // ---------- 2FA ----------

    private static string CodeFor(string secret, int secondsAhead = 0)
        => new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(DateTime.UtcNow.AddSeconds(secondsAhead));

    /// <summary>Activa el 2FA del usuario y devuelve su secreto y los codigos de recuperacion.</summary>
    private async Task<(string Secret, IReadOnlyList<string> RecoveryCodes)> EnableTwoFactorAsync(ApiUser user)
    {
        var setup = await (await user.Http.PostEmptyAsync("/api/auth/2fa/setup").ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<SetupTwoFactorResponseDto>();

        var codes = await (await user.Http.PostJsonAsync("/api/auth/2fa/enable", new EnableTwoFactorDto(CodeFor(setup.Secret)))
            .ExpectAsync(HttpStatusCode.OK)).ReadAsync<RecoveryCodesResponseDto>();

        return (setup.Secret, codes.Codes);
    }

    [Fact]
    public async Task Activar_2FA_con_un_codigo_incorrecto_responde_400()
    {
        var seller = await NewSellerAsync();
        await seller.Http.PostEmptyAsync("/api/auth/2fa/setup").ExpectAsync(HttpStatusCode.OK);

        await seller.Http.PostJsonAsync("/api/auth/2fa/enable", new EnableTwoFactorDto("000000"))
            .ExpectAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Con_2FA_activo_el_login_pide_el_segundo_paso_y_el_codigo_TOTP_entrega_la_sesion()
    {
        var seller = await NewSellerAsync();
        var (secret, recovery) = await EnableTwoFactorAsync(seller);

        Assert.NotEmpty(recovery);

        var login = await (await PostLogin(Anonymous(), seller.Email, seller.Password).ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<LoginResponseDto>();

        Assert.True(login.RequiresTwoFactor);
        Assert.Null(login.Session);
        Assert.False(string.IsNullOrWhiteSpace(login.TwoFactorToken));

        // El codigo del paso actual ya se uso al activar; se usa el del siguiente paso (+30 s, dentro de la ventana permitida)
        var verify = new VerifyTwoFactorDto(login.TwoFactorToken!, CodeFor(secret, secondsAhead: 30));
        var session = await (await Anonymous().PostJsonAsync("/api/auth/2fa/verify", verify).ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<AuthSessionDto>();

        await WithToken(session.AccessToken).GetAsync("/api/auth/me").ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Un_codigo_2FA_incorrecto_responde_401()
    {
        var seller = await NewSellerAsync();
        await EnableTwoFactorAsync(seller);

        var login = await (await PostLogin(Anonymous(), seller.Email, seller.Password).ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<LoginResponseDto>();

        await Anonymous().PostJsonAsync("/api/auth/2fa/verify", new VerifyTwoFactorDto(login.TwoFactorToken!, "000000"))
            .ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Un_codigo_de_recuperacion_sirve_una_sola_vez()
    {
        var seller = await NewSellerAsync();
        var (_, recovery) = await EnableTwoFactorAsync(seller);
        var code = recovery[0];

        var first = await (await PostLogin(Anonymous(), seller.Email, seller.Password).ExpectAsync(HttpStatusCode.OK)).ReadAsync<LoginResponseDto>();
        await Anonymous().PostJsonAsync("/api/auth/2fa/verify", new VerifyTwoFactorDto(first.TwoFactorToken!, code))
            .ExpectAsync(HttpStatusCode.OK);

        var second = await (await PostLogin(Anonymous(), seller.Email, seller.Password).ExpectAsync(HttpStatusCode.OK)).ReadAsync<LoginResponseDto>();
        await Anonymous().PostJsonAsync("/api/auth/2fa/verify", new VerifyTwoFactorDto(second.TwoFactorToken!, code))
            .ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Un_administrador_puede_reiniciar_el_2FA_de_otro_usuario()
    {
        var seller = await NewSellerAsync();
        await EnableTwoFactorAsync(seller);

        await Admin.Http.PostEmptyAsync($"/api/users/{seller.Id}/2fa/reset").ExpectAsync(HttpStatusCode.NoContent);

        var login = await (await PostLogin(Anonymous(), seller.Email, seller.Password).ExpectAsync(HttpStatusCode.OK)).ReadAsync<LoginResponseDto>();
        Assert.False(login.RequiresTwoFactor);
        Assert.NotNull(login.Session);
    }
}
