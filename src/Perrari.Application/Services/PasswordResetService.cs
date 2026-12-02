using FluentValidation;
using FluentValidation.Results;
using Perrari.Application.Common;
using Perrari.Application.DTOs.Auth;
using Perrari.Application.Interfaces.Repositories;
using Perrari.Application.Interfaces.Services;
using Perrari.Domain.Entities.Security;

namespace Perrari.Application.Services;

public class PasswordResetService(
    IUserRepository users,
    IPasswordResetTokenRepository resetTokens,
    IRefreshTokenRepository refreshTokens,
    IAuthEventRepository authEvents,
    IUnitOfWork unitOfWork,
    IPasswordHasher passwordHasher,
    IEmailQueue emailQueue,
    ICurrentUserService currentUser,
    TimeProvider timeProvider,
    EmailSettings emailSettings,
    PasswordResetSettings settings,
    IValidator<ForgotPasswordDto> forgotValidator,
    IValidator<ResetPasswordDto> resetValidator) : IPasswordResetService
{
    public const string InvalidLinkMessage = "El enlace no es válido o ya venció. Solicite uno nuevo.";

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    public async Task RequestAsync(ForgotPasswordDto dto, CancellationToken ct = default)
    {
        await forgotValidator.ValidateAndThrowAsync(dto, ct);

        var now = Now;
        var user = await users.GetByEmailAsync(dto.Email.Trim().ToLowerInvariant(), ct);

        // Sin usuario, o desactivado: no se hace nada y el controlador responde lo mismo de siempre.
        if (user is null || !user.IsActive)
            return;

        // Límite por correo: pasado el máximo en la última hora se ignora en silencio (misma respuesta).
        var recent = await resetTokens.CountSinceAsync(user.Id, now.AddHours(-1), ct);
        if (recent >= settings.MaxRequestsPerHour)
            return;

        await resetTokens.InvalidateActiveAsync(user.Id, now, ct);

        var (token, hash) = PasswordResetTokens.Generate();
        await resetTokens.AddAsync(
            PasswordResetToken.Create(user.Id, hash, now.AddMinutes(settings.TokenMinutes), now, currentUser.IpAddress), ct);
        await RecordAsync(user.Id, AuthEventTypes.PasswordResetRequested, now, ct);
        await unitOfWork.SaveChangesAsync(ct);

        var link = $"{emailSettings.FrontendBaseUrl.TrimEnd('/')}/restablecer-contrasena?token={Uri.EscapeDataString(token)}";
        var mail = PasswordResetEmail.Build(user.Username, link, settings.TokenMinutes);
        emailQueue.Enqueue(new EmailMessage(user.Email, mail.Subject, mail.Html, mail.Text));
    }

    public async Task ValidateTokenAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 200)
            throw InvalidLink();

        await LoadUsableAsync(token, Now, ct);
    }

    public async Task ResetAsync(ResetPasswordDto dto, CancellationToken ct = default)
    {
        await resetValidator.ValidateAndThrowAsync(dto, ct);

        var now = Now;
        var (resetToken, user) = await LoadUsableAsync(dto.Token, now, ct);

        if (PasswordPolicy.MatchesIdentity(dto.NewPassword, user.Email, user.Username))
            throw FieldError(nameof(dto.NewPassword), PasswordPolicy.IdentityMessage);
        if (passwordHasher.Verify(dto.NewPassword, user.PasswordHash))
            throw FieldError(nameof(dto.NewPassword), "La nueva contraseña debe ser distinta de la actual.");

        // UPDATE condicional: si otra petición ya gastó el token, esta no cambia nada.
        if (!await resetTokens.TryConsumeAsync(resetToken.Id, now, ct))
            throw InvalidLink();

        user.ChangePassword(passwordHasher.Hash(dto.NewPassword), now);
        user.Unlock(now); // reinicia el contador de intentos y quita el bloqueo temporal. No toca el 2FA.
        await RecordAsync(user.Id, AuthEventTypes.PasswordResetCompleted, now, ct);
        await unitOfWork.SaveChangesAsync(ct);

        // Se cierran todas las sesiones abiertas: quien tuviera acceso con la contraseña anterior pierde la sesión.
        await refreshTokens.RevokeAllActiveAsync(user.Id, now, ct);
    }

    private async Task<(PasswordResetToken Token, User User)> LoadUsableAsync(string token, DateTime now, CancellationToken ct)
    {
        var resetToken = await resetTokens.GetByHashAsync(PasswordResetTokens.Hash(token), ct);
        if (resetToken is null || !resetToken.IsUsable(now))
            throw InvalidLink();

        var user = await users.GetByIdAsync(resetToken.UserId, ct);
        if (user is null || !user.IsActive)
            throw InvalidLink();

        return (resetToken, user);
    }

    private Task RecordAsync(Guid userId, string eventType, DateTime now, CancellationToken ct)
        => authEvents.AddAsync(
            AuthEvent.Create(userId, eventType, currentUser.IpAddress ?? "unknown", currentUser.UserAgent, AuthEventStatuses.Success, now),
            ct);

    private static ValidationException InvalidLink() => FieldError("token", InvalidLinkMessage);

    private static ValidationException FieldError(string field, string message)
        => new(new[] { new ValidationFailure(field, message) });
}
