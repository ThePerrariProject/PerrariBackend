using System.Net;
using Perrari.Api.IntegrationTests.Infrastructure;
using Perrari.Application.DTOs.Auth;
using Perrari.Domain.Common;

namespace Perrari.Api.IntegrationTests.Auth;

[Collection(IntegrationCollection.Name)]
public class PasswordRecoveryTests(ApiFixture fixture) : IntegrationTestBase(fixture)
{
    private static Task<HttpResponseMessage> Forgot(HttpClient client, string email)
        => client.PostJsonAsync("/api/auth/forgot-password", new ForgotPasswordDto(email));

    private static Task<HttpResponseMessage> Reset(HttpClient client, string token, string newPassword)
        => client.PostJsonAsync("/api/auth/reset-password", new ResetPasswordDto(token, newPassword));

    private static Task<HttpResponseMessage> Validate(HttpClient client, string token)
        => client.GetAsync($"/api/auth/reset-password/validate?token={Uri.EscapeDataString(token)}");

    [Fact]
    public async Task Pedir_recuperacion_responde_lo_mismo_exista_o_no_el_correo()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);

        var existing = await Forgot(Anonymous(), user.Email).ExpectAsync(HttpStatusCode.Accepted);
        var unknown = await Forgot(Anonymous(), "nadie@perrari.test").ExpectAsync(HttpStatusCode.Accepted);

        Assert.Equal(await existing.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());

        // Solo al correo real se le envia algo
        Assert.Single(Emails.SentTo(user.Email));
        Assert.Empty(Emails.SentTo("nadie@perrari.test"));
    }

    [Fact]
    public async Task Un_usuario_desactivado_recibe_la_misma_respuesta_pero_ningun_correo()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);
        await Admin.Http.PostEmptyAsync($"/api/users/{user.Id}/deactivate").ExpectAsync(HttpStatusCode.NoContent);

        await Forgot(Anonymous(), user.Email).ExpectAsync(HttpStatusCode.Accepted);

        Assert.Empty(Emails.SentTo(user.Email));
    }

    [Fact]
    public async Task El_correo_trae_un_enlace_con_token_que_se_puede_validar()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);
        await Forgot(Anonymous(), user.Email);

        var token = Emails.LastResetToken(user.Email);

        await Validate(Anonymous(), token).ExpectAsync(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task El_enlace_funciona_una_sola_vez()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);
        await Forgot(Anonymous(), user.Email);
        var token = Emails.LastResetToken(user.Email);
        var newPassword = NewPassword();

        await Reset(Anonymous(), token, newPassword).ExpectAsync(HttpStatusCode.NoContent);

        // Segundo uso: ya no sirve
        await Reset(Anonymous(), token, NewPassword()).ExpectAsync(HttpStatusCode.BadRequest);
        await Validate(Anonymous(), token).ExpectAsync(HttpStatusCode.BadRequest);

        // La contrasena nueva entra, la vieja no
        await LoginAsync(user.Email, newPassword, RoleNames.Seller);
        await Anonymous().PostJsonAsync("/api/auth/login", new LoginDto(user.Email, user.Password))
            .ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Un_token_vencido_a_los_30_minutos_se_rechaza()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);
        await Forgot(Anonymous(), user.Email);
        var token = Emails.LastResetToken(user.Email);

        Clock.Advance(TimeSpan.FromMinutes(31));

        await Validate(Anonymous(), token).ExpectAsync(HttpStatusCode.BadRequest);
        await Reset(Anonymous(), token, NewPassword()).ExpectAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Un_token_inventado_o_vacio_se_rechaza()
    {
        await Validate(Anonymous(), "token-que-no-existe").ExpectAsync(HttpStatusCode.BadRequest);
        await Anonymous().GetAsync("/api/auth/reset-password/validate").ExpectAsync(HttpStatusCode.BadRequest);
        await Reset(Anonymous(), "token-que-no-existe", NewPassword()).ExpectAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Solo_el_ultimo_enlace_es_valido()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);

        await Forgot(Anonymous(), user.Email);
        var first = Emails.LastResetToken(user.Email);

        await Forgot(Anonymous(), user.Email);
        var second = Emails.LastResetToken(user.Email);

        Assert.NotEqual(first, second);
        await Validate(Anonymous(), first).ExpectAsync(HttpStatusCode.BadRequest);
        await Validate(Anonymous(), second).ExpectAsync(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Maximo_3_solicitudes_por_hora_por_usuario_y_la_respuesta_no_cambia()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);

        for (var i = 1; i <= 5; i++)
            await Forgot(Anonymous(), user.Email).ExpectAsync(HttpStatusCode.Accepted);

        Assert.Equal(3, Emails.SentTo(user.Email).Count);

        // Pasada la hora se puede volver a pedir
        Clock.Advance(TimeSpan.FromMinutes(61));
        await Forgot(Anonymous(), user.Email).ExpectAsync(HttpStatusCode.Accepted);
        Assert.Equal(4, Emails.SentTo(user.Email).Count);
    }

    [Fact]
    public async Task Restablecer_cierra_las_sesiones_anteriores_y_desbloquea_la_cuenta()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);
        var oldSession = (await LoginAsync(user.Email, user.Password, RoleNames.Seller)).Session;

        // Se bloquea la cuenta con 5 intentos fallidos
        for (var i = 1; i <= 5; i++)
            await Anonymous().PostJsonAsync("/api/auth/login", new LoginDto(user.Email, "Incorrecta!123456"));
        await Anonymous().PostJsonAsync("/api/auth/login", new LoginDto(user.Email, user.Password)).ExpectAsync(HttpStatusCode.Locked);

        await Forgot(Anonymous(), user.Email);
        var newPassword = NewPassword();
        await Reset(Anonymous(), Emails.LastResetToken(user.Email), newPassword).ExpectAsync(HttpStatusCode.NoContent);

        // La sesion que ya existia ya no se puede renovar
        await Anonymous().PostJsonAsync("/api/auth/refresh", new RefreshTokenDto(oldSession.RefreshToken))
            .ExpectAsync(HttpStatusCode.Unauthorized);

        // Y la cuenta quedo desbloqueada con la contrasena nueva
        await LoginAsync(user.Email, newPassword, RoleNames.Seller);
    }

    [Fact]
    public async Task Restablecer_con_una_contrasena_debil_o_igual_a_la_actual_responde_400()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);
        await Forgot(Anonymous(), user.Email);
        var token = Emails.LastResetToken(user.Email);

        var weak = await Reset(Anonymous(), token, "corta").ExpectAsync(HttpStatusCode.BadRequest);
        Assert.True((await weak.ReadProblemAsync()).HasErrorFor("NewPassword"));

        var same = await Reset(Anonymous(), token, user.Password).ExpectAsync(HttpStatusCode.BadRequest);
        Assert.True((await same.ReadProblemAsync()).HasErrorFor("NewPassword"));

        // El token no se gasto con los intentos fallidos
        await Validate(Anonymous(), token).ExpectAsync(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Restablecer_no_desactiva_el_2FA_del_usuario()
    {
        var user = await CreateUserRawAsync(RoleNames.Seller);
        var session = await LoginAsync(user.Email, user.Password, RoleNames.Seller);

        var setup = await (await session.Http.PostEmptyAsync("/api/auth/2fa/setup").ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<SetupTwoFactorResponseDto>();
        var code = new OtpNet.Totp(OtpNet.Base32Encoding.ToBytes(setup.Secret)).ComputeTotp();
        await session.Http.PostJsonAsync("/api/auth/2fa/enable", new EnableTwoFactorDto(code)).ExpectAsync(HttpStatusCode.OK);

        await Forgot(Anonymous(), user.Email);
        var newPassword = NewPassword();
        await Reset(Anonymous(), Emails.LastResetToken(user.Email), newPassword).ExpectAsync(HttpStatusCode.NoContent);

        var login = await (await Anonymous().PostJsonAsync("/api/auth/login", new LoginDto(user.Email, newPassword))
            .ExpectAsync(HttpStatusCode.OK)).ReadAsync<LoginResponseDto>();

        Assert.True(login.RequiresTwoFactor);
    }

    [Fact]
    public async Task Pedir_recuperacion_con_un_correo_mal_formado_responde_400()
    {
        await Forgot(Anonymous(), "esto-no-es-un-correo").ExpectAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Las_solicitudes_de_recuperacion_se_limitan_a_5_cada_15_minutos_por_IP_con_429()
    {
        var client = Anonymous();
        client.DefaultRequestHeaders.Add(TestRemoteIpStartupFilter.HeaderName, "203.0.113.77");

        for (var i = 1; i <= 5; i++)
            await Forgot(client, "nadie@perrari.test").ExpectAsync(HttpStatusCode.Accepted);

        await Forgot(client, "nadie@perrari.test").ExpectAsync(HttpStatusCode.TooManyRequests);
    }
}
