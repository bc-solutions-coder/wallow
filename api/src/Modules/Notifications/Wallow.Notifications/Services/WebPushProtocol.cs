using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed class WebPushProtocol(HttpClient http)
{
    internal static bool IsValidSubscription(WebPushSubscription subscription, DateTimeOffset now)
    {
        if (!WebPushTransport.IsSafeEndpoint(subscription.Endpoint)
            || subscription.Keys is not { P256dh.Length: 87, Auth.Length: 22 }
            || (subscription.ExpirationTime is long expiration && expiration <= now.ToUnixTimeMilliseconds()))
        {
            return false;
        }

        try
        {
            byte[] publicKey = Base64Url.DecodeFromChars(subscription.Keys.P256dh);
            byte[] auth = Base64Url.DecodeFromChars(subscription.Keys.Auth);
            if (publicKey.Length != 65 || publicKey[0] != 4 || auth.Length != 16
                || Base64Url.EncodeToString(publicKey) != subscription.Keys.P256dh
                || Base64Url.EncodeToString(auth) != subscription.Keys.Auth)
            {
                return false;
            }
            using ECDiffieHellman key = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = publicKey[1..33], Y = publicKey[33..65] },
            });
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or CryptographicException)
        {
            return false;
        }
    }

    public async Task<PushDeliveryResult> SendAsync(
        WebPushSubscription subscription,
        WebPushSigningKey signingKey,
        string subject,
        string payload,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsValidSubscription(subscription, DateTimeOffset.UtcNow) || signingKey.Retired || string.IsNullOrEmpty(signingKey.PrivateKey))
        {
            return new(false, "Web Push subscription or signing credentials are invalid.");
        }

        if (!PushContent.IsValidText(payload) || Encoding.UTF8.GetByteCount(payload) > 3993)
        {
            return new(false, "Web Push payload must be valid UTF-8 within the 3993-byte limit.");
        }

        try
        {
            using VapidAuthentication authentication = new(signingKey.PublicKey, signingKey.PrivateKey) { Subject = subject };
            PushServiceClient client = new(http) { AutoRetryAfter = false, DefaultTimeToLive = 86400 };
            PushSubscription deliverySubscription = new() { Endpoint = subscription.Endpoint };
            deliverySubscription.SetKey(PushEncryptionKeyName.P256DH, subscription.Keys.P256dh);
            deliverySubscription.SetKey(PushEncryptionKeyName.Auth, subscription.Keys.Auth);
            await client.RequestPushMessageDeliveryAsync(deliverySubscription, new(payload), authentication, cancellationToken);
            return new(true, null);
        }
        catch (PushServiceClientException exception)
        {
            int status = (int)exception.StatusCode;
            bool retryable = status == 429 || status is >= 500 and <= 599;
            return new(false, "Web Push service returned HTTP " + status.ToString(CultureInfo.InvariantCulture) + ".",
                status is 404 or 410, retryable, retryable ? PushRetryAfter.Read(exception.Headers?.RetryAfter) : null);
        }
        catch (Exception exception) when (exception is OperationCanceledException or HttpRequestException or IOException)
        {
            // The service may have accepted the POST before the connection was lost.
            return new(false, "Web Push acceptance was not confirmed.", Uncertain: true);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or CryptographicException or InvalidOperationException)
        {
            return new(false, "Web Push subscription or signing credentials are invalid.");
        }
    }
}
