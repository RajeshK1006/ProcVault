using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using ProcVault.Core;

namespace ProcVault.Infrastructure;

/// <summary>
/// Sends change digests over SMTP with MailKit (Microsoft recommends MailKit over System.Net.Mail.SmtpClient).
/// Opens one connection per email: the worker sends at most one email per database per cycle.
/// </summary>
public sealed class SmtpNotifier(EmailOptions options) : INotifier
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        var mime = new MimeMessage();
        mime.From.Add(MailboxAddress.Parse(options.From));
        foreach (var recipient in options.To)
        {
            mime.To.Add(MailboxAddress.Parse(recipient));
        }

        mime.Subject = message.Subject;
        mime.Body = new TextPart("plain") { Text = message.Body };

        using var client = new SmtpClient();

        var security = options.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None;
        await client.ConnectAsync(options.Host, options.Port, security, ct);

        if (!string.IsNullOrEmpty(options.UserName))
        {
            await client.AuthenticateAsync(options.UserName, options.Password ?? "", ct);
        }

        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(quit: true, ct);
    }
}