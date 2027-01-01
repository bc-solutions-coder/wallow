using System.Net;
using System.Net.Sockets;

namespace Wallow.Notifications.Infrastructure.Services;

public static class WebPushTransport
{
    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        ActivityHeadersPropagator = null,
        UseProxy = false,
        UseCookies = false,
        ConnectCallback = ConnectAsync,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    };

    public static bool IsSafeEndpoint(string endpoint) =>
        endpoint is { Length: > 0 and <= 2048 }
        && endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        && !endpoint.StartsWith("https://@", StringComparison.OrdinalIgnoreCase)
        && !endpoint.Any(c => c <= ' ' || c >= 127 || c is '\\' or '#')
        && Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri) && uri.IsWellFormedOriginalString()
        // Registration ownership is indexed by the exact endpoint string.
        // Do not allow another spelling of the URI that HttpClient will post to.
        && uri.AbsoluteUri == endpoint && uri.Port == 443
        && (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6
            || (uri.HostNameType == UriHostNameType.Dns && uri.IdnHost.Contains('.', StringComparison.Ordinal)))
        && uri.IdnHost[^1] != '.'
        && !uri.IdnHost.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        && !uri.IdnHost.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Fragment)
        && (!IPAddress.TryParse(uri.IdnHost, out IPAddress? address) || IsPublicAddress(address));

    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        byte[] bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] is not (0 or 10 or 127)
                && bytes[0] < 224
                && !(bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
                && !(bytes[0] == 169 && bytes[1] == 254)
                && !(bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                && !(bytes[0] == 192 && (bytes[1] is 0 or 168 || (bytes[1] == 88 && bytes[2] == 99)))
                && !(bytes[0] == 198 && (bytes[1] is 18 or 19 || (bytes[1] == 51 && bytes[2] == 100)))
                && !(bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113);
        }

        // Restrict IPv6 to 2000::/3, then exclude the special-purpose ranges below.
        return address.AddressFamily == AddressFamily.InterNetworkV6
            && (bytes[0] & 0xe0) == 0x20
            && !(bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] <= 1)
            && !(bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8)
            && !(bytes[0] == 0x20 && bytes[1] == 0x02)
            && !(bytes[0] == 0x3f && bytes[1] == 0xff && (bytes[2] & 0xf0) == 0);
    }

    internal static bool HasOnlyPublicAddresses(IPAddress[] addresses) =>
        addresses.Length != 0 && addresses.All(IsPublicAddress);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The returned NetworkStream owns the socket; failed connections dispose it in the catch block.")]
    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        IPAddress[] addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
        // Validate all answers and pass those exact addresses to Socket. A
        // second lookup by host name would allow DNS rebinding.
        if (!HasOnlyPublicAddresses(addresses))
        {
            throw new HttpRequestException("Web Push endpoint must resolve exclusively to public addresses.");
        }

        Socket socket = new(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.NoDelay = true;
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
