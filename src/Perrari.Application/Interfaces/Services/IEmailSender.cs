namespace Perrari.Application.Interfaces.Services;

public interface IEmailSender
{
    /// <summary>Envía un correo. Lanza excepción si el proveedor lo rechaza.</summary>
    Task SendAsync(string to, string subject, string htmlBody, string textBody, CancellationToken ct = default);
}
