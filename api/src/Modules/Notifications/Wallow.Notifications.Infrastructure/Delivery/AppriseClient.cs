using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Wallow.Notifications.Domain.Channels.Email.Enums;

namespace Wallow.Notifications.Infrastructure.Delivery;

public sealed record TransportResult(EmailStatus Status, string? Reason = null, TimeSpan? RetryAfter = null);

public sealed partial class AppriseEmailAdapter(AppriseClient client, EmailRoutes routes)
{
    // Restricted to a single bare SMTP mailbox supported by the saved email plugin.
    [GeneratedRegex(@"\A[A-Za-z0-9_+%-]+(?:\.[A-Za-z0-9_+%-]+)*@[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)+\z", RegexOptions.None, 1000)]
    private static partial Regex Mailbox();

    public static bool IsValid(string address, string subject, string html) =>
        !string.IsNullOrEmpty(address) && address.Length <= 254 && address.IndexOf('@', StringComparison.Ordinal) <= 64 &&
        address.AsSpan().LastIndexOf('.') < address.Length - 2 &&
        Mailbox().IsMatch(address) && !string.IsNullOrWhiteSpace(subject) && subject.Length <= 500 &&
        !subject.Any(char.IsControl) && !string.IsNullOrWhiteSpace(html) && !html.Contains('\0', StringComparison.Ordinal);

    public Task<TransportResult> SendAsync(EmailRoute route, string recipient, string subject,
        string html, CancellationToken cancellationToken)
    {
        if (!route.Enabled || !routes.IsValid(route))
        {
            return Task.FromResult(new TransportResult(EmailStatus.Blocked, "route-invalid"));
        }
        if (!IsValid(recipient, subject, html))
        {
            return Task.FromResult(new TransportResult(EmailStatus.Failed, "invalid-content"));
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
}

public sealed class AppriseClient(HttpClient http, TimeProvider clock)
{
    internal async Task<TransportResult> NotifyAsync<T>(EmailRoute route, T payload, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, $"{route.Origin}/notify/{route.ConfigurationKey}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{route.Username}:{route.Password}")));
        // Apprise's WSGI stack requires a Content-Length. Streaming JsonContent can send
        // chunked requests that the application reads as an empty body.
        request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        try
        {
            // ResponseContentRead applies HttpClient's buffer limit and timeout through the last byte.
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound:
                    return new(EmailStatus.Blocked, "route-rejected");
                case HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnsupportedMediaType or HttpStatusCode.UnprocessableEntity:
                    return new(EmailStatus.Failed, "payload-rejected");
                case HttpStatusCode.TooManyRequests when route.RejectsBeforeSendOn429:
                    RetryConditionHeaderValue? hint = response.Headers.RetryAfter;
                    return new(EmailStatus.Pending, "throttled", hint?.Delta ?? hint?.Date - clock.GetUtcNow());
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
                            return new(EmailStatus.Accepted);
                        }
                    }
                    break;
            }
            return new(EmailStatus.Unknown, "unconfirmed-response");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            return new(EmailStatus.Unknown, "unconfirmed-transport");
        }
    }
}
