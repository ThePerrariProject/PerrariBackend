using System.Net.Http.Json;
using Perrari.Application.Common;
using Perrari.Application.Interfaces.Services;

namespace Perrari.Infrastructure.Email;

/// <summary>Envía por la API HTTP de Resend (POST /emails). El HttpClient llega ya configurado desde AddHttpClient.</summary>
public class ResendEmailSender(HttpClient http, EmailSettings settings) : IEmailSender
{
    public async Task SendAsync(string to, string subject, string htmlBody, string textBody, CancellationToken ct = default)
    {
        var from = string.IsNullOrWhiteSpace(settings.FromName)
            ? settings.FromAddress
            : $"{settings.FromName} <{settings.FromAddress}>";

        using var response = await http.PostAsJsonAsync("emails", new
        {
            from,
            to = new[] { to },
            subject,
            html = htmlBody,
            text = textBody
        }, ct);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Resend respondió {(int)response.StatusCode}: {body}");
        }
    }
}
