using Perrari.Application.DTOs.Auth;

namespace Perrari.Api.IntegrationTests.Infrastructure;

/// <summary>Un usuario con sesion iniciada y un HttpClient listo para llamar a la API con su token.</summary>
public sealed class ApiUser
{
    public required HttpClient Http { get; init; }
    public required Guid Id { get; init; }
    public required string Email { get; init; }
    public required string Password { get; init; }
    public required string Role { get; init; }
    public required AuthSessionDto Session { get; init; }
}
