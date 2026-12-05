using Microsoft.Extensions.Logging;

namespace ProcVault.Core;

public sealed record EmailMessage(string Subject, string Body);

/// <summary>Sends change alerts. Implemented with MailKit in Infrastructure.</summary>
public interface INotifier
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

/// <summary>Used when email is disabled or has no recipients: logs instead of sending.</summary>
public sealed class NullNotifier(ILogger<NullNotifier> logger) : INotifier
{
    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        logger.LogInformation("Email disabled; would have sent: {Subject}", message.Subject);
        return Task.CompletedTask;
    }
}