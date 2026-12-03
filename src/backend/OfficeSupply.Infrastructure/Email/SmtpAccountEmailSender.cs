using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using OfficeSupply.Application.Identity;

namespace OfficeSupply.Infrastructure.Email;

internal sealed class SmtpAccountEmailSender(EmailConfiguration settings) : IAccountEmailSender
{
    public async Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken)
    {
        if (!settings.EnableDelivery)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(settings.Username) || string.IsNullOrWhiteSpace(settings.Password))
        {
            throw new InvalidOperationException("SMTP credentials must be configured.");
        }

        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(settings.From));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        using var smtp = new SmtpClient { Timeout = 10000 };
        await smtp.ConnectAsync(settings.SmtpServer, settings.Port, SecureSocketOptions.StartTls, cancellationToken);
        await smtp.AuthenticateAsync(settings.Username, settings.Password, cancellationToken);
        var result = await smtp.SendAsync(FormatOptions.Default, new SmtpSendRequest(message), cancellationToken);
        if (!result.AcceptedRecipients.Any())
        {
            throw new InvalidOperationException("SMTP did not accept the recipient.");
        }
        await smtp.DisconnectAsync(true, cancellationToken);
    }
}
