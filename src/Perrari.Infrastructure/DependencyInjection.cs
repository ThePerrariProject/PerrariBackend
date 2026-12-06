using System.Net.Http.Headers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Perrari.Application.Common;
using Perrari.Application.Interfaces.Repositories;
using Perrari.Application.Interfaces.Services;
using Perrari.Infrastructure.Email;
using Perrari.Infrastructure.Persistence;
using Perrari.Infrastructure.Persistence.Interceptors;
using Perrari.Infrastructure.Persistence.Repositories;
using Perrari.Infrastructure.Security;

namespace Perrari.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException(
                "Falta ConnectionStrings:DefaultConnection. Configúrala con User Secrets o variables de entorno.");

        services.AddScoped<AuditInterceptor>();

        services.AddDbContext<PerrariDbContext>((sp, options) =>
        {
            options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();
            options.AddInterceptors(sp.GetRequiredService<AuditInterceptor>());
        });

        services.Configure<JwtSettings>(configuration.GetSection(JwtSettings.SectionName));
        services.AddSingleton(TimeProvider.System);

        var dataProtection = services.AddDataProtection().SetApplicationName("Perrari");
        var keysPath = configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(keysPath))
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IAuthEventRepository, AuthEventRepository>();
        services.AddScoped<IPasswordResetTokenRepository, PasswordResetTokenRepository>();
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddScoped<IBranchRepository, BranchRepository>();
        services.AddScoped<IVehicleRepository, VehicleRepository>();
        services.AddScoped<IClientRepository, ClientRepository>();
        services.AddScoped<IQuotationRepository, QuotationRepository>();
        services.AddScoped<ISaleRepository, SaleRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        // Minutos que dura el apartado de un vehiculo (appsettings: Inventory:LockMinutes). Por defecto 30.
        var lockMinutes = int.TryParse(configuration[$"{InventorySettings.SectionName}:LockMinutes"], out var m) && m is >= 1 and <= 1440 ? m : 30;
        services.AddSingleton(new InventorySettings { LockMinutes = lockMinutes });

        // Ventas (appsettings: Sales). Tasa anual en % (0 a 100) y días de vigencia de una cotización (1 a 365).
        var salesSection = $"{SalesSettings.SectionName}:";
        var annualRate = decimal.TryParse(configuration[salesSection + "AnnualInterestRate"], System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var rate) && rate is >= 0m and <= 100m ? rate : 0m;
        var validDays = int.TryParse(configuration[salesSection + "QuotationValidDays"], out var days) && days is >= 1 and <= 365 ? days : 15;
        services.AddSingleton(new SalesSettings { AnnualInterestRate = annualRate, QuotationValidDays = validDays });

        AddEmail(services, configuration);

        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddSingleton<IJwtTokenGenerator, JwtTokenGenerator>();
        services.AddSingleton<IRefreshTokenGenerator, RefreshTokenGenerator>();
        services.AddSingleton<ITotpService, TotpService>();
        services.AddSingleton<ISecretProtector, SecretProtector>();
        services.AddSingleton<IRecoveryCodeService, RecoveryCodeService>();

        return services;
    }

    /// <summary>Lee y valida Email y PasswordReset al arrancar: si falta algo, la app no inicia (mejor que fallar al primer correo).</summary>
    private static void AddEmail(IServiceCollection services, IConfiguration configuration)
    {
        var email = new EmailSettings
        {
            Provider = configuration[$"{EmailSettings.SectionName}:Provider"] ?? "Log",
            ApiKey = configuration[$"{EmailSettings.SectionName}:ApiKey"] ?? "",
            FromAddress = configuration[$"{EmailSettings.SectionName}:FromAddress"] ?? "",
            FromName = configuration[$"{EmailSettings.SectionName}:FromName"] ?? "Perrari",
            FrontendBaseUrl = configuration[$"{EmailSettings.SectionName}:FrontendBaseUrl"] ?? ""
        };

        var reset = new PasswordResetSettings
        {
            TokenMinutes = int.TryParse(configuration[$"{PasswordResetSettings.SectionName}:TokenMinutes"], out var minutes) && minutes is >= 5 and <= 1440 ? minutes : 30,
            MaxRequestsPerHour = int.TryParse(configuration[$"{PasswordResetSettings.SectionName}:MaxRequestsPerHour"], out var max) && max is >= 1 and <= 20 ? max : 3
        };

        var useResend = email.Provider.Equals("Resend", StringComparison.OrdinalIgnoreCase);
        if (!useResend && !email.Provider.Equals("Log", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Email:Provider debe ser 'Resend' o 'Log'.");

        if (!Uri.TryCreate(email.FrontendBaseUrl, UriKind.Absolute, out var frontend)
            || (frontend.Scheme != Uri.UriSchemeHttp && frontend.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("Email:FrontendBaseUrl debe ser una URL absoluta http(s). Ej. http://localhost:3000");

        if (useResend && (string.IsNullOrWhiteSpace(email.ApiKey) || string.IsNullOrWhiteSpace(email.FromAddress)))
            throw new InvalidOperationException(
                "Con Email:Provider = Resend hacen falta Email:ApiKey (User Secrets o variable de entorno) y Email:FromAddress.");

        services.AddSingleton(email);
        services.AddSingleton(reset);
        services.AddSingleton<ChannelEmailQueue>();
        services.AddSingleton<IEmailQueue>(sp => sp.GetRequiredService<ChannelEmailQueue>());
        services.AddHostedService<EmailDispatchWorker>();

        if (useResend)
        {
            services.AddHttpClient<IEmailSender, ResendEmailSender>(client =>
            {
                client.BaseAddress = new Uri("https://api.resend.com/");
                client.Timeout = TimeSpan.FromSeconds(15);
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", email.ApiKey);
            });
        }
        else
        {
            services.AddScoped<IEmailSender, LogEmailSender>();
        }
    }
}
