namespace OfficeSupply.Infrastructure.Email;

public sealed class EmailConfiguration
{
    public bool EnableDelivery { get; init; }
    public string PublicBaseUrl { get; init; } = string.Empty;
    public string From { get; init; } = string.Empty;
    public string SmtpServer { get; init; } = string.Empty;
    public int Port { get; init; } = 25;
    public string Username { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
}
