using System.Diagnostics;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using Polly;
using Polly.Registry;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.Channels.Email.Telemetry;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed partial class SmtpEmailProvider(
    IOptions<SmtpSettings> settings,
    ResiliencePipelineProvider<string> pipelineProvider,
    ILogger<SmtpEmailProvider> logger) : IEmailProvider
{
    private readonly SmtpSettings _settings = settings.Value;
    private readonly ResiliencePipeline _smtpPipeline = pipelineProvider.GetPipeline("smtp");
    private const string Failure = "SMTP submission failed.";

    public async Task<EmailDeliveryResult> SendAsync(EmailDeliveryRequest request, CancellationToken cancellationToken = default)
    {
        using MimeMessage message = request.Attachment.HasValue
            ? BuildMessageWithAttachment(request)
            : BuildMessage(request);

        try
        {
            await SendWithPipelineAsync(message, cancellationToken);
            return new EmailDeliveryResult(true, null);
        }
        catch (Exception)
        {
            return new EmailDeliveryResult(false, Failure);
        }
    }

    private MimeMessage BuildMessage(EmailDeliveryRequest request)
    {
        MimeMessage message = new();

        message.From.Add(string.IsNullOrWhiteSpace(request.From)
            ? new MailboxAddress(_settings.DefaultFromName, _settings.DefaultFromAddress)
            : MailboxAddress.Parse(request.From));

        message.To.Add(MailboxAddress.Parse(request.To));
        message.Subject = request.Subject ?? string.Empty;

        message.Body = new TextPart("html")
        {
            Text = request.Body
        };

        return message;
    }

    private MimeMessage BuildMessageWithAttachment(EmailDeliveryRequest request)
    {
        const int maxAttachmentSizeBytes = 10 * 1024 * 1024;

        ReadOnlyMemory<byte> attachment = request.Attachment!.Value;

        if (attachment.Length > maxAttachmentSizeBytes)
        {
            throw new InvalidOperationException(
                $"Attachment size ({attachment.Length / 1024 / 1024}MB) exceeds maximum allowed size (10MB)");
        }

        MimeMessage message = new();

        message.From.Add(string.IsNullOrWhiteSpace(request.From)
            ? new MailboxAddress(_settings.DefaultFromName, _settings.DefaultFromAddress)
            : MailboxAddress.Parse(request.From));

        message.To.Add(MailboxAddress.Parse(request.To));
        message.Subject = request.Subject ?? string.Empty;

        BodyBuilder builder = new()
        {
            HtmlBody = request.Body
        };

        builder.Attachments.Add(
            request.AttachmentName ?? "attachment",
            attachment.ToArray(),
            ContentType.Parse(request.AttachmentContentType));

        message.Body = builder.ToMessageBody();

        return message;
    }

    private async Task SendWithPipelineAsync(MimeMessage message, CancellationToken cancellationToken = default)
    {
        using Activity? activity = EmailModuleTelemetry.ActivitySource.StartActivity();
        try
        {
            await _smtpPipeline.ExecuteAsync(ct => SendAttemptAsync(message, ct), cancellationToken);
            LogEmailSent(logger);
        }
        catch (Exception ex)
        {
            LogEmailFailed(logger);

            activity?.SetStatus(ActivityStatusCode.Error);
            activity?.AddEvent(new ActivityEvent("exception", tags: new()
            {
                { "error.type", ex.GetType().Name }
            }));

            throw;
        }
    }

    private async ValueTask SendAttemptAsync(MimeMessage message, CancellationToken ct)
    {
        try
        {
            await using SmtpClient client = new();
            client.Timeout = _settings.TimeoutSeconds * 1000;

            SecureSocketOptions secureSocketOptions = _settings.UseSsl
                ? SecureSocketOptions.StartTls
                : SecureSocketOptions.None;
            await client.ConnectAsync(_settings.Host, _settings.Port, secureSocketOptions, ct);

            if (!string.IsNullOrWhiteSpace(_settings.Username) && !string.IsNullOrWhiteSpace(_settings.Password))
            {
                await client.AuthenticateAsync(_settings.Username, _settings.Password, ct);
            }

            await client.SendAsync(new MailKit.SendRequest(message), ct);
            await client.DisconnectAsync(true, ct);
        }
        // Redact before the resilience pipeline sees or logs an SMTP response.
        catch (OperationCanceledException)
        {
            throw new OperationCanceledException(ct);
        }
        catch (Exception)
        {
#pragma warning disable MA0054 // The provider exception can contain a mailbox, credential or SMTP response.
            throw new InvalidOperationException(Failure);
#pragma warning restore MA0054
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "SMTP submission accepted")]
    private static partial void LogEmailSent(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = Failure)]
    private static partial void LogEmailFailed(ILogger logger);
}
