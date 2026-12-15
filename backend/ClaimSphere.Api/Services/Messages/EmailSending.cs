using System.Threading.Channels;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ClaimSphere.Api.Services.Messages;

public record OutgoingEmail(string To, string Subject, string Html, string Text);

// Emails wait here and are sent in the background, so a slow or missing mail server never slows
// down or breaks what the person was doing.
public class EmailQueue
{
    private readonly Channel<OutgoingEmail> _channel = Channel.CreateUnbounded<OutgoingEmail>();

    public void Enqueue(OutgoingEmail email) => _channel.Writer.TryWrite(email);

    public ChannelReader<OutgoingEmail> Reader => _channel.Reader;
}

public interface IEmailSender
{
    Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken);
}

public class SmtpEmailSender : IEmailSender
{
    private readonly EmailOptions _options;

    public SmtpEmailSender(IOptions<EmailOptions> options)
    {
        _options = options.Value;
    }

    public async Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(_options.From));
        message.To.Add(MailboxAddress.Parse(email.To));
        message.Subject = email.Subject;
        message.Body = new BodyBuilder { HtmlBody = email.Html, TextBody = email.Text }.ToMessageBody();

        using var client = new SmtpClient { Timeout = 10000 };
        await client.ConnectAsync(_options.Host, _options.Port,
            _options.UseSsl ? SecureSocketOptions.Auto : SecureSocketOptions.None, cancellationToken);
        if (!string.IsNullOrEmpty(_options.User))
        {
            await client.AuthenticateAsync(_options.User, _options.Password ?? string.Empty, cancellationToken);
        }
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}

public class EmailBackgroundSender : BackgroundService
{
    private readonly EmailQueue _queue;
    private readonly IEmailSender _sender;
    private readonly ILogger<EmailBackgroundSender> _logger;

    public EmailBackgroundSender(EmailQueue queue, IEmailSender sender, ILogger<EmailBackgroundSender> logger)
    {
        _queue = queue;
        _sender = sender;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var email in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await _sender.SendAsync(email, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("Email \"{Subject}\" to {To} not sent: {Error}. Is the test inbox running? (docker compose up -d mailpit)",
                    email.Subject, email.To, ex.Message);
            }
        }
    }
}
