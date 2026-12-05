using Perrari.Application.DTOs.Auth;

namespace Perrari.Application.Interfaces.Services;

public interface IPasswordResetService
{
    /// <summary>Genera el enlace y lo encola. Nunca revela si el correo existe.</summary>
    Task RequestAsync(ForgotPasswordDto dto, CancellationToken ct = default);

    /// <summary>Lanza el error genérico si el token no sirve (inexistente, vencido, usado, reemplazado o usuario inactivo).</summary>
    Task ValidateTokenAsync(string? token, CancellationToken ct = default);

    Task ResetAsync(ResetPasswordDto dto, CancellationToken ct = default);
}
