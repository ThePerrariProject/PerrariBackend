using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Perrari.Application.Interfaces.Services;

namespace Perrari.Api.IntegrationTests.Infrastructure;

/// <summary>Sustituye a la cola de correos: no envia nada (ni a Resend) y deja los mensajes a la vista de las pruebas.</summary>
public sealed partial class FakeEmailQueue : IEmailQueue
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public void Enqueue(EmailMessage message) => _messages.Enqueue(message);

    public IReadOnlyList<EmailMessage> Messages => _messages.ToArray();

    public void Clear() => _messages.Clear();

    public IReadOnlyList<EmailMessage> SentTo(string email)
        => Messages.Where(m => string.Equals(m.To, email, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Token del enlace de recuperacion del ultimo correo enviado a ese destinatario.</summary>
    public string LastResetToken(string email)
    {
        var message = SentTo(email).LastOrDefault()
            ?? throw new InvalidOperationException($"No se envio ningun correo a {email}.");

        return ExtractToken(message);
    }

    public static string ExtractToken(EmailMessage message)
    {
        var match = TokenRegex().Match(message.TextBody);
        if (!match.Success)
            match = TokenRegex().Match(message.HtmlBody);
        if (!match.Success)
            throw new InvalidOperationException("El correo no trae un enlace con token.");

        return Uri.UnescapeDataString(match.Groups[1].Value);
    }

    [GeneratedRegex(@"restablecer-contrasena\?token=([A-Za-z0-9_\-%\.~]+)")]
    private static partial Regex TokenRegex();
}
