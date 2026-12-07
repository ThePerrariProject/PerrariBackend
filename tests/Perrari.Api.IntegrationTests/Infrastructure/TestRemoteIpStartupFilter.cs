using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Perrari.Api.IntegrationTests.Infrastructure;

/// <summary>
/// El servidor de pruebas no trae IP remota, asi que el limitador de peticiones metia todo en la misma
/// particion ("unknown"). Este filtro asigna una IP distinta a cada peticion para que las pruebas no se
/// bloqueen entre si. Con la cabecera X-Test-Ip se fija una IP concreta (sirve para probar el 429).
/// </summary>
public sealed class TestRemoteIpStartupFilter : IStartupFilter
{
    public const string HeaderName = "X-Test-Ip";

    private static int _counter;

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(HeaderName, out var fixedIp)
                    && IPAddress.TryParse(fixedIp.ToString(), out var parsed))
                {
                    context.Connection.RemoteIpAddress = parsed;
                }
                else
                {
                    var n = (uint)Interlocked.Increment(ref _counter);
                    context.Connection.RemoteIpAddress = new IPAddress(
                        new byte[] { 10, (byte)(n >> 16), (byte)(n >> 8), (byte)n });
                }

                await nextMiddleware();
            });

            next(app);
        };
}
