using Perrari.Api.Extensions;
using Perrari.Api.Middlewares;
using Perrari.Api.Services;
using Perrari.Application;
using Perrari.Application.Interfaces.Services;
using Perrari.Infrastructure;
using Perrari.Infrastructure.Persistence.Seed;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Railway (y otros proveedores) indican el puerto en la variable PORT
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

builder.Services.AddControllers();
builder.Services.AddOpenApi();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.AddAuthRateLimiting();

// Origenes permitidos (Cors:AllowedOrigins, separados por coma). En Railway: Cors__AllowedOrigins
var allowedOrigins = (builder.Configuration["Cors:AllowedOrigins"] ?? "")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendPolicy", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var app = builder.Build();

// En desarrollo siempre se aplican las migraciones; en los demas ambientes solo si Database:ApplyMigrations = true
var applyMigrations = app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Database:ApplyMigrations");
await DatabaseInitializer.InitializeAsync(app.Services, app.Configuration, applyMigrations);

// 1. Manejo global de excepciones (envuelve todo el pipeline)
app.UseMiddleware<ExceptionHandlingMiddleware>();

// 2. Correlation ID para rastreo distribuido de peticiones
app.UseMiddleware<CorrelationIdMiddleware>();

// 3. Cabeceras de seguridad HTTP
app.UseMiddleware<SecurityHeadersMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

// El HTTPS lo termina el proxy del proveedor; la redireccion solo aplica en local
if (app.Environment.IsDevelopment())
    app.UseHttpsRedirection();

// 4. CORS (debe ir antes de RateLimiter, Authentication y Authorization)
app.UseCors("FrontendPolicy");

// 5. Limitador de peticiones
app.UseRateLimiter();

// 6. Autenticación y Autorización
app.UseAuthentication();
app.UseAuthorization();

// 7. Enrutamiento de controladores (la auditoría forense inmutable corre en AuditInterceptor)
app.MapControllers();

app.Run();

public partial class Program { }
