using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WinAIMagic.Core.Support;

namespace WinAIMagic.Chat.Share;

/// <summary>The head of a request. The body is read apart, once the sender may be answered (ShareConnection.ReadBodyAsync).</summary>
public sealed class ShareRequest
{
    public required string Method { get; init; }
    /// <summary>The address as it was asked, with what follows the question mark.</summary>
    public required string Target { get; init; }
    /// <summary>The headers, their names in lower case.</summary>
    public required IReadOnlyDictionary<string, string> Headers { get; init; }
    /// <summary>HTTP/1.0 knows no chunks: an answer that streams then ends with the connection.</summary>
    public bool Old { get; init; }
    public byte[] Body { get; set; } = [];

    public string Path => Target.IndexOf('?') is >= 0 and var q ? Target[..q] : Target;

    public string? Header(string name) => Headers.GetValueOrDefault(name);

    /// <summary>The code from "Authorization: Bearer …" (as OpenAI clients send their key) or "X-Access-Code".</summary>
    public string? AccessCode =>
        Header("authorization") is { } a && a.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? a[7..].Trim() : Header("x-access-code");

    public IReadOnlyDictionary<string, string> Query
    {
        get
        {
            var o = new Dictionary<string, string>();
            if (Target.IndexOf('?') is not (>= 0 and var q)) return o;
            foreach (var part in Target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = part.Split('=', 2);
                o[Uri.UnescapeDataString(pair[0].Replace('+', ' '))] = pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : "";
            }
            return o;
        }
    }

    /// <summary>The body as a JSON object; an empty one when it is something else (or names something twice).</summary>
    public JsonObject Json
    {
        get
        {
            try { return JsonNode.Parse(Body, null, new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject ?? []; }
            catch (JsonException) { return []; }
        }
    }

    private static readonly SearchValues<char> TokenCharacters =
        SearchValues.Create("!#$%&'*+-.^_`|~0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz");
    private static bool IsToken(ReadOnlySpan<char> s) => s.Length > 0 && !s.ContainsAnyExcept(TokenCharacters);

    /// <summary>The first line and the headers, without the empty line; null when that is not HTTP/1.</summary>
    public static ShareRequest? Parse(ReadOnlySpan<byte> head)
    {
        var lines = Encoding.UTF8.GetString(head).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3 || !IsToken(first[0]) || !first[1].StartsWith('/') || first[2] is not ("HTTP/1.1" or "HTTP/1.0")) return null;
        var headers = new Dictionary<string, string>();
        foreach (var line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon < 0 || !IsToken(line.AsSpan(0, colon))) return null;
            var name = line[..colon].ToLowerInvariant();
            var value = line[(colon + 1)..].Trim();
            // two lengths that differ: nobody knows where the body ends
            if (name == "content-length" && headers.TryGetValue(name, out var before) && before != value) return null;
            if (name == "content-length" && !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _)) return null;
            headers[name] = headers.TryGetValue(name, out var old) && name != "content-length" ? old + ", " + value : value;
        }
        return new ShareRequest { Method = first[0], Target = first[1], Headers = headers, Old = first[2] == "HTTP/1.0" };
    }
}

/// <summary>One connection: one request and its answer, then it closes. Everything a stranger on the network can hold on to has a
/// limit: the size of the head and the body, and the time for each.</summary>
public sealed class ShareConnection : IDisposable
{
    public const int MaxHead = 64 << 10, MaxBody = 64 << 20;
    /// <summary>How long the head may take, how long a body may pause, how long it may take in all, and how long the other side may leave
    /// an answer unread.</summary>
    public static TimeSpan HeadTime { get; set; } = TimeSpan.FromSeconds(10);
    public static TimeSpan BodyPause { get; set; } = TimeSpan.FromSeconds(30);
    public static TimeSpan BodyTime { get; set; } = TimeSpan.FromMinutes(10);
    public static TimeSpan WriteTime { get; set; } = TimeSpan.FromSeconds(60);

    private readonly Socket socket;
    private readonly NetworkStream stream;
    private readonly CancellationTokenSource gone = new();
    private readonly byte[] buffer = new byte[16 << 10];
    private int from, to;   // what was read and not used yet
    private Task? watching;
    private bool chunked;

    public ShareConnection(Socket socket)
    {
        this.socket = socket;
        socket.NoDelay = true;
        stream = new NetworkStream(socket, ownsSocket: false);
        Client = Name(socket.RemoteEndPoint);
        Local = Name(socket.LocalEndPoint);
    }

    /// <summary>The address the request came from.</summary>
    public string Client { get; }
    /// <summary>This PC's own address it came in on: its Tailscale address, its address on the network, or the PC itself.</summary>
    public string Local { get; }
    public ShareRequest Request { get; private set; } = null!;
    /// <summary>The other side left before its answer was complete (WatchForLeaving).</summary>
    public CancellationToken Gone => gone.Token;
    /// <summary>It showed the right code or key: it no longer takes one of the places for strangers.</summary>
    public void Admit() => Admitted?.Invoke();
    internal Action? Admitted { get; set; }
    /// <summary>The first line of an answer is on its way.</summary>
    public bool Answered { get; private set; }

    private static string Name(EndPoint? end)
    {
        if (end is not IPEndPoint { Address: var a }) return "?";
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        return a.ToString() is var s && s.IndexOf('%') is > 0 and var zone ? s[..zone] : s;
    }

    // MARK: - reading

    private async ValueTask<bool> FillAsync(CancellationToken ct)
    {
        if (from == to) from = to = 0;
        else if (to == buffer.Length)
        {
            Buffer.BlockCopy(buffer, from, buffer, 0, to - from);
            to -= from;
            from = 0;
        }
        int n = await stream.ReadAsync(buffer.AsMemory(to), ct).ConfigureAwait(false);
        to += n;
        return n > 0;
    }

    /// <summary>Reads the head. 0 when there is a request, a status to answer with when it is not right, -1 when the other side said
    /// nothing or left.</summary>
    internal async Task<int> ReadHeadAsync()
    {
        using var limit = new CancellationTokenSource(HeadTime);
        var head = new MemoryStream();
        try
        {
            while (true)
            {
                if (!await FillAsync(limit.Token).ConfigureAwait(false)) return -1;
                int old = (int)head.Length;
                head.Write(buffer, from, to - from);
                int fresh = to - from;
                from = to;
                var all = head.GetBuffer().AsSpan(0, (int)head.Length);
                int start = Math.Max(0, old - 3), at = all[start..].IndexOf("\r\n\r\n"u8);
                if (at < 0)
                {
                    if (head.Length > MaxHead) return 431;
                    continue;
                }
                int end = start + at;
                if (end > MaxHead) return 431;
                from = to - (old + fresh - (end + 4));   // the start of the body
                if (ShareRequest.Parse(all[..end]) is not { } r) return 400;
                Request = r;
                return 0;
            }
        }
        catch (OperationCanceledException) { return head.Length == 0 ? -1 : 408; }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException) { return -1; }
    }

    /// <summary>Reads the body into the request. 0 when it is there, else the status to answer with; -1 when the other side left.</summary>
    public async Task<int> ReadBodyAsync(int max = MaxBody, TimeSpan? time = null)
    {
        var r = Request;
        using var limit = new CancellationTokenSource(time ?? BodyTime);
        try
        {
            var length = r.Header("content-length");
            if (r.Header("transfer-encoding") is { } coding)
            {
                if (length != null || r.Old || !coding.Equals("chunked", StringComparison.OrdinalIgnoreCase)) return 400;
                await ContinueAsync().ConfigureAwait(false);
                return await ReadChunksAsync(max, limit).ConfigureAwait(false);
            }
            if (length == null) return 0;
            if (!long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return 400;
            if (n > max) return 413;
            if (n == 0) return 0;
            await ContinueAsync().ConfigureAwait(false);
            // a length that is only claimed takes no memory yet
            var body = new MemoryStream((int)Math.Min(n, 1 << 20));
            if (!await TakeAsync(body, (int)n, limit).ConfigureAwait(false)) return -1;
            r.Body = body.ToArray();
            return 0;
        }
        catch (OperationCanceledException) { return 408; }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException) { return -1; }
    }

    /// <summary>curl and others wait for this before they send a larger body.</summary>
    private async Task ContinueAsync()
    {
        if (Request.Header("expect")?.Equals("100-continue", StringComparison.OrdinalIgnoreCase) == true)
            await WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray()).ConfigureAwait(false);
    }

    private async Task<bool> TakeAsync(MemoryStream into, int count, CancellationTokenSource whole)
    {
        while (count > 0)
        {
            if (from == to && !await PausedFillAsync(whole).ConfigureAwait(false)) return false;
            int n = Math.Min(count, to - from);
            into.Write(buffer, from, n);
            from += n;
            count -= n;
        }
        return true;
    }

    private async Task<bool> PausedFillAsync(CancellationTokenSource whole)
    {
        using var pause = CancellationTokenSource.CreateLinkedTokenSource(whole.Token);
        pause.CancelAfter(BodyPause);
        return await FillAsync(pause.Token).ConfigureAwait(false);
    }

    private async Task<int> ReadChunksAsync(int max, CancellationTokenSource whole)
    {
        var body = new MemoryStream();
        while (true)
        {
            var line = await LineAsync(whole).ConfigureAwait(false);
            if (line == null) return -1;
            var size = line.Split(';', 2)[0].Trim();
            if (size.Length is 0 or > 8 || !int.TryParse(size, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var n) || n < 0) return 400;
            if (n == 0) break;
            if (body.Length + n > max) return 413;
            if (!await TakeAsync(body, n, whole).ConfigureAwait(false)) return -1;
            if (await LineAsync(whole).ConfigureAwait(false) is not { } after) return -1;
            if (after.Length > 0) return 400;
        }
        for (int i = 0; ; i++)   // what may follow the last chunk
        {
            if (i > 32) return 400;
            if (await LineAsync(whole).ConfigureAwait(false) is not { } more) return -1;
            if (more.Length == 0) break;
        }
        Request.Body = body.ToArray();
        return 0;
    }

    /// <summary>One line, without its end; at most 1 KB.</summary>
    private async Task<string?> LineAsync(CancellationTokenSource whole)
    {
        var line = new StringBuilder();
        while (line.Length <= 1024)
        {
            if (from == to && !await PausedFillAsync(whole).ConfigureAwait(false)) return null;
            char c = (char)buffer[from++];
            if (c == '\n') return line.ToString().TrimEnd('\r');
            line.Append(c);
        }
        return null;
    }

    /// <summary>From here on the other side has nothing more to say: when it closes, Gone is cancelled, so the engine stops writing for
    /// somebody who left.</summary>
    public void WatchForLeaving() => watching ??= Task.Run(async () =>
    {
        try
        {
            var bin = new byte[1024];
            for (long read = 0; read < 1 << 20;)
            {
                int n = await stream.ReadAsync(bin, ending.Token).ConfigureAwait(false);
                if (n == 0) break;
                read += n;
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException) { }
        try { await gone.CancelAsync().ConfigureAwait(false); }
        catch (ObjectDisposedException) { }
    });
    private readonly CancellationTokenSource ending = new();

    // MARK: - answering

    public static readonly IReadOnlyDictionary<string, string> Cors = new Dictionary<string, string>
    {
        ["Access-Control-Allow-Origin"] = "*",
        ["Access-Control-Allow-Headers"] = "Authorization, Content-Type, X-Access-Code, X-Client, X-Owner",
        ["Access-Control-Allow-Methods"] = "GET, POST, DELETE, OPTIONS",
    };

    private static string Reason(int status) => status switch
    {
        200 => "OK", 204 => "No Content", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found",
        405 => "Method Not Allowed", 408 => "Request Timeout", 409 => "Conflict", 413 => "Content Too Large", 429 => "Too Many Requests",
        431 => "Request Header Fields Too Large", 500 => "Internal Server Error", 502 => "Bad Gateway", 503 => "Service Unavailable",
        _ => "Status",
    };

    private async Task WriteAsync(ReadOnlyMemory<byte> data)
    {
        while (data.Length > 0)
        {
            var part = data[..Math.Min(data.Length, 64 << 10)];
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(gone.Token);
            limit.CancelAfter(WriteTime);
            await stream.WriteAsync(part, limit.Token).ConfigureAwait(false);
            data = data[part.Length..];
        }
    }

    private Task HeadAsync(int status, IReadOnlyDictionary<string, string> headers)
    {
        Answered = true;
        var text = new StringBuilder($"HTTP/1.1 {status} {Reason(status)}\r\n");
        foreach (var (k, v) in headers) text.Append($"{k}: {v.ReplaceLineEndings(" ")}\r\n");
        text.Append("X-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n");
        return WriteAsync(Encoding.UTF8.GetBytes(text.ToString()));
    }

    public async Task SendAsync(int status, IReadOnlyDictionary<string, string>? headers = null, byte[]? body = null)
    {
        var h = new Dictionary<string, string>(headers ?? new Dictionary<string, string>());
        if (status != 204) h["Content-Length"] = (body?.Length ?? 0).ToString(CultureInfo.InvariantCulture);
        await HeadAsync(status, h).ConfigureAwait(false);
        if (body is { Length: > 0 } && Request?.Method != "HEAD") await WriteAsync(body).ConfigureAwait(false);
    }

    public Task JsonAsync(int status, JsonObject answer)
    {
        var h = new Dictionary<string, string>(Cors) { ["Content-Type"] = "application/json", ["Cache-Control"] = "no-store" };
        return SendAsync(status, h, JsonSerializer.SerializeToUtf8Bytes(answer, ChatJson.Options));
    }

    /// <summary>An error the way OpenAI's clients read it.</summary>
    public Task ErrorAsync(int status, string message, string? type = null)
    {
        var error = new JsonObject { ["message"] = message };
        if (type != null) error["type"] = type;
        return JsonAsync(status, new JsonObject { ["error"] = error });
    }

    /// <summary>An answer that comes in pieces: the head now, the pieces with ChunkAsync, the end with EndAsync.</summary>
    public Task StartAsync(int status, string contentType)
    {
        chunked = !Request.Old;
        var h = new Dictionary<string, string>(Cors) { ["Content-Type"] = contentType, ["Cache-Control"] = "no-cache" };
        if (chunked) h["Transfer-Encoding"] = "chunked";
        return HeadAsync(status, h);
    }

    public Task ChunkAsync(ReadOnlyMemory<byte> data)
    {
        if (data.Length == 0) return Task.CompletedTask;
        if (!chunked) return WriteAsync(data);
        var size = Encoding.ASCII.GetBytes(data.Length.ToString("x", CultureInfo.InvariantCulture) + "\r\n");
        var all = new byte[size.Length + data.Length + 2];
        size.CopyTo(all, 0);
        data.CopyTo(all.AsMemory(size.Length));
        "\r\n"u8.CopyTo(all.AsSpan(size.Length + data.Length));
        return WriteAsync(all);
    }

    public Task EndAsync() => chunked ? WriteAsync("0\r\n\r\n"u8.ToArray()) : Task.CompletedTask;

    /// <summary>Closes after the answer. What the other side still sends (a body nobody read) is taken in for a moment: closed on top of
    /// it, Windows resets the connection and the answer is lost.</summary>
    internal async Task FinishAsync()
    {
        try
        {
            if (gone.IsCancellationRequested) return;
            socket.Shutdown(SocketShutdown.Send);
            if (watching != null) { await Task.WhenAny(watching, Task.Delay(1500)).ConfigureAwait(false); return; }
            using var limit = new CancellationTokenSource(1500);
            for (long read = 0; read < 8 << 20;)
            {
                int n = await stream.ReadAsync(buffer, limit.Token).ConfigureAwait(false);
                if (n == 0) break;
                read += n;
            }
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
    }

    /// <summary>The server stops: whatever this connection waits for ends.</summary>
    internal void Abort()
    {
        try { gone.Cancel(); }
        catch (ObjectDisposedException) { }
        socket.Dispose();
    }

    public void Dispose()
    {
        ending.Cancel();
        stream.Dispose();
        socket.Dispose();
        gone.Dispose();
    }
}

/// <summary>Listens on a port of its own and hands each request to the server. A small HTTP/1.1 server on a plain socket: Windows'
/// own (HttpListener) wants an administrator to reserve the address first, and Kestrel would add the ASP.NET runtime (29 MB) to the
/// setup for a page and a dozen addresses.</summary>
public sealed class ShareListener : IDisposable
{
    public const int MaxConnections = 256, MaxPerAddress = 64;
    /// <summary>Of those, how many may be from senders that did not show the code or a key (yet): there is always room for who did.</summary>
    public const int MaxStrangers = 200, MaxStrangersPerAddress = 40;

    private readonly Socket socket;
    private readonly Func<ShareConnection, Task> handle;
    private readonly CancellationTokenSource stopping = new();
    private readonly ConcurrentDictionary<ShareConnection, byte> open = new();
    private readonly Dictionary<string, int> perAddress = [];
    private readonly Dictionary<ShareConnection, string> strangers = [];

    /// <summary>The port it listens on (the one asked for, or a free one for 0).</summary>
    public int Port { get; }

    /// <summary>Starts listening: on this PC only, or on every network it is on (IPv4 and IPv6). SocketException when the port is
    /// taken.</summary>
    public ShareListener(int port, bool loopback, Func<ShareConnection, Task> handle)
    {
        this.handle = handle;
        bool six = !loopback && Socket.OSSupportsIPv6;
        socket = new Socket(six ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            if (six) socket.DualMode = true;
            // no other program can take the same port on top of this one
            socket.ExclusiveAddressUse = true;
            socket.Bind(new IPEndPoint(loopback ? IPAddress.Loopback : six ? IPAddress.IPv6Any : IPAddress.Any, port));
            socket.Listen(128);
        }
        catch { socket.Dispose(); throw; }
        Port = ((IPEndPoint)socket.LocalEndPoint!).Port;
        _ = Task.Run(AcceptAsync);
    }

    private async Task AcceptAsync()
    {
        while (!stopping.IsCancellationRequested)
        {
            Socket client;
            try { client = await socket.AcceptAsync(stopping.Token).ConfigureAwait(false); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException)
            {
                // the other side left before it was let in, or Windows is short of something: not a reason to stop listening
                try { await Task.Delay(50, stopping.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                continue;
            }
            ShareConnection c;
            try { c = new ShareConnection(client); }
            catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException) { client.Dispose(); continue; }
            if (!Enter(c)) { c.Dispose(); continue; }
            _ = Task.Run(() => ServeAsync(c));
        }
    }

    private bool Enter(ShareConnection c)
    {
        lock (perAddress)
        {
            int here = perAddress.GetValueOrDefault(c.Client);
            if (open.Count >= MaxConnections || here >= MaxPerAddress || stopping.IsCancellationRequested) return false;
            if (strangers.Count >= MaxStrangers || strangers.Values.Count(x => x == c.Client) >= MaxStrangersPerAddress) return false;
            strangers[c] = c.Client;
            c.Admitted = () => { lock (perAddress) strangers.Remove(c); };
            perAddress[c.Client] = here + 1;
            open[c] = 0;
            return true;
        }
    }

    private void Leave(ShareConnection c)
    {
        lock (perAddress)
        {
            open.TryRemove(c, out _);
            strangers.Remove(c);
            if (perAddress.GetValueOrDefault(c.Client) is > 1 and var n) perAddress[c.Client] = n - 1;
            else perAddress.Remove(c.Client);
        }
    }

    private async Task ServeAsync(ShareConnection c)
    {
        try
        {
            int status = await c.ReadHeadAsync().ConfigureAwait(false);
            if (status == 0) await handle(c).ConfigureAwait(false);
            else if (status > 0) await c.SendAsync(status).ConfigureAwait(false);
            await c.FinishAsync().ConfigureAwait(false);
        }
        // the other side left, or the server stops
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
        catch (Exception e)
        {
            AppLog.Error("Delen", $"{c.Request?.Path}: {e.Message} ({e.GetType().Name})");
            try
            {
                if (!c.Answered) await c.SendAsync(500).ConfigureAwait(false);
                await c.FinishAsync().ConfigureAwait(false);
            }
            catch (Exception again) when (again is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
        }
        finally
        {
            Leave(c);
            c.Dispose();
        }
    }

    public void Dispose()
    {
        stopping.Cancel();
        socket.Dispose();
        foreach (var c in open.Keys) c.Abort();
    }
}
