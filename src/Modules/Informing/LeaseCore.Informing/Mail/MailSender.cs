using LeaseCore.Infrastructure.Hosting;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using MimeKit;

namespace LeaseCore.Informing.Mail;

/// <summary>
/// The SMTP server letters leave through. The address is <c>ConnectionStrings:smtp</c> (<c>smtp://host:port</c>, Mailpit
/// in Aspire); the account and the encryption are section <c>Informing:Smtp</c>, kept with the environment's secrets.
/// </summary>
public sealed class SmtpOptions
{
    public const string Section = "Informing:Smtp";

    public string? UserName { get; set; }

    public string? Password { get; set; }

    /// <summary><c>Auto</c> (STARTTLS when the server offers it, TLS on 465), <c>None</c>, <c>StartTls</c> or <c>SslOnConnect</c>.</summary>
    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.Auto;

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>Sends a composed letter; throws when the server does not take it.</summary>
public interface IMailSender
{
    Task SendAsync(MimeMessage message, CancellationToken ct);

    /// <summary>Connects and signs in without sending: the «Проверить подключение» button.</summary>
    Task CheckAsync(CancellationToken ct);

    /// <summary>The server as the settings page shows it, without the account: <c>smtp://mail.example.by:587</c>.</summary>
    string? Server { get; }
}

internal sealed class MailKitSender(IConfiguration configuration, IOptions<SmtpOptions> options) : IMailSender
{
    public string? Server => configuration.GetConnectionString("smtp");

    public async Task SendAsync(MimeMessage message, CancellationToken ct)
    {
        using var client = await ConnectAsync(ct);
        await client.SendAsync(FormatOptions.Default, new SmtpSendRequest(message), ct);
        await client.DisconnectAsync(true, ct);
    }

    public async Task CheckAsync(CancellationToken ct)
    {
        using var client = await ConnectAsync(ct);
        await client.NoOpAsync(ct);
        await client.DisconnectAsync(true, ct);
    }

    private async Task<SmtpClient> ConnectAsync(CancellationToken ct)
    {
        var address = Server is { Length: > 0 } server && Uri.TryCreate(server.Contains("://", StringComparison.Ordinal) ? server : $"smtp://{server}", UriKind.Absolute, out var uri)
            ? uri
            : throw new MailNotConfiguredException();
        var smtp = options.Value;
        var client = new SmtpClient { Timeout = (int)smtp.Timeout.TotalMilliseconds };
        try
        {
            var security = address.Scheme == "smtps" ? SecureSocketOptions.SslOnConnect : smtp.Security;
            if (!DeploymentProfile.IsDemo(configuration))
            {
                security = security switch
                {
                    SecureSocketOptions.Auto => SecureSocketOptions.StartTls,
                    SecureSocketOptions.StartTls or SecureSocketOptions.SslOnConnect => security,
                    _ => throw new InvalidOperationException("Production SMTP requires TLS."),
                };
            }
            await client.ConnectAsync(address.Host, address.IsDefaultPort || address.Port <= 0 ? 25 : address.Port, security, ct);
            if (!string.IsNullOrEmpty(smtp.UserName))
            {
                await client.AuthenticateAsync(smtp.UserName, smtp.Password ?? string.Empty, ct);
            }

            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}

/// <summary>No SMTP server is configured for the environment.</summary>
public sealed class MailNotConfiguredException() : InvalidOperationException("Почтовый сервер не настроен: задайте ConnectionStrings:smtp.");
