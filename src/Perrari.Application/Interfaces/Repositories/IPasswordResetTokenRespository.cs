using Perrari.Domain.Entities.Security;

namespace Perrari.Application.Interfaces.Repositories;

public interface IPasswordResetTokenRepository
{
    Task AddAsync(PasswordResetToken token, CancellationToken ct = default);

    Task<PasswordResetToken?> GetByHashAsync(string tokenHash, CancellationToken ct = default);

    /// <summary>Cuántos enlaces se pidieron para el usuario desde la fecha indicada (usados o no).</summary>
    Task<int> CountSinceAsync(Guid userId, DateTime since, CancellationToken ct = default);

    /// <summary>Deja vencidos los tokens vigentes del usuario: solo el último solicitado debe servir.</summary>
    Task InvalidateActiveAsync(Guid userId, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// Marca el token como usado con un UPDATE condicional (sin usar y sin vencer). True solo para quien lo logra:
    /// dos peticiones simultáneas con el mismo token no pueden ganar las dos.
    /// </summary>
    Task<bool> TryConsumeAsync(Guid tokenId, DateTime now, CancellationToken ct = default);
}
