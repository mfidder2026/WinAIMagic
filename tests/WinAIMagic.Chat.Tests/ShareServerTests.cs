using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using WinAIMagic.Chat.Share;
using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Chat.Tests;

/// <summary>The real share server on a free port of this PC only (127.0.0.1), with an owner's thread, a store and a chat client that
/// talk to a stand-in engine.</summary>
public abstract class ShareTest : ChatTest
{
    protected const string Code = "ABCD-EFGH-JKMN";
    protected readonly OwnerThread Ui = new();
    protected readonly FakeEngine Engine = new();
    protected readonly ConversationStore Store;
    protected readonly ChatClient Chat;
    protected readonly ShareServer Share;
    protected readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(60) };
    protected bool EngineRuns = true;
    protected Func<Task<bool>> Start;

    protected ShareTest()
    {
        Settings.Shared.ShareCode = Code;
        Settings.Shared.SharePort = FreePort();
        Store = new ConversationStore();
        Chat = new ChatClient(Engine.Client);
        Start = () => { EngineRuns = true; return Task.FromResult(true); };
        Share = new ShareServer(Chat, Store, () => Base, () => EngineRuns, () => Start(), () => new ShareModel("qwen", "Qwen3.6", false), Engine.Client) { Owner = Ui, LoopbackOnly = true };
    }

    public override void Dispose()
    {
        Share.Stop();
        Ui.Dispose();
        Http.Dispose();
        base.Dispose();
    }

    protected static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    protected Task OnUi(Action work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Ui.Run(() => { try { work(); done.SetResult(); } catch (Exception e) { done.SetException(e); } });
        return done.Task;
    }

    /// <summary>A change of the settings and what the server makes of it, on the owner's thread as in the app.</summary>
    protected async Task Apply(Action<Settings>? change = null)
    {
        await OnUi(() => { change?.Invoke(Settings.Shared); Share.Apply(); });
        Assert.Null(Share.Problem);
    }

    protected string Address => $"http://127.0.0.1:{Settings.Shared.SharePort}";

    protected async Task<(int Status, JsonObject Json)> Call(string method, string path, JsonObject? body = null, string? code = Code, string? client = "test-browser-1", string? owner = null)
    {
        using var ask = new HttpRequestMessage(new HttpMethod(method), Address + path);
        if (client != null) ask.Headers.Add("X-Client", client);
        if (owner != null) ask.Headers.Add("X-Owner", owner);
        else if (code != null) ask.Headers.Add("Authorization", "Bearer " + code);
        if (body != null) ask.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var answer = await Http.SendAsync(ask);
        var text = await answer.Content.ReadAsStringAsync();
        JsonObject json;
        try { json = JsonNode.Parse(text) as JsonObject ?? []; }
        catch (System.Text.Json.JsonException) { json = []; }
        return ((int)answer.StatusCode, json);
    }

    /// <summary>Bytes as a stranger could send them; what comes back until the server closes.</summary>
    protected async Task<string> Raw(byte[] bytes, int waitSeconds = 20)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, Settings.Shared.SharePort);
        var stream = tcp.GetStream();
        await stream.WriteAsync(bytes);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(waitSeconds));
        var all = new MemoryStream();
        try { await stream.CopyToAsync(all, limit.Token); }
        catch (IOException) { }
        return Encoding.UTF8.GetString(all.ToArray());
    }

    protected Task<string> Raw(string text, int waitSeconds = 20) => Raw(Encoding.UTF8.GetBytes(text), waitSeconds);
}

public class ShareServerTests : ChatTest
{
    [Fact]
    public void TheCodeIsTwelveCharactersThatCannotBeMixedUp()
    {
        var code = ShareServer.NewCode();
        Assert.Equal(14, code.Length);
        Assert.Equal(3, code.Split('-').Length);
        Assert.Equal(-1, code.IndexOfAny([.. "0O1IL"]));
        Assert.NotEqual(code, ShareServer.NewCode());
    }

    [Fact]
    public void TheCodeMatchesWhateverTheCaseAndNeverWhenEmpty()
    {
        Assert.True(ShareServer.CodeMatches("abcd-efgh-jkmn", "ABCD-EFGH-JKMN"));
        Assert.False(ShareServer.CodeMatches("ABCD-EFGH-JKMP", "ABCD-EFGH-JKMN"));
        Assert.False(ShareServer.CodeMatches("ABCD", "ABCD-EFGH-JKMN"));
        Assert.False(ShareServer.CodeMatches(null, "ABCD-EFGH-JKMN"));
        Assert.False(ShareServer.CodeMatches("", ""));
    }

    [Fact]
    public void ARequestGivesItsCodeAsBearerOrHeader()
    {
        var r = ShareRequest.Parse("POST /v1/chat/completions HTTP/1.1\r\nHost: pc\r\nAuthorization: Bearer ABCD-EFGH-JKMN\r\nContent-Length: 2"u8);
        Assert.Equal("POST", r?.Method);
        Assert.Equal("/v1/chat/completions", r?.Path);
        Assert.Equal("2", r?.Header("content-length"));
        Assert.Equal("ABCD-EFGH-JKMN", r?.AccessCode);
        Assert.Equal("XYZ", ShareRequest.Parse("GET /api/info HTTP/1.1\r\nX-Access-Code: XYZ"u8)?.AccessCode);
        Assert.Null(ShareRequest.Parse("nonsense"u8));
        Assert.Null(ShareRequest.Parse("GET http://elsewhere/ HTTP/1.1"u8));
        Assert.Null(ShareRequest.Parse("GET / HTTP/2.0"u8));
        Assert.Null(ShareRequest.Parse("GET / HTTP/1.1\r\nno colon"u8));
        Assert.Null(ShareRequest.Parse("POST / HTTP/1.1\r\nContent-Length: 2\r\nContent-Length: 3"u8));
        var asked = ShareRequest.Parse("GET /api/folders?path=C%3A%5Ceen+twee&v=%C3%A9 HTTP/1.1"u8)!;
        Assert.Equal(@"C:\een twee", asked.Query["path"]);
        Assert.Equal("é", asked.Query["v"]);
        Assert.Equal("/api/folders", asked.Path);
    }

    [Fact]
    public void AWebChatWorksOnlyInASharedFolder()
    {
        var root = NewFolder("gedeeld");
        var inner = NewFolder(@"gedeeld\project");
        var beside = NewFolder("gedeeld-ander");
        IReadOnlyList<string> roots = ShareServer.SharedFolders(root + "\\\n\n  \nrelatief\n" + root);
        Assert.Equal([root], roots);
        Assert.Equal(root, ShareServer.AllowedFolder(root, roots));
        Assert.Equal(inner, ShareServer.AllowedFolder(inner.ToUpperInvariant(), roots), ignoreCase: true);
        Assert.Equal(inner, ShareServer.AllowedFolder(inner.Replace('\\', '/') + "/", roots));
        Assert.Null(ShareServer.AllowedFolder(beside, roots));   // a folder whose name starts the same is not inside
        Assert.Null(ShareServer.AllowedFolder(inner + @"\..\..\", roots));
        Assert.Null(ShareServer.AllowedFolder(@"C:\Windows", roots));
        Assert.Null(ShareServer.AllowedFolder(root + @"\bestaat-niet", roots));
        Assert.Null(ShareServer.AllowedFolder("", roots));
        Assert.Null(ShareServer.AllowedFolder("C:", roots));
        Assert.Null(ShareServer.AllowedFolder(@"\\?\" + inner, roots));
        // refused by its name alone: asking for a share on another PC would send this user's credentials there
        var began = DateTime.UtcNow;
        Assert.Null(ShareServer.AllowedFolder(@"\\192.0.2.1\delen", roots));
        Assert.True((DateTime.UtcNow - began).TotalSeconds < 1);

        // a link out of the shared folder is followed and refused (a junction: a symbolic link needs developer mode)
        var link = Path.Combine(root, "ontsnapping");
        using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{beside}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        made.WaitForExit();
        Assert.True(Directory.Exists(link));
        Assert.Null(ShareServer.AllowedFolder(link, roots));
        Directory.Delete(link);
    }

    [Fact]
    public void OnlyTheModelsAddressesGoToTheEngine()
    {
        Assert.True(ShareServer.Routes["/v1/chat/completions"]);
        Assert.False(ShareServer.Routes["/v1/models"]);
        Assert.DoesNotContain("/slots", ShareServer.Routes.Keys);
        Assert.DoesNotContain("/props", ShareServer.Routes.Keys);
    }

    [Fact]
    public void AnImageOfTheRightKindAndSizeBecomesTheLogo()
    {
        Directory.CreateDirectory(Paths.AppData);
        var png = Path.Combine(Root, "logo.PNG");
        File.WriteAllBytes(png, [1, 2, 3]);
        Assert.Null(ShareServer.LogoFile);
        Assert.False(ShareServer.Brand("")["logo"]!.GetValue<bool>());
        Assert.Equal("WinAIMagic", ShareServer.Brand("")["name"]!.GetValue<string>());
        Assert.Null(ShareServer.SetLogo(png));
        Assert.EndsWith("share-logo.png", ShareServer.LogoFile);
        Assert.True(long.Parse(ShareServer.Brand("x")["logo"]!.GetValue<string>()) > 1_700_000_000);
        var other = Path.Combine(Root, "logo.jpeg");
        File.WriteAllBytes(other, [4]);
        Assert.Null(ShareServer.SetLogo(other));
        Assert.EndsWith("share-logo.jpg", ShareServer.LogoFile);   // the earlier one is gone
        // what cannot be a logo leaves the present one alone
        var text = Path.Combine(Root, "logo.txt");
        File.WriteAllText(text, "x");
        Assert.NotNull(ShareServer.SetLogo(text));
        var big = Path.Combine(Root, "groot.png");
        File.WriteAllBytes(big, new byte[ShareServer.MaxLogo + 1]);
        Assert.NotNull(ShareServer.SetLogo(big));
        Assert.EndsWith("share-logo.jpg", ShareServer.LogoFile);
        Assert.Null(ShareServer.SetLogo(null));
        Assert.Null(ShareServer.LogoFile);
    }

    [Fact]
    public void TheAddressesOfThisPc()
    {
        ShareNetwork.Own[] own = [new("169.254.10.1", false), new("172.20.0.1", false), new("192.168.1.10", true), new("100.101.1.2", false)];
        // by number first; not the network Hyper-V made for itself, nor Tailscale's
        Assert.Equal(["http://192.168.1.10:8090", "http://werk.local:8090"], ShareNetwork.Addresses(8090, own, "WERK"));
        Assert.Equal(["http://10.0.0.1:8090", "http://werk.local:8090"], ShareNetwork.Addresses(8090, [new("10.0.0.1", false)], "werk"));
        Assert.Empty(ShareNetwork.Addresses(8090, [], "werk"));
        Assert.Equal("100.101.1.2", ShareNetwork.TailscaleAddress(own));
        Assert.Null(ShareNetwork.TailscaleAddress([new("192.168.1.10", true)]));
        Assert.Equal(["http://100.101.1.2:8090"], ShareNetwork.PhoneAddresses(8090, lan: false, own, "werk"));
        Assert.Equal(["http://100.101.1.2:8090", "http://192.168.1.10:8090", "http://werk.local:8090"], ShareNetwork.PhoneAddresses(8090, lan: true, own, "werk"));
        Assert.All(ShareNetwork.OwnAddresses(), a => Assert.True(IPAddress.TryParse(a.Address, out _)));
    }
}

/// <summary>The server itself: the page, the code and the door, and what goes on to the engine.</summary>
public class ShareServerAppTests : ShareTest
{
    [Fact]
    public async Task ThePageIsOpenAndTheRestNeedsTheCode()
    {
        Settings.Shared.ShareName = "Fidder AI";
        Settings.Shared.ShareEnabled = true;
        EngineRuns = false;
        await Apply();
        Assert.True(Share.Running);
        using (var page = await Http.GetAsync(Address + "/"))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Contains("WinAIMagic", await page.Content.ReadAsStringAsync());
            var policy = page.Headers.GetValues("Content-Security-Policy").Single();
            Assert.Contains("script-src 'sha256-", policy);
            Assert.Contains("img-src 'self' data: blob:;", policy);
        }
        var (status, brand) = await Call("GET", "/api/brand", code: null);
        Assert.Equal(200, status);   // the name shows before the code
        Assert.Equal("Fidder AI", brand["name"]!.GetValue<string>());
        Assert.Equal(404, (await Call("GET", "/logo", code: null)).Status);
        Assert.Equal(404, (await Call("GET", "/favicon.ico", code: null)).Status);
        Assert.Equal(401, (await Call("GET", "/api/info", code: null)).Status);
        Assert.Equal(0, Share.Requests);
        var (ok, info) = await Call("GET", "/api/info", code: "abcd-efgh-jkmn");
        Assert.Equal(200, ok);
        Assert.False(info["running"]!.GetValue<bool>());
        Assert.Equal("Qwen3.6", info["model"]!.GetValue<string>());
        Assert.Equal(404, (await Call("GET", "/slots")).Status);
        Assert.Equal(404, (await Call("GET", "/props")).Status);
        Assert.Equal(2 + 1, Share.Requests);
        for (int i = 0; i < 9; i++) Assert.Equal(401, (await Call("GET", "/api/info", code: "WRONG")).Status);
        Assert.Equal(429, (await Call("GET", "/api/info")).Status);   // ten wrong codes close the door, also to the right one
        Assert.Equal(429, (await Call("POST", "/v1/chat/completions", [])).Status);
        Assert.Empty(Engine.Requests);
    }

    [Fact]
    public void TheDoorOpensAgainAfterTenMinutes()
    {
        var t = DateTimeOffset.UtcNow;
        for (int i = 0; i < 9; i++) Share.Failed("192.168.1.5", t.AddSeconds(i));
        Assert.False(Share.Blocked("192.168.1.5", t.AddSeconds(9)));
        Share.Failed("192.168.1.5", t.AddSeconds(9));
        Assert.True(Share.Blocked("192.168.1.5", t.AddSeconds(10)));
        Assert.False(Share.Blocked("192.168.1.6", t.AddSeconds(10)));   // only for that address
        Assert.True(Share.Blocked("192.168.1.5", t.AddMinutes(9)));
        Assert.False(Share.Blocked("192.168.1.5", t.AddMinutes(10).AddSeconds(1)));
    }

    [Fact]
    public async Task ANewCodeShutsTheOldOneOut()
    {
        Settings.Shared.ShareEnabled = true;
        Settings.Shared.ShareCode = "";
        await Apply();
        var made = Settings.Shared.ShareCode;
        Assert.Equal(14, made.Length);   // turning it on makes one
        Assert.Equal(200, (await Call("GET", "/api/info", code: made)).Status);
        await Apply(s => s.ShareCode = Code);
        Assert.Equal(401, (await Call("GET", "/api/info", code: made)).Status);
        Assert.Equal(200, (await Call("GET", "/api/info")).Status);
    }

    /// <summary>A stand-in engine that streams slowly; the answer must reach the client as it comes, whole.</summary>
    [Fact]
    public async Task AStreamedAnswerIsPassedOnWhole()
    {
        Settings.Shared.ShareEnabled = true;
        Settings.Shared.ApiKey = "sleutel-van-de-engine";
        await Apply();
        Engine.Then(_ => FakeEngine.Slow(["een", "twee", "drie"], TimeSpan.FromMilliseconds(400)));
        using var ask = new HttpRequestMessage(HttpMethod.Post, Address + "/v1/chat/completions") { Content = new StringContent("{\"stream\":true}", Encoding.UTF8, "application/json") };
        ask.Headers.Add("Authorization", "Bearer " + Code);
        using var answer = await Http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(200, (int)answer.StatusCode);
        Assert.True(Share.Busy);
        Assert.Single(Chat.Gate(Base).Holders);   // it has the model, the app's conversations wait
        using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync());
        var first = await reader.ReadLineAsync();
        Assert.Contains("een", first);
        Assert.True(Share.Busy);   // the first word is here while the engine still writes
        var rest = await reader.ReadToEndAsync();
        Assert.Contains("twee", rest);
        Assert.EndsWith("data: [DONE]\n\n", rest);
        await Until(() => !Share.Busy);
        Assert.Empty(Chat.Gate(Base).Holders);
        // the engine's own key, never the access code
        Assert.Equal("Bearer sleutel-van-de-engine", Engine.Authorization.Single());
        Assert.Equal("http://127.0.0.1:8080/v1/chat/completions", Engine.Urls.Single().ToString());
        Assert.Equal(PeerKind.Program, Share.Activity.Connected.Single().Kind);
    }

    [Fact]
    public async Task ABodyLongerThanOnePacketIsReadWhole()
    {
        Settings.Shared.ShareEnabled = true;
        await Apply();
        Engine.Always = _ => FakeEngine.Say("goed");
        var text = new string('A', 3_000_000);
        Assert.Equal(200, (await Call("POST", "/v1/chat/completions", new JsonObject { ["stream"] = true, ["x"] = text }, client: null)).Status);
        Assert.Equal(3_000_000, Engine.Requests.Single()["x"]!.GetValue<string>().Length);

        // the same in pieces, without a length
        var body = Encoding.UTF8.GetBytes("{\"stream\":true,\"x\":\"stukjes\"}");
        var head = $"POST /v1/chat/completions HTTP/1.1\r\nX-Access-Code: {Code}\r\nTransfer-Encoding: chunked\r\nExpect: 100-continue\r\n\r\n";
        var pieces = string.Concat(body.Chunk(7).Select(p => $"{p.Length:x}\r\n{Encoding.UTF8.GetString(p)}\r\n")) + "0\r\n\r\n";
        var answer = await Raw(head + pieces);
        Assert.StartsWith("HTTP/1.1 100 Continue\r\n\r\nHTTP/1.1 200 OK\r\n", answer);
        Assert.Equal("stukjes", Engine.Requests[^1]["x"]!.GetValue<string>());
    }

    [Fact]
    public async Task WhoLeavesStopsTheEngine()
    {
        Settings.Shared.ShareEnabled = true;
        await Apply();
        var cancelled = new TaskCompletionSource();
        Engine.Then(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Endless(cancelled)) });
        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, Settings.Shared.SharePort);
            await tcp.GetStream().WriteAsync(Encoding.UTF8.GetBytes($"POST /v1/chat/completions HTTP/1.1\r\nX-Access-Code: {Code}\r\nContent-Length: 15\r\n\r\n{{\"stream\":true}}"));
            await Until(() => Engine.Requests.Count == 1);
        }
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Until(() => !Share.Busy && Chat.Gate(Base).Holder == null);

        // and who leaves while waiting for a turn leaves the queue
        var other = Guid.NewGuid();
        Assert.True(await Chat.Gate(Base).AcquireAsync(other, default));
        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, Settings.Shared.SharePort);
            await tcp.GetStream().WriteAsync(Encoding.UTF8.GetBytes($"POST /v1/chat/completions HTTP/1.1\r\nX-Access-Code: {Code}\r\nContent-Length: 15\r\n\r\n{{\"stream\":true}}"));
            await Until(() => Chat.Gate(Base).Waiting.Count == 1);
        }
        await Until(() => Chat.Gate(Base).Waiting.Count == 0);
        Assert.Equal(other, Chat.Gate(Base).Holder);
        Assert.Single(Engine.Requests);
    }

    /// <summary>An answer that never comes, and tells when nobody waits for it any more.</summary>
    private sealed class Endless(TaskCompletionSource cancelled) : Stream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            try { await Task.Delay(Timeout.Infinite, ct); }
            finally { cancelled.TrySetResult(); }
            return 0;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task WithoutAModelTheProgramHearsWhy()
    {
        Settings.Shared.ShareEnabled = true;
        await Apply();
        EngineRuns = false;
        Start = () => Task.FromResult(EngineRuns);
        var (status, json) = await Call("POST", "/v1/chat/completions", new JsonObject { ["stream"] = true });
        Assert.Equal(503, status);
        Assert.Contains("laden", json["error"]!["message"]!.GetValue<string>());
        Assert.Equal(405, (await Call("GET", "/v1/chat/completions")).Status);
        // an engine that does not answer
        EngineRuns = true;
        Engine.Then(_ => throw new HttpRequestException("weg"));
        Assert.Equal(502, (await Call("POST", "/v1/chat/completions", new JsonObject { ["stream"] = true })).Status);
        // what the engine says itself passes with its status
        Engine.Then(_ => FakeEngine.Error(400, "{\"error\":{\"message\":\"te lang\"}}"));
        (status, json) = await Call("POST", "/v1/chat/completions", new JsonObject { ["stream"] = true });
        Assert.Equal(400, status);
        Assert.Equal("te lang", json["error"]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task BadInputGetsAnAnswerOrNothingAndNeverStopsTheServer()
    {
        Settings.Shared.ShareEnabled = true;
        await Apply();
        var code = $"X-Access-Code: {Code}\r\n";
        Assert.StartsWith("HTTP/1.1 400", await Raw("hallo\r\n\r\n"));
        Assert.StartsWith("HTTP/1.1 400", await Raw("GET / HTTP/1.1\r\n folded: x\r\n\r\n"));
        Assert.StartsWith("HTTP/1.1 400", await Raw([0xFF, 0xFE, 0, 0, 13, 10, 13, 10]));
        Assert.StartsWith("HTTP/1.1 431", await Raw("GET / HTTP/1.1\r\nX: " + new string('a', 70_000) + "\r\n\r\n"));
        Assert.StartsWith("HTTP/1.1 400", await Raw($"POST /v1/models HTTP/1.1\r\n{code}Content-Length: -5\r\n\r\n"));
        Assert.StartsWith("HTTP/1.1 400", await Raw($"POST /v1/models HTTP/1.1\r\n{code}Content-Length: twee\r\n\r\n"));
        Assert.StartsWith("HTTP/1.1 413", await Raw($"POST /v1/chat/completions HTTP/1.1\r\n{code}Content-Length: 99999999999\r\n\r\n"));
        Assert.StartsWith("HTTP/1.1 400", await Raw($"POST /v1/chat/completions HTTP/1.1\r\n{code}Content-Length: 5\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n"));
        Assert.StartsWith("HTTP/1.1 400", await Raw($"POST /v1/chat/completions HTTP/1.1\r\n{code}Transfer-Encoding: chunked\r\n\r\nzz\r\n"));
        Assert.StartsWith("HTTP/1.1 413", await Raw($"POST /v1/chat/completions HTTP/1.1\r\n{code}Transfer-Encoding: chunked\r\n\r\n7fffffff\r\n"));
        // without the code nothing of the body is waited for, and the refusal still arrives
        Assert.StartsWith("HTTP/1.1 401", await Raw($"POST /v1/chat/completions HTTP/1.1\r\nContent-Length: 50000000\r\n\r\n{new string('x', 2_000_000)}"));
        Assert.Equal(400, (await Call("POST", "/api/chats/x/send", [], client: "kort")).Status);
        Assert.Equal(404, (await Call("GET", "/api/chats/geen-guid")).Status);
        Assert.Equal(404, (await Call("PATCH", "/api/chats/" + Guid.NewGuid())).Status);
        Assert.Equal(405, (await Call("PUT", "/api/chats")).Status);
        Assert.StartsWith("HTTP/1.1 204", await Raw("OPTIONS /v1/chat/completions HTTP/1.1\r\n\r\n"));
        // HTTP/1.0 gets a stream without chunks
        Engine.Always = _ => FakeEngine.Say("oud");
        var old = await Raw($"POST /v1/chat/completions HTTP/1.0\r\n{code}Content-Length: 15\r\n\r\n{{\"stream\":true}}");
        Assert.DoesNotContain("Transfer-Encoding", old);
        Assert.EndsWith("data: [DONE]\n", old);
        Assert.Equal(200, (await Call("GET", "/api/info")).Status);
        Assert.True(Share.Running);
    }

    [Fact]
    public async Task ASilentOrSlowSenderIsLetGo()
    {
        var (head, pause) = (ShareConnection.HeadTime, ShareConnection.BodyPause);
        ShareConnection.HeadTime = ShareConnection.BodyPause = TimeSpan.FromMilliseconds(400);
        try
        {
            Settings.Shared.ShareEnabled = true;
            await Apply();
            Assert.Equal("", await Raw(""));
            Assert.StartsWith("HTTP/1.1 408", await Raw("GET / HTT"));
            Assert.StartsWith("HTTP/1.1 408", await Raw($"POST /v1/chat/completions HTTP/1.1\r\nX-Access-Code: {Code}\r\nContent-Length: 100\r\n\r\nbegin"));
            Assert.Equal(200, (await Call("GET", "/api/info")).Status);
        }
        finally { (ShareConnection.HeadTime, ShareConnection.BodyPause) = (head, pause); }
    }

    [Fact]
    public async Task ANegativeLengthIsNoRequest()
    {
        Assert.Null(ShareRequest.Parse("POST / HTTP/1.1\r\nContent-Length: -1"u8));
        Assert.Null(ShareRequest.Parse("POST / HTTP/1.1\r\nContent-Length: +5"u8));
        Assert.Null(ShareRequest.Parse("POST / HTTP/1.1\r\nContent-Length: 99999999999999999999999"u8));
        Assert.NotNull(ShareRequest.Parse("POST / HTTP/1.1\r\nContent-Length: 5"u8));
        Settings.Shared.ShareEnabled = true;
        await Apply();
        Assert.StartsWith("HTTP/1.1 400", await Raw("GET / HTTP/1.1\r\nContent-Length: -1\r\n\r\n"));
    }

    /// <summary>Who showed the code is out of the strangers' way, and a stranger who pairs has to send his few bytes at once.</summary>
    [Fact]
    public async Task ASlowOrUnknownVisitorTakesNoRoom()
    {
        var head = ShareConnection.HeadTime;
        Settings.Shared.ShareEnabled = Settings.Shared.SharePhone = Settings.Shared.SharePhoneLan = true;
        await Apply();
        var open = new List<TcpClient>();
        async Task Open(string text)
        {
            var tcp = new TcpClient();
            open.Add(tcp);
            await tcp.ConnectAsync(IPAddress.Loopback, Settings.Shared.SharePort);
            await tcp.GetStream().WriteAsync(Encoding.UTF8.GetBytes(text));
        }
        try
        {
            // with the code, still sending: these do not count as strangers
            for (int i = 0; i < 20; i++) await Open($"POST /v1/chat/completions HTTP/1.1\r\nX-Access-Code: {Code}\r\nContent-Length: 100\r\n\r\nbegin");
            await Task.Delay(300);
            for (int i = 0; i < ShareListener.MaxStrangersPerAddress - 1; i++) await Open("GET /");
            await Task.Delay(300);
            Assert.StartsWith("HTTP/1.1 200", await Raw("GET /api/brand HTTP/1.1\r\n\r\n"));
            await Open("GET /");
            await Task.Delay(300);
            Assert.Equal("", await Raw("GET /api/brand HTTP/1.1\r\n\r\n"));
            // a large body without the code is answered on its head alone
            foreach (var tcp in open) tcp.Dispose();
            await Task.Delay(300);
            Assert.StartsWith("HTTP/1.1 401", await Raw("POST /api/chats HTTP/1.1\r\nContent-Length: 60000000\r\n\r\n"));
            ShareConnection.HeadTime = TimeSpan.FromMilliseconds(500);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            using var slow = new TcpClient();
            await slow.ConnectAsync(IPAddress.Loopback, Settings.Shared.SharePort);
            await slow.GetStream().WriteAsync("POST /api/owner/pair HTTP/1.1\r\nContent-Length: 1000\r\n\r\n"u8.ToArray());
            var feeding = Task.Run(async () => { try { while (true) { await slow.GetStream().WriteAsync("x"u8.ToArray()); await Task.Delay(100); } } catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { } });
            var answer = new byte[64];
            int n = await slow.GetStream().ReadAsync(answer);
            Assert.StartsWith("HTTP/1.1 4", Encoding.UTF8.GetString(answer, 0, n));
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), clock.Elapsed.ToString());
            slow.Dispose();
            await feeding;
        }
        finally { ShareConnection.HeadTime = head; foreach (var tcp in open) tcp.Dispose(); }
    }

    /// <summary>The policy names the page's one script by the hash of what is really sent, and there is nothing else that could run.</summary>
    [Fact]
    public async Task ThePageAllowsOnlyItsOwnScript()
    {
        Settings.Shared.ShareEnabled = true;
        await Apply();
        using var page = await Http.GetAsync(Address + "/");
        var html = (await page.Content.ReadAsStringAsync()).Replace("\r\n", "\n");
        Assert.Equal(2, html.Split("<script").Length);
        var script = html[(html.IndexOf("<script>", StringComparison.Ordinal) + 8)..html.IndexOf("</script>", StringComparison.Ordinal)];
        var policy = page.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains($"script-src 'sha256-{Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(script)))}';", policy);
        foreach (var rule in new[] { "default-src 'none'", "connect-src 'self'", "base-uri 'none'", "form-action 'none'", "frame-ancestors 'none'" }) Assert.Contains(rule, policy);
        Assert.Equal("nosniff", page.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", page.Headers.GetValues("Referrer-Policy").Single());
        Assert.DoesNotMatch(@"<[a-z][^>]*\son[a-z]+\s*=", html[..html.IndexOf("<script>", StringComparison.Ordinal)]);
    }

    /// <summary>The engine fetches what a request names by its address, from this PC: a colleague's program could read the network so.</summary>
    [Fact]
    public async Task AProgramCannotLetTheEngineFetchAnAddress()
    {
        Settings.Shared.ShareEnabled = true;
        await Apply();
        Engine.Always = _ => FakeEngine.Say("ok");
        static JsonObject Ask(string type, JsonNode picture) => new()
        {
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = new JsonArray(new JsonObject { ["type"] = type, [type] = picture }) }), ["stream"] = true,
        };
        foreach (var (type, key) in new[] { ("image_url", "url"), ("video_url", "url"), ("input_video", "data"), ("input_audio", "data") })
            foreach (var address in new[] { "http://192.168.1.1/cam.jpg", "HTTPS://nas.example/a", "file:///C:/geheim.png" })
                Assert.Equal(400, (await Call("POST", "/v1/chat/completions", Ask(type, new JsonObject { ["detail"] = "low", [key] = address }))).Status);
        Assert.Equal(400, (await Call("POST", "/v1/chat/completions", Ask("image_url", "http://192.168.1.1/cam.jpg"))).Status);
        Assert.Empty(Engine.Requests);
        Assert.Equal(200, (await Call("POST", "/v1/chat/completions", Ask("image_url", new JsonObject { ["url"] = "data:image/png;base64,AAAA" }))).Status);
        // an address in the text, or in a tool's arguments, is only text
        Assert.Equal(200, (await Call("POST", "/v1/chat/completions", new JsonObject { ["stream"] = true, ["url"] = "http://x/", ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "http://192.168.1.1/" }) })).Status);
        Assert.Equal(2, Engine.Requests.Count);
    }

    [Fact]
    public async Task OneAddressCannotTakeEveryConnection()
    {
        Settings.Shared.ShareEnabled = true;
        await Apply();
        var open = new List<TcpClient>();
        try
        {
            for (int i = 0; i < ShareListener.MaxStrangersPerAddress; i++)
            {
                var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, Settings.Shared.SharePort);
                open.Add(tcp);
            }
            await Task.Delay(200);
            Assert.Equal("", await Raw("GET /api/brand HTTP/1.1\r\n\r\n"));   // one too many: closed at once
            open[0].Dispose();
            await Task.Delay(200);
            Assert.StartsWith("HTTP/1.1 200", await Raw("GET /api/brand HTTP/1.1\r\n\r\n"));
        }
        finally { foreach (var tcp in open) tcp.Dispose(); }
    }

    [Fact]
    public async Task ItStopsStartsAndSaysWhenThePortIsTaken()
    {
        await Apply();
        Assert.False(Share.Running);   // off by default
        Settings.Shared.ShareEnabled = true;
        await Apply();
        var waiting = Call("GET", "/api/chats/" + await NewChat() + "?v=" + await CurrentVersion());
        await Apply(s => s.ShareEnabled = false);
        Assert.False(Share.Running);
        Assert.Empty(Share.Activity.Connected);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => waiting);   // a page that waited is let go
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => Call("GET", "/api/brand"));
        // the same port again at once, after connections it closed itself
        await Apply(s => s.ShareEnabled = true);
        Assert.Equal(200, (await Call("GET", "/api/info")).Status);

        var taken = new TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        int free = Settings.Shared.SharePort;
        Settings.Shared.SharePort = ((IPEndPoint)taken.LocalEndpoint).Port;
        await OnUi(Share.Apply);
        Assert.False(Share.Running);
        Assert.Contains("is niet vrij", Share.Problem);
        taken.Stop();
        await Apply();   // tried again
        Assert.True(Share.Running);
        Settings.Shared.SharePort = Settings.Shared.Port;
        await OnUi(Share.Apply);
        Assert.Contains("van de engine", Share.Problem);
        Settings.Shared.SharePort = free;
        await Apply();
        Assert.True(Share.Running);
    }

    private string? chatId;
    private async Task<string> NewChat() => chatId = (await Call("POST", "/api/chats", [])).Json["id"]!.GetValue<string>();
    private async Task<string> CurrentVersion() => (await Call("GET", "/api/chats/" + chatId)).Json["v"]!.GetValue<string>();
}
