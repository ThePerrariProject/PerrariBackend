namespace Perrari.Application.DTOs.Auth;

public record ForgotPasswordDto(string Email);

public record ResetPasswordDto(string Token, string NewPassword);

public record PasswordResetRequestedDto(string Message)
{
    public const string Default = "Si el correo esta registrado, enviaremos un enlace para reestablecer la contrasena";
}