using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Perrari.Application.Interfaces.Services;

namespace Perrari.Infrastructure.Email;

/// <summary>
/// Para desarrollo: no envía nada. En Development escribe el correo (con el enlace) en el log;
/// en cualquier otro entorno solo avisa que no se envió, para no filtrar enlaces a los logs de producción.
/// </summary>
public class LogEmailSender(IHostEnvironment environment, ILogger<LogEmailSender> logger) : IEmailSender
{
    public Task SendAsync(string to, string subject, string htmlBody, string textBody, CancellationToken ct = default)
    {
        if (environment.IsDevelopment())
            logger.LogInformation("[CORREO SIMULADO] Para: {To} | Asunto: {Subject}{NewLine}{Body}", to, subject, Environment.NewLine, textBody);
        else
            logger.LogWarning("Email:Provider es 'Log' fuera de Development: el correo '{Subject}' no se envió.", subject);

        return Task.CompletedTask;
    }
}
