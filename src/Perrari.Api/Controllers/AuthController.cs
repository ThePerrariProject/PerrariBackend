using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Perrari.Application.DTOs.Auth;
using Perrari.Application.Interfaces.Services;

namespace Perrari.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(IAuthService auth, IPasswordResetService passwordReset) : ControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<LoginResponseDto>> Login(LoginDto dto, CancellationToken ct)
        => Ok(await auth.LoginAsync(dto, ct));

    [HttpPost("2fa/verify")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthSessionDto>> VerifyTwoFactor(VerifyTwoFactorDto dto, CancellationToken ct)
        => Ok(await auth.VerifyTwoFactorAsync(dto, ct));

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthSessionDto>> Refresh(RefreshTokenDto dto, CancellationToken ct)
        => Ok(await auth.RefreshAsync(dto, ct));

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(RefreshTokenDto dto, CancellationToken ct)
    {
        await auth.LogoutAsync(dto, ct);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<UserDto>> Me(CancellationToken ct)
        => Ok(await auth.GetProfileAsync(ct));

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordDto dto, CancellationToken ct)
    {
        await auth.ChangePasswordAsync(dto, ct);
        return NoContent();
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting("password-reset")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordDto dto, CancellationToken ct)
    {
        await passwordReset.RequestAsync(dto, ct);
        // Siempre 202 y el mismo mensaje, exista o no el correo.
        return Accepted(new PasswordResetRequestedDto(PasswordResetRequestedDto.Default));
    }

    [HttpGet("reset-password/validate")]
    [AllowAnonymous]
    [EnableRateLimiting("password-reset")]
    public async Task<IActionResult> ValidateResetToken([FromQuery] string? token, CancellationToken ct)
    {
        await passwordReset.ValidateTokenAsync(token, ct);
        return NoContent();
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting("password-reset")]
    public async Task<IActionResult> ResetPassword(ResetPasswordDto dto, CancellationToken ct)
    {
        await passwordReset.ResetAsync(dto, ct);
        return NoContent();
    }

    [HttpPost("2fa/setup")]
    [Authorize]
    public async Task<ActionResult<SetupTwoFactorResponseDto>> SetupTwoFactor(CancellationToken ct)
        => Ok(await auth.SetupTwoFactorAsync(ct));

    [HttpPost("2fa/enable")]
    [Authorize]
    public async Task<ActionResult<RecoveryCodesResponseDto>> EnableTwoFacotr(EnableTwoFactorDto dto, CancellationToken ct)
        => Ok(await auth.EnableTwoFactorAsync(dto, ct));

    [HttpPost("2fa/disable")]
    [Authorize]
    public async Task<IActionResult> DisableTwoFactor(DisableTwoFactorDto dto, CancellationToken ct)
    {
        await auth.DisableTwoFactorAsync(dto, ct);
        return NoContent();
    }
}