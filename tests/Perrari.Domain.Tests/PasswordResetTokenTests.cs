using Perrari.Domain.Entities.Security;
using Perrari.Domain.Exceptions;
using Xunit;

namespace Perrari.Domain.Tests;

public class PasswordResetTokenTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly string Hash = new('a', PasswordResetToken.HashLength);

    private static PasswordResetToken NewToken() => PasswordResetToken.Create(Guid.NewGuid(), Hash, Now.AddMinutes(30), Now, "127.0.0.1");

    [Fact]
    public void Create_sets_fields_and_starts_unused()
    {
        var userId = Guid.NewGuid();
        var token = PasswordResetToken.Create(userId, Hash, Now.AddMinutes(30), Now, "127.0.0.1");

        Assert.Equal(userId, token.UserId);
        Assert.Equal(Hash, token.TokenHash);
        Assert.Null(token.UsedAt);
        Assert.True(token.IsUsable(Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    public void Create_rejects_a_hash_that_is_not_64_characters(string hash)
        => Assert.Throws<DomainException>(() => PasswordResetToken.Create(Guid.NewGuid(), hash, Now.AddMinutes(30), Now, null));

    [Fact]
    public void Create_rejects_an_expiry_that_is_not_in_the_future()
        => Assert.Throws<DomainException>(() => PasswordResetToken.Create(Guid.NewGuid(), Hash, Now, Now, null));

    [Fact]
    public void Token_is_usable_until_it_expires()
    {
        var token = NewToken();

        Assert.True(token.IsUsable(Now.AddMinutes(29)));
        Assert.False(token.IsUsable(Now.AddMinutes(30))); // en el instante de vencimiento ya no sirve
        Assert.False(token.IsUsable(Now.AddHours(2)));
    }

    [Fact]
    public void Used_token_is_not_usable_and_cannot_be_used_twice()
    {
        var token = NewToken();
        token.MarkUsed(Now.AddMinutes(1));

        Assert.False(token.IsUsable(Now.AddMinutes(2)));
        Assert.Throws<DomainException>(() => token.MarkUsed(Now.AddMinutes(2)));
    }

    [Fact]
    public void Expired_token_cannot_be_marked_used()
        => Assert.Throws<DomainException>(() => NewToken().MarkUsed(Now.AddMinutes(31)));

    [Fact]
    public void Invalidate_expires_a_pending_token_immediately()
    {
        var token = NewToken();
        token.Invalidate(Now.AddMinutes(5));

        Assert.False(token.IsUsable(Now.AddMinutes(5)));
    }
}
