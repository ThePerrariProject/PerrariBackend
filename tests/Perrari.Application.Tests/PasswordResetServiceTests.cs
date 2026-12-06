using System.Text.RegularExpressions;
using FluentValidation;
using Perrari.Application.Common;
using Perrari.Application.DTOs.Auth;
using Perrari.Application.Interfaces.Services;
using Perrari.Application.Services;
using Perrari.Application.Validators.Auth;
using Perrari.Domain.Entities.Security;
using Xunit;

namespace Perrari.Application.Tests;

public class PasswordResetServiceTests
{
    private static readonly DateTime Start = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
    private const string OldPassword = "Vieja#Contra123";
    private const string NewPassword = "Nueva#Contra456";

    private readonly FakeUserRepository _users = new([]);
    private readonly FakePasswordResetTokenRepository _tokens = new();
    private readonly FakeRefreshTokenRepository _refresh = new();
    private readonly FakeAuthEventRepository _events = new();
    private readonly FakeEmailQueue _queue = new();
    private readonly ResetClock _clock = new(Start);
    private readonly PasswordResetService _service;
    private readonly User _ana;

    public PasswordResetServiceTests()
    {
        _ana = User.Create("ana", "ana@perrari.com", "hash:" + OldPassword, Start);
        _users.Store.Add(_ana);

        _service = new PasswordResetService(
            _users, _tokens, _refresh, _events, new FakeUnitOfWork(), new FakePasswordHasher(), _queue,
            new FakeCurrentUser(), _clock,
            new EmailSettings { FrontendBaseUrl = "http://localhost:3000/" },
            new PasswordResetSettings(),
            new ForgotPasswordDtoValidator(), new ResetPasswordDtoValidator());
    }

    private static string TokenFrom(EmailMessage mail)
        => Regex.Match(mail.TextBody, @"token=([A-Za-z0-9_-]+)").Groups[1].Value;

    private async Task<string> RequestAndGetTokenAsync(string email = "ana@perrari.com")
    {
        var before = _queue.Sent.Count;
        await _service.RequestAsync(new ForgotPasswordDto(email));
        Assert.Equal(before + 1, _queue.Sent.Count);
        return TokenFrom(_queue.Sent[^1]);
    }

    [Fact]
    public async Task Request_sends_one_email_with_the_link_and_stores_only_the_hash()
    {
        var token = await RequestAndGetTokenAsync();

        var mail = Assert.Single(_queue.Sent);
        Assert.Equal("ana@perrari.com", mail.To);
        Assert.Contains("http://localhost:3000/restablecer-contrasena?token=", mail.TextBody);
        Assert.Contains("http://localhost:3000/restablecer-contrasena?token=", mail.HtmlBody);

        var stored = Assert.Single(_tokens.Store);
        Assert.Equal(PasswordResetTokens.Hash(token), stored.TokenHash);
        Assert.NotEqual(token, stored.TokenHash);
        Assert.Equal(Start.AddMinutes(30), stored.ExpiresAt);
        Assert.Contains(_events.Events, e => e.EventType == AuthEventTypes.PasswordResetRequested && e.UserId == _ana.Id);
    }

    [Fact]
    public async Task Request_for_an_unknown_email_does_nothing_and_does_not_fail()
    {
        await _service.RequestAsync(new ForgotPasswordDto("nadie@perrari.com"));

        Assert.Empty(_queue.Sent);
        Assert.Empty(_tokens.Store);
        Assert.Empty(_events.Events);
    }

    [Fact]
    public async Task Request_for_a_deactivated_user_does_nothing()
    {
        _ana.Deactivate(Start);

        await _service.RequestAsync(new ForgotPasswordDto("ana@perrari.com"));

        Assert.Empty(_queue.Sent);
        Assert.Empty(_events.Events);
    }

    [Fact]
    public async Task Request_email_is_matched_ignoring_case()
    {
        await RequestAndGetTokenAsync("ANA@Perrari.com");
    }

    [Fact]
    public async Task Request_with_a_malformed_email_is_a_validation_error()
        => await Assert.ThrowsAsync<ValidationException>(() => _service.RequestAsync(new ForgotPasswordDto("no-es-correo")));

    [Fact]
    public async Task Request_is_limited_to_three_per_hour_per_user_and_stays_silent_after()
    {
        for (var i = 0; i < 3; i++)
            await RequestAndGetTokenAsync();

        await _service.RequestAsync(new ForgotPasswordDto("ana@perrari.com")); // no lanza, no envía
        Assert.Equal(3, _queue.Sent.Count);

        _clock.UtcNow = Start.AddMinutes(61); // pasó la hora
        await RequestAndGetTokenAsync();
        Assert.Equal(4, _queue.Sent.Count);
    }

    [Fact]
    public async Task Only_the_latest_requested_token_works()
    {
        var first = await RequestAndGetTokenAsync();
        _clock.UtcNow = Start.AddMinutes(1);
        var second = await RequestAndGetTokenAsync();

        var ex = await Assert.ThrowsAsync<ValidationException>(() => _service.ResetAsync(new ResetPasswordDto(first, NewPassword)));
        Assert.Equal(PasswordResetService.InvalidLinkMessage, ex.Errors.Single().ErrorMessage);

        await _service.ResetAsync(new ResetPasswordDto(second, NewPassword));
        Assert.Equal("hash:" + NewPassword, _ana.PasswordHash);
    }

    [Fact]
    public async Task Reset_changes_the_password_revokes_sessions_unlocks_and_records_the_event()
    {
        for (var i = 0; i < User.MaxFailedLogins; i++)
            _ana.RegisterFailedLogin(Start);
        Assert.True(_ana.IsLocked(Start));
        var token = await RequestAndGetTokenAsync();

        await _service.ResetAsync(new ResetPasswordDto(token, NewPassword));

        Assert.Equal("hash:" + NewPassword, _ana.PasswordHash);
        Assert.False(_ana.IsLocked(Start));
        Assert.Equal(0, _ana.FailedLoginCount);
        Assert.Contains(_ana.Id, _refresh.RevokedForUsers);
        Assert.Contains(_events.Events, e => e.EventType == AuthEventTypes.PasswordResetCompleted && e.UserId == _ana.Id);
    }

    [Fact]
    public async Task Reset_keeps_two_factor_as_it_was()
    {
        var token = await RequestAndGetTokenAsync();
        var before = _ana.TwoFactorEnabled;

        await _service.ResetAsync(new ResetPasswordDto(token, NewPassword));

        Assert.Equal(before, _ana.TwoFactorEnabled);
    }

    [Fact]
    public async Task A_token_cannot_be_used_twice()
    {
        var token = await RequestAndGetTokenAsync();
        await _service.ResetAsync(new ResetPasswordDto(token, NewPassword));

        var ex = await Assert.ThrowsAsync<ValidationException>(() => _service.ResetAsync(new ResetPasswordDto(token, "Otra#Contra789x")));
        Assert.Equal(PasswordResetService.InvalidLinkMessage, ex.Errors.Single().ErrorMessage);
    }

    [Fact]
    public async Task An_expired_token_is_rejected()
    {
        var token = await RequestAndGetTokenAsync();
        _clock.UtcNow = Start.AddMinutes(31);

        await Assert.ThrowsAsync<ValidationException>(() => _service.ResetAsync(new ResetPasswordDto(token, NewPassword)));
        await Assert.ThrowsAsync<ValidationException>(() => _service.ValidateTokenAsync(token));
    }

    [Fact]
    public async Task An_unknown_token_gets_the_same_generic_error()
    {
        var ex = await Assert.ThrowsAsync<ValidationException>(() => _service.ResetAsync(new ResetPasswordDto("inventado", NewPassword)));
        Assert.Equal(PasswordResetService.InvalidLinkMessage, ex.Errors.Single().ErrorMessage);
    }

    [Fact]
    public async Task A_user_deactivated_after_the_request_cannot_reset()
    {
        var token = await RequestAndGetTokenAsync();
        _ana.Deactivate(Start);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => _service.ResetAsync(new ResetPasswordDto(token, NewPassword)));
        Assert.Equal(PasswordResetService.InvalidLinkMessage, ex.Errors.Single().ErrorMessage);
    }

    [Fact]
    public async Task Weak_or_repeated_passwords_are_rejected_without_spending_the_token()
    {
        var token = await RequestAndGetTokenAsync();

        await Assert.ThrowsAsync<ValidationException>(() => _service.ResetAsync(new ResetPasswordDto(token, "corta")));
        var same = await Assert.ThrowsAsync<ValidationException>(() => _service.ResetAsync(new ResetPasswordDto(token, OldPassword)));
        Assert.Equal("NewPassword", same.Errors.Single().PropertyName);

        await _service.ValidateTokenAsync(token); // sigue vigente
        await _service.ResetAsync(new ResetPasswordDto(token, NewPassword));
    }

    [Fact]
    public async Task Validate_accepts_a_good_token_and_rejects_empty_ones()
    {
        var token = await RequestAndGetTokenAsync();

        await _service.ValidateTokenAsync(token);
        await Assert.ThrowsAsync<ValidationException>(() => _service.ValidateTokenAsync(null));
        await Assert.ThrowsAsync<ValidationException>(() => _service.ValidateTokenAsync("  "));
    }

    [Fact]
    public void Generated_tokens_are_unique_urlsafe_and_hash_to_64_characters()
    {
        var (a, hashA) = PasswordResetTokens.Generate();
        var (b, _) = PasswordResetTokens.Generate();

        Assert.NotEqual(a, b);
        Assert.Matches("^[A-Za-z0-9_-]+$", a);
        Assert.Equal(64, hashA.Length);
        Assert.Equal(hashA, PasswordResetTokens.Hash(a));
    }
}
