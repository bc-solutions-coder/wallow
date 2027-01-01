using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed partial class TwilioSmsProvider(
    HttpClient http,
    IOptions<TwilioSettings> settings,
    ILogger<TwilioSmsProvider> logger) : ISmsProvider
{
    private readonly TwilioSettings _settings = settings.Value;

    public async Task<SmsDeliveryResult> SendAsync(string to, string body, CancellationToken cancellationToken = default)
    {
        string url = $"https://api.twilio.com/2010-04-01/Accounts/{_settings.AccountSid}/Messages.json";

        using HttpRequestMessage request = new(HttpMethod.Post, url);

        string credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{_settings.AccountSid}:{_settings.AuthToken}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["To"] = to,
            ["From"] = _settings.FromNumber,
            ["Body"] = body
        });

        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                // Error bodies and reason phrases can echo the destination or submitted text.
                LogSmsFailed(logger, (int)response.StatusCode);
                return new SmsDeliveryResult(false, null, "SMS rejected.");
            }

            using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
            string? sid = doc.RootElement.TryGetProperty("sid", out JsonElement value) ? value.GetString() : null;
            LogSmsSent(logger);
            return new SmsDeliveryResult(true, sid, null);
        }
        catch (Exception)
        {
            LogSmsException(logger);
            return new SmsDeliveryResult(false, null, "SMS acceptance unconfirmed.");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "SMS submission accepted")]
    private static partial void LogSmsSent(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SMS submission rejected with HTTP {Status}")]
    private static partial void LogSmsFailed(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Error, Message = "SMS acceptance unconfirmed")]
    private static partial void LogSmsException(ILogger logger);
}
