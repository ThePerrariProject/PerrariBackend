using Perrari.Domain.Common;
using Perrari.Domain.Exceptions;

namespace Perrari.Domain.Entities.Security;

public class PasswordResetToken : BaseEntity
{
    public const int HashLength = 64;

    private PasswordResetToken() { }

    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = default!;
    public DateTime ExpiresAt { get; private set; }
    public DateTime? UsedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public string? IpAddress { get; private set; }

    public static PasswordResetToken Create(Guid userId, string tokenHash, DateTime expiresAt, DateTime now, string? ipAddress)
    {
        if (string.IsNullOrWhiteSpace(tokenHash) || tokenHash.Length != HashLength)
            throw new DomainException("El hash del token de recuperacion es invalido");
        if (expiresAt <= now)
            throw new DomainException("El token de recuperacion debe vencer despues de su creacion");

        return new PasswordResetToken
        {
            UserId = userId,
            TokenHash = tokenHash,
            ExpiresAt = expiresAt,
            CreatedAt = now,
            IpAddress = ipAddress
        };
    }

    public bool IsUsable(DateTime now) => UsedAt is null && ExpiresAt > now;

    public void MarkUsed(DateTime now)
    {
        if (!IsUsable(now))
            throw new DomainException("El token de recuperacion ya no es valido");

        UsedAt = now;
    }

    public void Invalidate(DateTime now)
    {
        if (UsedAt is null && ExpiresAt > now)
            ExpiresAt = now;
    }
}