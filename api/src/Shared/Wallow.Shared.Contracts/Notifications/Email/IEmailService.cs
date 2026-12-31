namespace Wallow.Shared.Contracts.Notifications.Email;

/// <summary>
/// Immediately submit one HTML message to one mailbox. Completion means the provider
/// acknowledged the submission. It does not guarantee final inbox delivery. With managed
/// shared email, null selects the default sender. An override must match an enrolled
/// tenant sender exactly. A call makes at most one POST and schedules no background work.
/// </summary>
/// <remarks>
/// Managed callers must reconcile <see cref="EmailSubmissionException.AcceptanceUnknown"/>
/// before attempting another send. Cancellation before submission raises
/// <see cref="OperationCanceledException"/>. Cancellation during transport can be ambiguous.
/// </remarks>
public interface IEmailService
{
    Task SendAsync(string to, string? from, string subject, string body, CancellationToken cancellationToken = default);

    /// <summary>
    /// Send the supplied bytes (up to 10 MiB). For managed delivery, supply a safe
    /// filename and an explicit MIME type. The generic default permits .bin, .dat or extensionless filenames.
    /// A missing or rejected file fails the whole submission.
    /// </summary>
    Task SendWithAttachmentAsync(
        string to,
        string? from,
        string subject,
        string body,
        byte[] attachment,
        string attachmentName,
        string attachmentContentType = "application/octet-stream",
        CancellationToken cancellationToken = default);
}

/// <summary>A sanitized managed submission failure that never includes message content.</summary>
public sealed class EmailSubmissionException(bool acceptanceUnknown) : InvalidOperationException(
    acceptanceUnknown ? "Email acceptance is unknown. Reconcile before resending." : "Email submission was rejected.")
{
    public bool AcceptanceUnknown { get; } = acceptanceUnknown;
}
