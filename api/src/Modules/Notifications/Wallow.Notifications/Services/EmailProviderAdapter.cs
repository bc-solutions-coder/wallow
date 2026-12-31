using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Notifications.Email;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed class EmailProviderAdapter(IEmailProvider emailProvider) : IEmailService
{
    public Task SendAsync(string to, string? from, string subject, string body, CancellationToken cancellationToken = default) =>
        SubmitAsync(new(to, from, subject, body), cancellationToken);

    public Task SendWithAttachmentAsync(
        string to,
        string? from,
        string subject,
        string body,
        byte[] attachment,
        string attachmentName,
        string attachmentContentType = "application/octet-stream",
        CancellationToken cancellationToken = default) =>
        SubmitAsync(new(to, from, subject, body, attachment, attachmentName, attachmentContentType), cancellationToken);

    private async Task SubmitAsync(EmailDeliveryRequest request, CancellationToken cancellationToken)
    {
        // Legacy retry jobs log exceptions and persist their messages. Provider
        // diagnostics can echo addresses, message content or credentials.
        const string failure = "Legacy email submission failed.";
        EmailDeliveryResult result;
        try
        {
            result = await emailProvider.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception)
        {
            throw new InvalidOperationException(failure);
        }

        if (!result.Success)
        {
            throw new InvalidOperationException(failure);
        }
    }
}
