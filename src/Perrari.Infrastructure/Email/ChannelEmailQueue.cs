using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Perrari.Application.Interfaces.Services;

namespace Perrari.Infrastructure.Email;

/// <summary>Cola en memoria (singleton). Si el proceso se reinicia con correos pendientes, se pierden: el usuario puede pedir otro enlace.</summary>
public sealed class ChannelEmailQueue(ILogger<ChannelEmailQueue> logger) : IEmailQueue
{
    private readonly Channel<EmailMessage> _channel =
        Channel.CreateBounded<EmailMessage>(new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.Wait });

    public ChannelReader<EmailMessage> Reader => _channel.Reader;

    public void Enqueue(EmailMessage message)
    {
        if (!_channel.Writer.TryWrite(message))
            logger.LogWarning("La cola de correos está llena; se descartó un correo.");
    }
}
