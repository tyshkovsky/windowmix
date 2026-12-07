using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace WindowMix;

internal static class ArtworkDownload
{
    private const int MaxBytes = 4 * 1024 * 1024;
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = ConnectToPublicAddress
    });

    internal static async Task<byte[]> LoadBytesAsync(string address, CancellationToken token)
    {
        const string dataPrefix = "data:image/png;base64,";
        if (address.StartsWith(dataPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (address.Length > MaxBytes * 1.4) throw new InvalidDataException();
            var data = Convert.FromBase64String(address[dataPrefix.Length..]);
            if (data.Length > MaxBytes) throw new InvalidDataException();
            return data;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var uri = new Uri(address, UriKind.Absolute);
        for (var redirects = 0; redirects < 4; redirects++)
        {
            if (uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 || uri.IsLoopback || uri.Host.Length == 0)
                throw new InvalidDataException("Artwork requires a public HTTPS address.");

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd("image/png,image/jpeg,image/gif;q=0.8");
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                continue;
            }

            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException();
            using var input = await response.Content.ReadAsStreamAsync(deadline.Token);
            using var output = new MemoryStream();
            var buffer = new byte[32768];
            int count;
            while ((count = await input.ReadAsync(buffer, deadline.Token)) > 0)
            {
                if (output.Length + count > MaxBytes) throw new InvalidDataException();
                output.Write(buffer, 0, count);
            }
            return output.ToArray();
        }
        throw new InvalidDataException("Too many artwork redirects.");
    }

    private static async ValueTask<Stream> ConnectToPublicAddress(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, token);
        if (addresses.Length == 0 || addresses.Any(address => !IsPublicAddress(address)))
            throw new InvalidDataException("Artwork requires a public HTTPS address.");

        SocketException? lastError = null;
        foreach (var address in addresses)
        {
            token.ThrowIfCancellationRequested();
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                // Connect to the checked address itself. HttpClient still validates TLS against the host name.
                await socket.ConnectAsync(address, endpoint.Port, token);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException error)
            {
                socket.Dispose();
                lastError = error;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        throw new IOException("Could not connect to the artwork host.", lastError);
    }

    internal static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            // Accept global unicast and exclude special-purpose ranges inside it.
            if (address.ScopeId != 0 || (bytes[0] & 0xE0) != 0x20) return false;
            return !(bytes[0] == 0x20 && bytes[1] == 0x01 &&
                    (bytes[2] <= 0x01 || (bytes[2] == 0x0D && bytes[3] == 0xB8)) ||
                bytes[0] == 0x20 && bytes[1] == 0x02 ||
                bytes[0] == 0x3F && bytes[1] == 0xFF && (bytes[2] & 0xF0) == 0);
        }

        return !(bytes[0] is 0 or 10 or 127 or >= 224 ||
            bytes[0] == 100 && bytes[1] is >= 64 and <= 127 ||
            bytes[0] == 169 && bytes[1] == 254 ||
            bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
            bytes[0] == 192 && (bytes[1] == 0 && bytes[2] is 0 or 2 ||
                bytes[1] == 88 && bytes[2] == 99 || bytes[1] == 168) ||
            bytes[0] == 198 && (bytes[1] is 18 or 19 || bytes[1] == 51 && bytes[2] == 100) ||
            bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113);
    }
}
