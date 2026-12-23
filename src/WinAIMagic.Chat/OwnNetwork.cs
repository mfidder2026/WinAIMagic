using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using WinAIMagic.Core.Support;

namespace WinAIMagic.Chat;

/// <summary>An address on this PC or in its own network, asked for by somebody who may not go there.</summary>
public sealed class PrivateAddress() : Exception("That address is inside this PC's own network; it is not fetched.");

/// <summary>What belongs to this PC and the network it is on: the router, a NAS, a printer, the engine's own port. A conversation from
/// the shared chat page does not get there, not by a name that points there and not by a redirect.</summary>
public static class OwnNetwork
{
    /// <summary>Looks a name up; tests put their own names behind it.</summary>
    public static Func<string, CancellationToken, Task<IPAddress[]>> Lookup { get; set; } = (host, ct) => Dns.GetHostAddressesAsync(host, ct);

    /// <summary>Makes the connection with an address that was checked; tests play the internet here.</summary>
    internal static Func<IPAddress[], int, CancellationToken, Task<Stream>> Dial { get; set; } = ConnectAsync;

    private static readonly IPNetwork[] Ranges =
    [
        .. new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.168.0.0/16", "224.0.0.0/4", "240.0.0.0/4",
            "::/128", "::1/128", "fc00::/7", "fe80::/10", "fec0::/10", "ff00::/8",
        }.Select(s => IPNetwork.Parse(s)),
    ];

    private static (DateTime At, IPNetwork[] Links) known = (DateTime.MinValue, []);

    /// <summary>The networks this PC is on right now. With IPv6 (and at some companies with IPv4) those are ordinary internet
    /// addresses, that no list of ranges knows.</summary>
    private static IPNetwork[] Links()
    {
        if (DateTime.UtcNow - known.At < TimeSpan.FromSeconds(10)) return known.Links;
        var o = new List<IPNetwork>();
        try
        {
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
                foreach (var a in card.GetIPProperties().UnicastAddresses)
                {
                    int length = a.PrefixLength, whole = a.Address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
                    // a VPN may call half the internet its network: then only this PC's own address counts
                    if (length < whole / 4 || length > whole) length = whole;
                    var bytes = a.Address.GetAddressBytes();
                    for (int bit = length; bit < whole; bit++) bytes[bit / 8] &= (byte)~(0x80 >> (bit % 8));
                    o.Add(new IPNetwork(new IPAddress(bytes), length));
                }
        }
        catch (NetworkInformationException) { }
        known = (DateTime.UtcNow, [.. o]);
        return known.Links;
    }

    public static bool IsPrivate(IPAddress address)
    {
        var a = address;
        if (a.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = a.GetAddressBytes();
            // an IPv4 address in an IPv6 one: mapped, the old compatible form, through a translator (NAT64), and 6to4
            bool start = b.AsSpan(0, 10).IndexOfAnyExcept((byte)0) < 0;
            if ((start && ((b[10] == 0xFF && b[11] == 0xFF) || (b[10] == 0 && b[11] == 0 && b.AsSpan(12, 3).IndexOfAnyExcept((byte)0) >= 0)))
                || b.AsSpan(0, 12).SequenceEqual((ReadOnlySpan<byte>)[0, 0x64, 0xFF, 0x9B, 0, 0, 0, 0, 0, 0, 0, 0]))
                return IsPrivate(new IPAddress(b.AsSpan(12, 4)));
            if (b[0] == 0x20 && b[1] == 0x02 && IsPrivate(new IPAddress(b.AsSpan(2, 4)))) return true;
            a = new IPAddress(b);   // without its zone
        }
        return Ranges.Any(r => r.Contains(a)) || Links().Any(r => r.Contains(a));
    }

    private static string Plain(string host) => host.Trim('[', ']').TrimEnd('.').ToLowerInvariant();

    /// <summary>Known from the name alone, without looking it up.</summary>
    public static bool IsOwnName(string host)
    {
        var h = Plain(host);
        return h.Length == 0 || h == "localhost" || h.EndsWith(".localhost", StringComparison.Ordinal) || h.EndsWith(".local", StringComparison.Ordinal)
            || (IPAddress.TryParse(h, out var a) && IsPrivate(a));
    }

    private static async Task<IPAddress[]> AddressesAsync(string host, CancellationToken ct)
    {
        var h = Plain(host);
        if (IPAddress.TryParse(h, out var literal)) return [literal];
        try { return await Lookup(h, ct).ConfigureAwait(false); }
        catch (Exception e) when (e is SocketException or ArgumentException) { return []; }
    }

    /// <summary>The address, or one of the addresses its name points to, is this PC's or in its own network. A name that does not exist
    /// is not.</summary>
    public static async Task<bool> IsPrivateAsync(Uri url, CancellationToken ct = default) =>
        IsOwnName(url.Host) || (await AddressesAsync(url.Host, ct).ConfigureAwait(false)).Any(IsPrivate);

    /// <summary>Where a guest may connect to: the addresses of an internet name. PrivateAddress when one of them is not on the
    /// internet, HttpRequestException when the name is unknown (then nobody can tell where it leads).</summary>
    public static async Task<IPAddress[]> PublicAsync(string host, CancellationToken ct)
    {
        if (IsOwnName(host)) throw new PrivateAddress();
        var all = await AddressesAsync(host, ct).ConfigureAwait(false);
        if (all.Length == 0) throw new HttpRequestException($"{host} is not known");
        return all.Any(IsPrivate) ? throw new PrivateAddress() : all;
    }

    /// <summary>Connects to the very addresses that were checked: a name that points somewhere else a moment later changes nothing.</summary>
    public static async Task<Stream> ConnectPublicAsync(string host, int port, CancellationToken ct)
    {
        var all = await PublicAsync(host, ct).ConfigureAwait(false);
        return await Dial(all, port, ct).ConfigureAwait(false);
    }

    internal static async Task<Stream> ConnectAsync(IPAddress[] all, int port, CancellationToken ct)
    {
        Exception? last = null;
        foreach (var a in all)
        {
            var socket = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                await socket.ConnectAsync(new IPEndPoint(a, port), limit.Token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException)
            {
                socket.Dispose();
                ct.ThrowIfCancellationRequested();
                last = e;
            }
        }
        throw new HttpRequestException($"no connection with port {port}", last);
    }

    /// <summary>The proxy Windows is set to for this address (at some companies), or null.</summary>
    internal static Uri? ProxyFor(Uri url)
    {
        var proxy = HttpClient.DefaultProxy;
        return proxy.IsBypassed(url) || proxy.GetProxy(url) is not { } p || p == url || p.Scheme != "http" ? null : p;
    }
}

/// <summary>The only way out for the browser window of the shared chat page: a small proxy on this PC, that looks every name up itself and
/// connects only to addresses on the internet. The browser's own events do not see everything (a redirect inside a page, a socket, a name
/// that changes its address); what goes through here does not depend on them.</summary>
public sealed class GuestRelay : IDisposable
{
    private const int MaxHead = 64 << 10;
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stopping = new();

    public int Port { get; }

    public GuestRelay()
    {
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptAsync);
    }

    /// <summary>How the browser is started, so that nothing goes around the relay: also not what is meant for this PC itself, and no
    /// direct UDP (video calls, QUIC).</summary>
    public string BrowserArguments =>
        $"--proxy-server=http://127.0.0.1:{Port} --proxy-bypass-list=<-loopback> --disable-quic --force-webrtc-ip-handling-policy=disable_non_proxied_udp";

    private async Task AcceptAsync()
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(stopping.Token).ConfigureAwait(false);
                _ = Task.Run(() => ServeAsync(client));
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { await Task.Delay(50).ConfigureAwait(false); }
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            client.NoDelay = true;
            var browser = client.GetStream();
            var (head, rest) = await HeadAsync(browser).ConfigureAwait(false);
            if (head == null) return;
            var lines = head.Split("\r\n");
            var first = lines[0].Split(' ');
            bool tunnel = first[0] == "CONNECT";
            if (first.Length != 3 || !Uri.TryCreate(tunnel ? "https://" + first[1] : first[1], UriKind.Absolute, out var url) || !(url.Scheme == "http" || tunnel))
            {
                await SayAsync(browser, "400 Bad Request", "This address cannot be opened.").ConfigureAwait(false);
                return;
            }
            Stream server;
            bool onward = false;
            try
            {
                if (OwnNetwork.ProxyFor(url) is { } proxy)
                {
                    await OwnNetwork.PublicAsync(url.Host, stopping.Token).ConfigureAwait(false);
                    server = await OwnNetwork.ConnectAsync(await Dns.GetHostAddressesAsync(proxy.Host, stopping.Token).ConfigureAwait(false), proxy.Port, stopping.Token).ConfigureAwait(false);
                    onward = true;
                }
                else server = await OwnNetwork.ConnectPublicAsync(url.Host, url.Port, stopping.Token).ConfigureAwait(false);
            }
            catch (PrivateAddress)
            {
                AppLog.Info("Delen", $"browser van een collega: {url.Host} ligt in het eigen netwerk, niet geopend");
                await SayAsync(browser, "403 Forbidden", "This address is inside the network of the PC's owner; it is not open to a conversation from the shared chat page.").ConfigureAwait(false);
                return;
            }
            catch (Exception e) when (e is HttpRequestException or SocketException)
            {
                await SayAsync(browser, "502 Bad Gateway", "This address does not answer.").ConfigureAwait(false);
                return;
            }
            await using (server.ConfigureAwait(false))
            {
                if (tunnel && !onward) await browser.WriteAsync("HTTP/1.1 200 Connection established\r\n\r\n"u8.ToArray(), stopping.Token).ConfigureAwait(false);
                else
                {
                    // one request for each connection: the next one may be for another address, and is looked at again
                    var keep = tunnel ? lines[1..] : lines[1..].Where(l => !l.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase) && !l.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase)).Append("Connection: close");
                    var target = onward ? first[1] : url.PathAndQuery;
                    await server.WriteAsync(Encoding.Latin1.GetBytes($"{first[0]} {target} HTTP/1.1\r\n{string.Join("\r\n", keep)}\r\n\r\n"), stopping.Token).ConfigureAwait(false);
                }
                if (rest.Length > 0) await server.WriteAsync(rest, stopping.Token).ConfigureAwait(false);
                using var over = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                var up = browser.CopyToAsync(server, over.Token);
                var down = server.CopyToAsync(browser, over.Token);
                // the browser has nothing more to say: the answer may still come, but not for ever
                if (await Task.WhenAny(up, down).ConfigureAwait(false) == up) await Task.WhenAny(down, Task.Delay(TimeSpan.FromSeconds(30), over.Token)).ConfigureAwait(false);
                await over.CancelAsync().ConfigureAwait(false);
                try { await Task.WhenAll(up, down).ConfigureAwait(false); }
                catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
            }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception e) { AppLog.Error("Delen", $"browser van een collega: {e.Message} ({e.GetType().Name})"); }
    }

    private async Task<(string? Head, byte[] More)> HeadAsync(Stream browser)
    {
        var all = new byte[MaxHead];
        int n = 0;
        while (n < all.Length)
        {
            int got = await browser.ReadAsync(all.AsMemory(n), stopping.Token).ConfigureAwait(false);
            if (got == 0) break;
            n += got;
            int end = all.AsSpan(0, n).IndexOf("\r\n\r\n"u8);
            if (end >= 0) return (Encoding.Latin1.GetString(all, 0, end), all[(end + 4)..n]);
        }
        return (null, []);
    }

    private async Task SayAsync(Stream browser, string status, string text)
    {
        var body = Encoding.UTF8.GetBytes($"<!doctype html><title>{status}</title><p>{text}</p>");
        await browser.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), stopping.Token).ConfigureAwait(false);
        await browser.WriteAsync(body, stopping.Token).ConfigureAwait(false);
    }

    public void Dispose()
    {
        stopping.Cancel();
        listener.Stop();
    }
}
