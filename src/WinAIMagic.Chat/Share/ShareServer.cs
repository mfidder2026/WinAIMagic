using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat.Share;

/// <summary>The chat model as the page names it.</summary>
public sealed record ShareModel(string Id, string Name, bool Vision);

/// <summary>Shares the model on the local network (Instellingen → Delen): a chat page for colleagues at http://&lt;pc&gt;:8090 and an
/// OpenAI-compatible /v1 for VS Code and other programs. The engine itself keeps listening on this PC only; requests from the network
/// come through here, with the access code, and take their turn with the app's own conversations.
///
/// Connections are handled on the thread pool. Everything that touches a conversation, the chat client or the settings goes to the
/// owner's thread (the UI thread), and only for a request that showed the right code or key: a stranger on the network never gives that
/// thread any work.</summary>
public sealed partial class ShareServer : IDisposable
{
    /// <summary>The network's turn in the engine, the same for every program (one slot, saved like a conversation).</summary>
    public static readonly Guid NetworkOwner = new("5EA2E000-0000-4000-8000-00000000D31E");

    /// <summary>What may be asked of the engine, and whether it writes (and so waits its turn).</summary>
    public static readonly IReadOnlyDictionary<string, bool> Routes = new Dictionary<string, bool>
    {
        ["/v1/chat/completions"] = true, ["/v1/completions"] = true, ["/v1/embeddings"] = true, ["/v1/models"] = false,
    };

    private readonly ChatClient chat;
    private readonly ConversationStore store;
    private readonly Func<Uri> engineUrl;
    private readonly Func<bool> engineRunning;
    private readonly Func<Task<bool>> ensureModel;
    private readonly Func<ShareModel?> model;
    private readonly HttpClient http;
    private readonly object sync = new();
    private ShareListener? listener;
    private CancellationTokenSource running = new();
    private int askedPort, requests, proxied;
    private Options now = new();

    /// <summary>The share settings as the requests see them: they come in on other threads than the one that changes the settings.</summary>
    private sealed record Options(bool Enabled = false, string Code = "", bool Phone = false, bool PhoneLan = false, string Name = "", IReadOnlyList<string>? SharedFolders = null)
    {
        public IReadOnlyList<string> Folders => SharedFolders ?? [];
    }

    public ShareServer(ChatClient chat, ConversationStore store, Func<Uri> engineUrl, Func<bool> engineRunning, Func<Task<bool>> ensureModel,
                       Func<ShareModel?> model, HttpClient? http = null)
    {
        (this.chat, this.store, this.engineUrl, this.engineRunning, this.ensureModel, this.model) = (chat, store, engineUrl, engineRunning, ensureModel, model);
        this.http = http ?? new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = ChatClient.RequestTimeout };
        Devices = OwnerDevice.Load(Settings.Shared.ShareDevices);
        Activity.OnGone = PhonesGone;
        Activity.Changed += () => Changed?.Invoke();
    }

    /// <summary>The thread the conversations live on (the UI thread); null: the caller's.</summary>
    public SynchronizationContext? Owner { get; set; }
    /// <summary>Listens on this PC only: tests, and a copy of the app with test data. Then Windows has nothing to ask about its
    /// firewall.</summary>
    public bool LoopbackOnly { get; set; }
    /// <summary>What the phone writes to the Studio's director or one of its agents goes to it as that role; false: it was not sent. Null: a
    /// question like any other.</summary>
    public Func<string, IReadOnlyList<Attachment>, Conversation, Task<bool>>? SendToTeam { get; set; }

    /// <summary>It listens.</summary>
    public bool Running { get { lock (sync) return listener != null; } }
    /// <summary>The port it listens on; 0 when it does not.</summary>
    public int Port { get { lock (sync) return listener?.Port ?? 0; } }
    /// <summary>Why it does not listen while it should.</summary>
    public string? Problem { get; private set; }
    /// <summary>Requests with the right code or key since it started.</summary>
    public int Requests => Volatile.Read(ref requests);
    /// <summary>A program on the network has the engine at work now.</summary>
    public bool Busy => Volatile.Read(ref proxied) > 0;
    /// <summary>Who is connected right now: phones, colleagues and programs.</summary>
    public ShareActivity Activity { get; } = new();

    /// <summary>The state, the paired phones or who is connected changed. On any thread.</summary>
    public event Action? Changed;

    /// <summary>Takes over the settings, and starts or stops the server as they say: for colleagues, for the owner's phone, or both.
    /// On the owner's thread, after every change of a share setting.</summary>
    public void Apply()
    {
        var s = Settings.Shared;
        if (s.ShareEnabled && s.ShareCode.Length == 0) s.ShareCode = NewCode();
        now = new Options(s.ShareEnabled, s.ShareCode, s.SharePhone, s.SharePhoneLan, s.ShareName.Trim(), SharedFolders(s.ShareFolders));
        int wanted = s.ShareEnabled || s.SharePhone ? s.SharePort : 0;
        lock (sync) if (wanted == askedPort && (listener != null) == (wanted != 0)) return;
        Stop();
        if (wanted == 0) return;
        askedPort = wanted;
        try
        {
            if (wanted is < 1 or > 65535) throw new SocketException((int)SocketError.AddressNotAvailable);
            if (wanted == s.Port) Problem = L($"Poort {wanted} is van de engine zelf. Kies hier een andere.");
            else
            {
                var l = new ShareListener(wanted, LoopbackOnly, HandleAsync);
                lock (sync) listener = l;
                AppLog.Info("Delen", $"aan op poort {wanted}");
            }
        }
        catch (SocketException e)
        {
            Problem = e.SocketErrorCode switch
            {
                SocketError.AddressAlreadyInUse => L($"Poort {wanted} is niet vrij: een ander programma gebruikt hem. Kies een andere."),
                // a range that Hyper-V or WSL took
                SocketError.AccessDenied => L($"Poort {wanted} is niet vrij: Windows houdt hem bezet. Kies een andere."),
                _ => L($"Poort {wanted} is niet vrij: {e.Message}"),
            };
        }
        if (Problem is { } problem) AppLog.Error("Delen", problem);
        Changed?.Invoke();
    }

    public void Stop()
    {
        ShareListener? l;
        CancellationTokenSource before;
        lock (sync)
        {
            l = listener;
            listener = null;
            askedPort = 0;
            before = running;
            running = new CancellationTokenSource();
        }
        Problem = null;
        before.Cancel();
        if (l != null)
        {
            l.Dispose();
            AppLog.Info("Delen", "uit");
        }
        Activity.Clear();
        Changed?.Invoke();
    }

    public void Dispose() => Stop();

    // MARK: - the access code

    private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    /// <summary>12 letters and digits that cannot be mixed up (no 0/O, 1/I/L), in groups of four.</summary>
    public static string NewCode()
    {
        var c = RandomNumberGenerator.GetString(CodeAlphabet, 12);
        return $"{c[..4]}-{c[4..8]}-{c[8..]}";
    }

    /// <summary>In constant time: how long it takes says nothing about how much of a guess was right.</summary>
    public static bool CodeMatches(string? given, string code) =>
        given != null && code.Length > 0
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given.Trim().ToUpperInvariant()), Encoding.UTF8.GetBytes(code.ToUpperInvariant()));

    public const int MaxFailures = 10;
    public static readonly TimeSpan FailureTime = TimeSpan.FromMinutes(10);
    private readonly Dictionary<string, List<DateTimeOffset>> failures = [];

    /// <summary>Ten wrong codes in ten minutes close the door to that address for ten minutes, also for the right code.</summary>
    internal bool Blocked(string client, DateTimeOffset? at = null)
    {
        var from = (at ?? DateTimeOffset.UtcNow) - FailureTime;
        lock (failures)
        {
            if (!failures.TryGetValue(client, out var list)) return false;
            list.RemoveAll(t => t <= from);
            if (list.Count == 0) failures.Remove(client);
            return list.Count >= MaxFailures;
        }
    }

    internal void Failed(string client, DateTimeOffset? at = null)
    {
        var time = at ?? DateTimeOffset.UtcNow;
        lock (failures)
        {
            // many addresses trying a code each: the old ones are let go
            if (failures.Count > 1000)
                foreach (var (old, times) in failures.ToList())
                    if (times[^1] <= time - FailureTime) failures.Remove(old);
            if (!failures.TryGetValue(client, out var list)) failures[client] = list = [];
            list.Add(time);
        }
        AppLog.Error("Delen", $"verkeerde toegangscode van {client}");
    }

    // MARK: - requests

    /// <summary>Does the work on the owner's thread and waits for it.</summary>
    private Task<T> OnOwner<T>(Func<T> work)
    {
        if (Owner is not { } owner) return Task.FromResult(work());
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.Post(_ =>
        {
            try { done.SetResult(work()); }
            catch (Exception e) { done.SetException(e); }
        }, null);
        return done.Task.WaitAsync(running.Token);
    }

    private async Task<bool> EnsureModelAsync(CancellationToken ct) =>
        await (await OnOwner(ensureModel).ConfigureAwait(false)).WaitAsync(ct).ConfigureAwait(false);

    internal static string PcName => Environment.MachineName;

    private async Task HandleAsync(ShareConnection c)
    {
        var r = c.Request;
        var path = r.Path;
        var options = now;
        if (r.Method == "OPTIONS") { await c.SendAsync(204, ShareConnection.Cors).ConfigureAwait(false); return; }
        bool get = r.Method is "GET" or "HEAD";
        // the page, its name and its logo show before the code is given
        if (get && path is "/" or "/index.html") { await c.SendAsync(200, PageHeaders.Value, Page.Value).ConfigureAwait(false); return; }
        if (path == "/favicon.ico") { await c.SendAsync(404).ConfigureAwait(false); return; }
        if (get && path == "/api/brand") { await c.JsonAsync(200, Brand(options.Name)).ConfigureAwait(false); return; }
        if (get && path == "/logo")
        {
            if (LogoFile is { } logo && await ReadLogoAsync(logo).ConfigureAwait(false) is { } picture)
                await c.SendAsync(200, new Dictionary<string, string>
                {
                    ["Content-Type"] = Mime(logo), ["Cache-Control"] = "max-age=86400", ["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'",
                }, picture).ConfigureAwait(false);
            else await c.SendAsync(404).ConfigureAwait(false);
            return;
        }

        // the owner's own phone, over Tailscale: its own key, and all the owner's conversations
        if (path.StartsWith("/api/owner/", StringComparison.Ordinal) || r.Header("x-owner") != null)
        {
            await OwnerRequestAsync(c, options).ConfigureAwait(false);
            return;
        }
        if (!options.Enabled) { await c.ErrorAsync(404, L("Delen met collega's staat uit op deze pc."), "share_off").ConfigureAwait(false); return; }

        // everything else needs the code
        if (Blocked(c.Client)) { await c.ErrorAsync(429, L("Te vaak een verkeerde code. Probeer het over 10 minuten opnieuw.")).ConfigureAwait(false); return; }
        if (!CodeMatches(r.AccessCode, options.Code))
        {
            Failed(c.Client);
            await c.ErrorAsync(401, L("Toegangscode ontbreekt of klopt niet."), "invalid_api_key").ConfigureAwait(false);
            return;
        }
        c.Admit();
        if (!await ReadBody(c).ConfigureAwait(false)) return;
        Interlocked.Increment(ref requests);
        // the chat page says which browser it is; a program (VS Code) is known by its address
        if (r.Header("x-client") is { Length: > 0 and <= 64 } page) Activity.Saw("page:" + page, c.Client, PeerKind.Colleague);
        else Activity.Saw("api:" + c.Client, c.Client, PeerKind.Program);

        if (path == "/api/info") await c.JsonAsync(200, await InfoAsync().ConfigureAwait(false)).ConfigureAwait(false);
        else if (IsWebApi(path)) await WebApiAsync(c, options.Folders, owner: false, () => now is { Enabled: true } o && CodeMatches(r.AccessCode, o.Code)).ConfigureAwait(false);
        else if (Routes.TryGetValue(path, out bool writes)) await ProxyAsync(c, writes).ConfigureAwait(false);
        else await c.ErrorAsync(404, L($"Onbekend adres: {path}")).ConfigureAwait(false);
    }

    /// <summary>The body, for a sender that may be answered; false when it was not right and the answer has gone out.</summary>
    private static async Task<bool> ReadBody(ShareConnection c, int max = ShareConnection.MaxBody, TimeSpan? time = null)
    {
        int status = await c.ReadBodyAsync(max, time).ConfigureAwait(false);
        if (status > 0) await c.ErrorAsync(status, status == 413 ? L("Dit is te groot.") : L("Dit verzoek is niet compleet.")).ConfigureAwait(false);
        return status == 0;
    }

    private Task<JsonObject> InfoAsync() => OnOwner(() => new JsonObject
    {
        ["name"] = PcName, ["model"] = model()?.Name ?? "", ["modelID"] = model()?.Id ?? "", ["running"] = engineRunning(),
        ["vision"] = model()?.Vision == true, ["version"] = Paths.AppVersion,
    });

    // MARK: - /v1

    private async Task ProxyAsync(ShareConnection c, bool writes)
    {
        var r = c.Request;
        if (r.Method != (writes ? "POST" : "GET")) { await c.ErrorAsync(405, L("Onbekend verzoek.")).ConfigureAwait(false); return; }
        // the engine fetches a picture by its address itself, from this PC (the second one also from an address in the own network)
        if (writes && !BringsItsOwnPictures(r.Body))
        {
            await c.ErrorAsync(400, L("Stuur een afbeelding, video of geluid mee in het verzoek zelf (data:…;base64), niet als adres: de pc haalt niets op voor een ander."), "invalid_request_error").ConfigureAwait(false);
            return;
        }
        var began = System.Diagnostics.Stopwatch.StartNew();
        c.WatchForLeaving();
        Interlocked.Increment(ref proxied);
        ModelGate? gate = null;
        var turn = Guid.NewGuid();
        try
        {
            if (writes || !await OnOwner(engineRunning).ConfigureAwait(false))
            {
                if (!await EnsureModelAsync(c.Gone).ConfigureAwait(false))
                {
                    await c.ErrorAsync(503, L("Het model kan nu niet laden op de pc (wordt er een afbeelding gemaakt, of is er geen model gekozen?).")).ConfigureAwait(false);
                    return;
                }
            }
            var (url, key) = await OnOwner(() => (engineUrl(), Settings.Shared.ApiKey)).ConfigureAwait(false);
            using var ask = new HttpRequestMessage(new HttpMethod(r.Method), new Uri(url, r.Path));
            if (writes)
            {
                ask.Content = new ByteArrayContent(r.Body);
                ask.Content.Headers.TryAddWithoutValidation("Content-Type", r.Header("content-type") ?? "application/json");
            }
            // the engine's own key, never the access code
            if (key.Length > 0) ask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            if (writes)
            {
                var line = chat.Gate(url);
                if (!await line.AcquireAsync(turn, c.Gone).ConfigureAwait(false)) return;
                gate = line;
                // what the engine read of another conversation goes to the SSD first, and the programs' own comes back
                if (SlotKeeper.At(url) is { } slots) await slots.EnterAsync(NetworkOwner).ConfigureAwait(false);
            }
            int status = await ForwardAsync(ask, c).ConfigureAwait(false);
            var what = $"{c.Client} {r.Path}";
            if (status is 0 or 200) AppLog.Info("Delen", $"{what}{(status == 0 ? ": weggegaan na" : "")} {began.Elapsed.TotalSeconds:0.0} s");
            else AppLog.Error("Delen", $"{what}: status {status} na {began.Elapsed.TotalSeconds:0.0} s");
        }
        finally
        {
            gate?.Release(turn);
            Interlocked.Decrement(ref proxied);
        }
    }

    /// <summary>No picture, video or sound that is named by an address (http, file): all are in the request itself. False also for what is
    /// no JSON.</summary>
    internal static bool BringsItsOwnPictures(byte[] body)
    {
        try
        {
            var reader = new Utf8JsonReader(body, new JsonReaderOptions { MaxDepth = 1000 });
            string? name = null;
            int inside = -1;   // the depth of the image_url (or the like) being read
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        name = reader.GetString();
                        continue;
                    case JsonTokenType.StartObject or JsonTokenType.StartArray:
                        if (inside < 0 && IsMedia(name)) inside = reader.CurrentDepth;
                        break;
                    case JsonTokenType.EndObject or JsonTokenType.EndArray:
                        if (inside == reader.CurrentDepth) inside = -1;
                        break;
                    case JsonTokenType.String when IsMedia(name) || (inside >= 0 && name is ("url" or "data")):
                        var s = reader.GetString()!.TrimStart();
                        if (s.StartsWith("http", StringComparison.OrdinalIgnoreCase) || s.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return false;
                        break;
                }
                name = null;
            }
            return true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return false; }
    }

    private static bool IsMedia(string? name) => name is "image_url" or "video_url" or "audio_url" or "input_image" or "input_video" or "input_audio";

    /// <summary>Sends the engine's answer on as it comes (an answer streams word by word); a client that goes away stops the engine. The
    /// status, or 0 when the client left.</summary>
    internal async Task<int> ForwardAsync(HttpRequestMessage ask, ShareConnection c)
    {
        try
        {
            using var answer = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, c.Gone).ConfigureAwait(false);
            await using var body = await answer.Content.ReadAsStreamAsync(c.Gone).ConfigureAwait(false);
            await c.StartAsync((int)answer.StatusCode, answer.Content.Headers.ContentType?.ToString() ?? "application/json").ConfigureAwait(false);
            var buffer = new byte[16 << 10];
            int n;
            while ((n = await body.ReadAsync(buffer, c.Gone).ConfigureAwait(false)) > 0) await c.ChunkAsync(buffer.AsMemory(0, n)).ConfigureAwait(false);
            await c.EndAsync().ConfigureAwait(false);
            return (int)answer.StatusCode;
        }
        catch (Exception) when (c.Gone.IsCancellationRequested) { return 0; }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
        {
            // halfway through an answer the connection just ends: a last piece would make it look whole
            if (!c.Answered) await c.ErrorAsync(502, L($"De engine antwoordde niet: {e.Message}")).ConfigureAwait(false);
            return 502;
        }
    }

    // MARK: - the page, its name and its logo

    private static readonly Lazy<byte[]> Page = new(() => Encoding.UTF8.GetBytes(BundledTexts.Under("web").First(t => t.Path == "index.html").Text));

    /// <summary>The page runs its own script and no other, talks to this PC only, and does not load inside another page: what a model
    /// writes (or copies from a website) into an answer cannot become a script, nor send something out in the address of a picture.</summary>
    private static readonly Lazy<IReadOnlyDictionary<string, string>> PageHeaders = new(() =>
    {
        var text = Encoding.UTF8.GetString(Page.Value);
        int start = text.IndexOf("<script>", StringComparison.Ordinal) + "<script>".Length, end = text.IndexOf("</script>", start, StringComparison.Ordinal);
        var hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text[start..end].Replace("\r\n", "\n"))));
        return new Dictionary<string, string>
        {
            ["Content-Type"] = "text/html; charset=utf-8", ["Cache-Control"] = "no-cache", ["Referrer-Policy"] = "no-referrer", ["X-Frame-Options"] = "DENY",
            ["Content-Security-Policy"] = $"default-src 'none'; script-src 'sha256-{hash}'; style-src 'unsafe-inline'; img-src 'self' data: blob:; "
                + "connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'",
        };
    });

    private static readonly string[] LogoTypes = [".png", ".jpg", ".svg", ".webp", ".gif"];
    public const int MaxLogo = 2_000_000;
    private static string LogoPath(string type) => Path.Combine(Paths.AppData, "share-logo" + type);

    /// <summary>The chosen logo, kept in the data folder as share-logo.&lt;type&gt;.</summary>
    public static string? LogoFile => LogoTypes.Select(LogoPath).FirstOrDefault(File.Exists);

    /// <summary>Copies a picture in as the logo (any earlier one goes); null takes it away. The reason when it is not one.</summary>
    public static string? SetLogo(string? source)
    {
        try
        {
            string? type = null;
            if (source != null)
            {
                type = Path.GetExtension(source).ToLowerInvariant();
                if (type == ".jpeg") type = ".jpg";
                if (!LogoTypes.Contains(type)) return L("Kies een PNG, JPEG, SVG, WebP of GIF.");
                if (new FileInfo(source).Length > MaxLogo) return L("Het logo mag hooguit 2 MB zijn.");
            }
            var data = source == null ? null : File.ReadAllBytes(source);
            foreach (var old in LogoTypes.Select(LogoPath)) File.Delete(old);
            if (data != null) File.WriteAllBytes(LogoPath(type!), data);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
    }

    private static async Task<byte[]?> ReadLogoAsync(string file)
    {
        try { return await File.ReadAllBytesAsync(file).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string Mime(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".png" => "image/png", ".jpg" => "image/jpeg", ".svg" => "image/svg+xml", ".webp" => "image/webp", ".gif" => "image/gif", _ => "application/octet-stream",
    };

    /// <summary>The page's name, and the logo's date as its version (false without a logo).</summary>
    internal static JsonObject Brand(string name) => new()
    {
        ["name"] = name.Length == 0 ? "WinAIMagic" : TextLimit.Prefix(name, 60),
        ["logo"] = LogoFile is { } f ? new DateTimeOffset(File.GetLastWriteTimeUtc(f)).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture) : (JsonNode)false,
    };
}
