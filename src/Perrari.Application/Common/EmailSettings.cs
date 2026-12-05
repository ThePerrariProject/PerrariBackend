namespace Perrari.Application.Common;

public sealed class EmailSettings
{
    public const string SectionName = "Email";

    public string Provider { get; init; } = "Log";
    public string ApiKey { get; init; } = "";
    public string FromAddress { get; init; } = "";
    public string FromName { get; init; } = "Perrari";

    public string FrontendBaseUrl { get; init; } = "";
}

public sealed class PasswordResetSettings
{
    public const string SectionName = "PasswordReset";

    public int TokenMinutes { get; init; } = 30;
    public int MaxRequestsPerHour { get; init; } = 3;
}