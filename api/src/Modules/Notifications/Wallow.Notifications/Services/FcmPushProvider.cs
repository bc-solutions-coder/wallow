using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push.Entities;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed partial class FcmPushProvider(
    HttpClient http,
    string credential,
    ILogger<FcmPushProvider> logger) : IPushProvider
{
    public async Task<PushDeliveryResult> SendAsync(PushMessage message, string deviceToken, CancellationToken cancellationToken = default)
    {
        // Preserve legacy single-part FCM registrations. A 32-byte Apple
        // token, topic, URL or list must never be forwarded as a Firebase token.
        if (deviceToken is not { Length: > 0 and <= 2048 }
            || (deviceToken.Length == 64 && deviceToken.All(char.IsAsciiHexDigit))
            || !RegistrationToken().IsMatch(deviceToken))
        {
            return new PushDeliveryResult(false, "FCM requires a single Firebase registration token.");
        }

        string url = "https://fcm.googleapis.com/v1/projects/-/messages:send";

        using HttpRequestMessage request = new(HttpMethod.Post, url);

        JsonElement payload = JsonSerializer.SerializeToElement(new
        {
            message = new
            {
                token = deviceToken,
                notification = new
                {
                    title = message.Title,
                    body = message.Body
                }
            }
        });

        request.Content = new StringContent(payload.GetRawText(), Encoding.UTF8, "application/json");

        try
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                LogPushSent(logger);
                return new PushDeliveryResult(true, null);
            }

            int status = (int)response.StatusCode;
            LogPushFailed(logger, status);
            return new PushDeliveryResult(false, $"FCM returned HTTP {status}.");
        }
        catch (FormatException)
        {
            return new PushDeliveryResult(false, "FCM credentials are invalid.");
        }
        catch (Exception)
        {
            LogPushException(logger);
            return new PushDeliveryResult(false, "FCM acceptance was not confirmed.", Uncertain: true);
        }
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+(?::[A-Za-z0-9_-]+)?\z", RegexOptions.None, 1000)]
    private static partial Regex RegistrationToken();

    [LoggerMessage(Level = LogLevel.Information, Message = "FCM accepted a push request.")]
    private static partial void LogPushSent(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "FCM rejected a push request with HTTP {Status}.")]
    private static partial void LogPushFailed(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Error, Message = "FCM acceptance was not confirmed.")]
    private static partial void LogPushException(ILogger logger);
}
