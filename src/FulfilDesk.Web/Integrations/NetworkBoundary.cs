using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using FulfilDesk.Web.Domain;

namespace FulfilDesk.Web.Integrations;

public static class NetworkBoundary
{
    public static Uri BaseUrl(string value)
    {
        if (!Regex.IsMatch(value, @"\Ahttps?://(?:127\.0\.0\.1|localhost|\[::1\])(?::[0-9]{1,5})?/?\z", RegexOptions.CultureInvariant) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.Host is not ("localhost" or "127.0.0.1" or "[::1]" or "::1") || uri.Port is < 1 or > 65535 ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/" ||
            value.Any(char.IsWhiteSpace) || value.Contains('\\'))
            throw new DeskException("Only http/https at literal 127.0.0.1, ::1 or localhost with no credentials, path, query or fragment is allowed.");
        return new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
    }

    public static void RequireLoopback(IEnumerable<IPAddress> addresses)
    {
        var values = addresses.ToArray();
        if (values.Length == 0 || values.Any(x => !IPAddress.IsLoopback(x)))
            throw new HttpRequestException("Source resolved outside loopback.");
    }

    public static SocketsHttpHandler Handler() => new()
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.None,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        ConnectCallback = async (context, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            RequireLoopback(addresses);
            Exception? failure = null;
            foreach (var address in addresses)
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (Exception ex) when (ex is SocketException or OperationCanceledException)
                { socket.Dispose(); failure = ex; }
            }
            throw new HttpRequestException("Loopback source unavailable.", failure);
        }
    };
}
