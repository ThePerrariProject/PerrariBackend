using Perrari.Application.Interfaces.Repositories;
using Perrari.Application.Interfaces.Services;
using Perrari.Domain.Entities.Security;

namespace Perrari.Application.Tests;

// Usan FakeUserRepository, FakeRefreshTokenRepository, FakeAuthEventRepository, FakeUnitOfWork,
// FakePasswordHasher y FakeCurrentUser del Fakes.cs del módulo de Personal.

internal sealed class ResetClock(DateTime utcNow) : TimeProvider
{
    public DateTime UtcNow { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(UtcNow, DateTimeKind.Utc));
}

internal sealed class FakeEmailQueue : IEmailQueue
{
    public List<EmailMessage> Sent { get; } = [];

    public void Enqueue(EmailMessage message) => Sent.Add(message);
}

internal sealed class FakePasswordResetTokenRepository : IPasswordResetTokenRepository
{
    public List<PasswordResetToken> Store { get; } = [];

    public Task AddAsync(PasswordResetToken token, CancellationToken ct = default)
    {
        Store.Add(token);
        return Task.CompletedTask;
    }

    public Task<PasswordResetToken?> GetByHashAsync(string tokenHash, CancellationToken ct = default)
        => Task.FromResult(Store.FirstOrDefault(t => t.TokenHash == tokenHash));

    public Task<int> CountSinceAsync(Guid userId, DateTime since, CancellationToken ct = default)
        => Task.FromResult(Store.Count(t => t.UserId == userId && t.CreatedAt >= since));

    public Task InvalidateActiveAsync(Guid userId, DateTime now, CancellationToken ct = default)
    {
        foreach (var token in Store.Where(t => t.UserId == userId))
            token.Invalidate(now);
        return Task.CompletedTask;
    }

    public Task<bool> TryConsumeAsync(Guid tokenId, DateTime now, CancellationToken ct = default)
    {
        var token = Store.FirstOrDefault(t => t.Id == tokenId);
        if (token is null || !token.IsUsable(now))
            return Task.FromResult(false);

        token.MarkUsed(now);
        return Task.FromResult(true);
    }
}
