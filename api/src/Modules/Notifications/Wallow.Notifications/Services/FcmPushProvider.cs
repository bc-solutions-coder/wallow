using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed partial class FcmPushProvider(
    HttpClient http,
    string credential,
    ILogger<FcmPushProvider> logger) : IPushProvider
{
    public async Task<PushDeliveryResult> SendAsync(PushMessage message, string deviceToken, CancellationToken cancellationToken = default)
    {
        if (!NativePushToken.IsValid(PushPlatform.Fcm, deviceToken))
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
                if (response.StatusCode != HttpStatusCode.OK ||
                    !Confirmed(await response.Content.ReadAsByteArrayAsync(cancellationToken)))
                {
                    return new(false, "FCM acceptance was not confirmed.", Uncertain: true);
                }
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

    private static bool Confirmed(byte[] content)
    {
        using JsonDocument receipt = JsonDocument.Parse(content, new JsonDocumentOptions { AllowDuplicateProperties = false });
        JsonElement root = receipt.RootElement;
        return root.ValueKind == JsonValueKind.Object && root.GetPropertyCount() == 1 &&
            root.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String &&
            name.GetString() is { Length: <= 512 } resource && MessageName().IsMatch(resource);
    }

    [GeneratedRegex(@"\Aprojects/[a-z0-9][a-z0-9-]*/messages/[A-Za-z0-9_.%:-]+\z", RegexOptions.None, 1000)]
    private static partial Regex MessageName();

    [LoggerMessage(Level = LogLevel.Information, Message = "FCM accepted a push request.")]
    private static partial void LogPushSent(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "FCM rejected a push request with HTTP {Status}.")]
    private static partial void LogPushFailed(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Error, Message = "FCM acceptance was not confirmed.")]
    private static partial void LogPushException(ILogger logger);
}
