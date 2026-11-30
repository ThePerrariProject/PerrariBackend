using Microsoft.EntityFrameworkCore;
using Perrari.Application.Interfaces.Repositories;
using Perrari.Domain.Entities.Security;

namespace Perrari.Infrastructure.Persistence.Repositories;

public class PasswordResetTokenRepository(PerrariDbContext db) : IPasswordResetTokenRepository
{
    public async Task AddAsync(PasswordResetToken token, CancellationToken ct = default)
        => await db.PasswordResetTokens.AddAsync(token, ct);

    public Task<PasswordResetToken?> GetByHashAsync(string tokenHash, CancellationToken ct = default)
        => db.PasswordResetTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

    public Task<int> CountSinceAsync(Guid userId, DateTime since, CancellationToken ct = default)
        => db.PasswordResetTokens.CountAsync(t => t.UserId == userId && t.CreatedAt >= since, ct);

    public Task InvalidateActiveAsync(Guid userId, DateTime now, CancellationToken ct = default)
        => db.PasswordResetTokens
            .Where(t => t.UserId == userId && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, now), ct);

    public async Task<bool> TryConsumeAsync(Guid tokenId, DateTime now, CancellationToken ct = default)
    {
        var rows = await db.PasswordResetTokens
            .Where(t => t.Id == tokenId && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);

        return rows == 1;
    }
}
