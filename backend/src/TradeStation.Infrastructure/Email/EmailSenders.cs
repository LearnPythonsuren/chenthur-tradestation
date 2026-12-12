using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using TradeStation.Application.Abstractions;

namespace TradeStation.Infrastructure.Email;

public sealed class EmailOptions
{
    public const string Section = "Email";

    /// <summary>Smtp, Pickup (writes .eml files; development only) or None.</summary>
    public string Provider { get; set; } = "Pickup";

    public string From { get; set; } = "Chenthur TradeStation <no-reply@localhost>";

    public string PickupDirectory { get; set; } = "data/mail";

    public string SmtpHost { get; set; } = "localhost";

    public int SmtpPort { get; set; } = 1025;

    /// <summary>None, StartTls or SslOnConnect. Use StartTls or SslOnConnect for any real mail server.</summary>
    public string SmtpSecurity { get; set; } = "StartTls";

    public string? SmtpUsername { get; set; }

    public string? SmtpPassword { get; set; }
}

internal static class MimeBuilder
{
    public static MimeMessage Build(EmailOptions o, EmailMessage m)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(o.From));
        message.To.Add(MailboxAddress.Parse(m.To));
        message.Subject = m.Subject;
        message.Body = new BodyBuilder { TextBody = m.TextBody, HtmlBody = m.HtmlBody }.ToMessageBody();
        return message;
    }
}

public sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var o = options.Value;
        using var client = new SmtpClient();
        var security = Enum.TryParse<SecureSocketOptions>(o.SmtpSecurity, true, out var s) ? s : SecureSocketOptions.StartTls;
        await client.ConnectAsync(o.SmtpHost, o.SmtpPort, security, cancellationToken);
        if (!string.IsNullOrEmpty(o.SmtpUsername))
        {
            await client.AuthenticateAsync(o.SmtpUsername, o.SmtpPassword ?? string.Empty, cancellationToken);
        }

        await client.SendAsync(MimeBuilder.Build(o, message), cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}

/// <summary>Development sender: writes each message as an .eml file instead of sending it.</summary>
public sealed class PickupDirectoryEmailSender(IOptions<EmailOptions> options, ILogger<PickupDirectoryEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var o = options.Value;
        Directory.CreateDirectory(o.PickupDirectory);
        var path = Path.Combine(o.PickupDirectory, $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}.eml");
        await MimeBuilder.Build(o, message).WriteToAsync(path, cancellationToken);
        logger.LogInformation("Development e-mail written to {Path}", path);
    }
}

public sealed class NullEmailSender(ILogger<NullEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        logger.LogWarning("E-mail delivery is disabled (Email:Provider=None); message '{Subject}' was not sent", message.Subject);
        return Task.CompletedTask;
    }
}
