using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Perrari.Application.Interfaces.Services;

namespace Perrari.Infrastructure.Email;

/// <summary>Toma los correos de la cola y los envía. Un fallo se registra en el log y no afecta a nadie más.</summary>
public sealed class EmailDispatchWorker(
    ChannelEmailQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<EmailDispatchWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
                    await sender.SendAsync(message.To, message.Subject, message.HtmlBody, message.TextBody, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // No se registra el destinatario ni el cuerpo (traen el enlace con el token).
                    logger.LogError(ex, "No se pudo enviar el correo '{Subject}'.", message.Subject);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Apagado normal de la aplicación.
        }
    }
}
