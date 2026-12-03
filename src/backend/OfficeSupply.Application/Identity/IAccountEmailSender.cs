namespace OfficeSupply.Application.Identity;

public interface IAccountEmailSender
{
    Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken);
}
