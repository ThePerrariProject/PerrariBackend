using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Perrari.Application.Interfaces.Services;

namespace Perrari.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Levanta la API completa en memoria. La configuracion (cadena de conexion, JWT, admin semilla) llega por
/// variables de entorno que fija ApiFixture ANTES de crear esta fabrica, porque Program.cs lee varios valores
/// al construir el host.
/// </summary>
public sealed class PerrariApiFactory(TestClock clock, FakeEmailQueue emails) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing" evita la redireccion a HTTPS y las migraciones automaticas de Development
        builder.UseEnvironment("Testing");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);

            services.RemoveAll<IEmailQueue>();
            services.AddSingleton<IEmailQueue>(emails);

            services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, TestRemoteIpStartupFilter>();
        });
    }
}
