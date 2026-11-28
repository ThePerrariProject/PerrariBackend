namespace Perrari.Application.Interfaces.Services;

public record EmailMessage(string To, string Subject, string HtmlBody, string TextBody);

/// <summary>
/// Cola en memoria: el servicio encola y un proceso en segundo plano envía con IEmailSender.
/// Así la respuesta HTTP no espera al proveedor (y no revela si el correo existía por el tiempo de respuesta).
/// </summary>
public interface IEmailQueue
{
    void Enqueue(EmailMessage message);
}
