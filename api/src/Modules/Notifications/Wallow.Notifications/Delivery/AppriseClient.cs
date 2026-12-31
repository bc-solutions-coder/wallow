using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Wallow.Notifications.Domain.Delivery;

namespace Wallow.Notifications.Infrastructure.Delivery;

public sealed record TransportResult(DeliveryStatus Status, string? Reason = null, TimeSpan? RetryAfter = null);

public sealed partial class AppriseEmailAdapter(AppriseClient client, EmailRoutes routes)
{
    // Restricted to a single bare SMTP mailbox supported by the saved email plugin.
    [GeneratedRegex(@"\A[A-Za-z0-9_+%-]+(?:\.[A-Za-z0-9_+%-]+)*@[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)+\z", RegexOptions.None, 1000)]
    private static partial Regex Mailbox();

    public static bool IsMailbox(string address) =>
        !string.IsNullOrEmpty(address) && address.Length <= 254 && address.IndexOf('@', StringComparison.Ordinal) <= 64 &&
        address.AsSpan().LastIndexOf('.') < address.Length - 2 &&
        Mailbox().IsMatch(address);

    public static bool IsValid(string address, string subject, string html) =>
        IsMailbox(address) && !string.IsNullOrWhiteSpace(subject) && subject.Length <= 500 &&
        !subject.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029') &&
        !string.IsNullOrWhiteSpace(html) && !html.Contains('\0', StringComparison.Ordinal);

    public Task<TransportResult> SendAsync(EmailRoute route, string recipient, string subject,
        string html, CancellationToken cancellationToken)
    {
        if (!route.Enabled || !routes.IsValid(route))
        {
            return Task.FromResult(new TransportResult(DeliveryStatus.Blocked, "route-invalid"));
        }
        if (!IsValid(recipient, subject, html))
        {
            return Task.FromResult(new TransportResult(DeliveryStatus.Failed, "invalid-content"));
        }

        // The caller cannot supply a URL, attachment, tag or extra template keys.
        return client.NotifyAsync(route, new
        {
            tag = route.Tag,
            template = new { recipient },
            title = subject,
            body = html,
            format = "html"
        }, cancellationToken);
    }

    private const int MaxAttachmentBytes = 10 * 1024 * 1024;

    [GeneratedRegex(@"\A[\p{L}\p{N}][\p{L}\p{N}\p{M} _+.,()\-]{0,249}\z", RegexOptions.None, 1000)]
    private static partial Regex Filename();

    [GeneratedRegex(@"\A(?:application|audio|font|image|model|text|video)/[a-z0-9][a-z0-9!#$&^_.+\-]{0,126}\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex MimeType();

    internal async Task<TransportResult> SendWithAttachmentAsync(EmailRoute route, string recipient, string subject,
        string html, byte[] attachment, string filename, string mimeType, CancellationToken cancellationToken)
    {
        if (!route.Enabled || !routes.IsValid(route))
        {
            return new(DeliveryStatus.Blocked, "route-invalid");
        }

        // Apprise 2.5 limits multipart bodies to 32,768 characters and guesses a
        // type from the filename for application/octet-stream. Never send a
        // guessed type instead of the caller's declared type.
        if (!IsValid(recipient, subject, html) || html.Length > 32768 ||
            attachment is null || attachment.Length > MaxAttachmentBytes ||
            string.IsNullOrEmpty(filename) || !Filename().IsMatch(filename) || filename[^1] is ' ' or '.' ||
            string.IsNullOrEmpty(mimeType) || !Ascii.IsValid(mimeType) || !MimeType().IsMatch(mimeType) ||
            mimeType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase) &&
                filename.Contains('.', StringComparison.Ordinal) &&
                !filename.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) &&
                !filename.EndsWith(".dat", StringComparison.OrdinalIgnoreCase))
        {
            return new(DeliveryStatus.Failed, "invalid-attachment");
        }

        // Take ownership before yielding. A caller may reuse its array while
        // HTTP is in flight. Never write attachments to disk or a retry record.
        byte[] snapshot = attachment.AsSpan().ToArray();
        try
        {
            using MultipartFormDataContent form = new();
            using StringContent tag = new(route.Tag);
            using StringContent address = new(recipient);
            using StringContent body = new(html);
            using StringContent format = new("html");
            form.Add(tag, "tag");
            form.Add(address, "template[recipient]");
            form.Add(body, "body");
            form.Add(format, "format");
            using ByteArrayContent file = new(snapshot);
            file.Headers.ContentType = new MediaTypeHeaderValue(mimeType);
            form.Add(file, "attach", filename);
            // Ingress must accept the complete 10 MiB file plus framing and fields.
            if (form.Headers.ContentLength is null or > 11 * 1024 * 1024)
            {
                return new(DeliveryStatus.Failed, "payload-too-large");
            }

            // The pinned form's title field stops at 250 characters. Its
            // documented UTF-8 title header preserves the full 500 characters.
            return await client.SubmitAsync(route, form, subject, cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(snapshot);
        }
    }
}

public sealed class AppriseClient(HttpClient http, TimeProvider clock)
{
    internal async Task<TransportResult> NotifyAsync<T>(AppriseRoute route, T payload, CancellationToken cancellationToken)
    {
        // Apprise's WSGI stack requires a Content-Length. Streaming JsonContent can send
        // chunked requests that the application reads as an empty body.
        using ByteArrayContent content = new(JsonSerializer.SerializeToUtf8Bytes(payload));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        // Keep worker POSTs within the original attempt budget. Only shared
        // attachment uploads can use the longer HttpClient timeout.
        using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(10));
        return await SubmitAsync(route, content, null, budget.Token);
    }

    internal async Task<TransportResult> SubmitAsync(AppriseRoute route, HttpContent content, string? title,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, $"{route.Origin}/notify/{route.ConfigurationKey}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{route.Username}:{route.Password}")));
        if (title is not null)
        {
            request.Headers.Add("X-Apprise-Title", title);
        }
        request.Content = content;

        try
        {
            // ResponseContentRead applies HttpClient's buffer limit and timeout through the last byte.
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound:
                    return new(DeliveryStatus.Blocked, "route-rejected");
                case HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnsupportedMediaType or HttpStatusCode.UnprocessableEntity:
                    return new(DeliveryStatus.Failed, "payload-rejected");
                case HttpStatusCode.TooManyRequests when route.RejectsBeforeSendOn429:
                    RetryConditionHeaderValue? hint = response.Headers.RetryAfter;
                    return new(DeliveryStatus.Pending, "throttled", hint?.Delta ?? hint?.Date - clock.GetUtcNow());
                case HttpStatusCode.OK when response.Content.Headers.ContentType?.MediaType == "application/json":
                    using (JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken)))
                    {
                        JsonElement root = json.RootElement;
                        if (root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Count() == 2 &&
                            root.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.Null &&
                            root.TryGetProperty("details", out JsonElement details) && details.ValueKind == JsonValueKind.Array &&
                            details.EnumerateArray().All(entry => entry.ValueKind == JsonValueKind.Array &&
                                entry.GetArrayLength() == 3 && entry.EnumerateArray().All(field => field.ValueKind == JsonValueKind.String)))
                        {
                            return new(DeliveryStatus.Accepted);
                        }
                    }
                    break;
            }
            return new(DeliveryStatus.Unknown, "unconfirmed-response");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            return new(DeliveryStatus.Unknown, "unconfirmed-transport");
        }
    }
}
