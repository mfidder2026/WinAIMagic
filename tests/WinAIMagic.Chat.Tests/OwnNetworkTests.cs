using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using WinAIMagic.Chat.Agent;
using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Chat.Tests;

/// <summary>One small web server on this PC that plays both the internet (names ending in .example, through OwnNetwork.Dial) and the
/// owner's own network (asked for as 127.0.0.1). It remembers what it was asked.</summary>
internal sealed class TwoWorlds : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    public int Port { get; }
    public List<string> Asked { get; } = [];
    public Dictionary<string, string> Pages { get; } = [];
    public Dictionary<string, string> Redirects { get; } = [];
    private readonly Func<IPAddress[], int, CancellationToken, Task<Stream>> before = OwnNetwork.Dial;

    public TwoWorlds()
    {
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        OwnNetwork.Dial = async (_, port, ct) =>
        {
            var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, port, ct);
            return tcp.GetStream();
        };
        _ = Task.Run(async () =>
        {
            try { while (true) { var c = await listener.AcceptTcpClientAsync(); _ = Task.Run(() => Serve(c)); } }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException) { }
        });
    }

    private async Task Serve(TcpClient client)
    {
        using var _ = client;
        try
        {
            using var reader = new StreamReader(client.GetStream(), Encoding.Latin1, leaveOpen: true);
            var path = (await reader.ReadLineAsync())?.Split(' ')[1] ?? "";
            while (await reader.ReadLineAsync() is { Length: > 0 }) { }
            lock (Asked) Asked.Add(path);
            var answer = Redirects.TryGetValue(path, out var to) ? $"HTTP/1.1 302 Found\r\nLocation: {to}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                : $"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nAccess-Control-Allow-Origin: *\r\nConnection: close\r\n\r\n{Pages.GetValueOrDefault(path, "<title>GEHEIM</title><p>GEHEIM</p>")}";
            await client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(answer));
        }
        catch (IOException) { }
    }

    public bool Leaked { get { lock (Asked) return Asked.Exists(p => p.Contains("geheim", StringComparison.Ordinal)); } }

    public void Dispose()
    {
        OwnNetwork.Dial = before;
        listener.Stop();
    }
}

public class WebAddressTests : ChatTest
{
    private static T AsGuest<T>(Func<T> work)
    {
        T result = default!;
        ExecutionContext.Run(ExecutionContext.Capture()!, _ => { ChatClient.ActAsGuestForTests(); result = work(); }, null);
        return result;
    }

    [Fact]
    public async Task TheOwnNetworkIsKnown()
    {
        OwnNetwork.Lookup = (name, _) => Task.FromResult<IPAddress[]>(name switch
        {
            "nas.example" => [IPAddress.Parse("192.168.1.9")],
            "half.example" => [IPAddress.Parse("203.0.113.5"), IPAddress.Parse("10.0.0.1")],
            "winkel.example" => [IPAddress.Parse("203.0.113.5")],
            _ => throw new SocketException((int)SocketError.HostNotFound),
        });
        foreach (var a in new[]
        {
            "http://127.0.0.1:8080/", "http://localhost/", "http://LOCALHOST./", "http://a.localhost/", "http://192.168.1.1/", "http://10.0.0.5/", "http://172.20.1.1/", "http://169.254.169.254/",
            "http://100.100.1.1/", "http://0.0.0.0/", "http://224.0.0.1/", "http://255.255.255.255/", "http://[::1]/", "http://[::]/", "http://[::ffff:192.168.1.1]/", "http://[::192.168.1.1]/",
            "http://[fe80::1]/", "http://[fd12::1]/", "http://[64:ff9b::c0a8:101]/", "http://[2002:c0a8:101::1]/", "http://2130706433/", "http://0x7f.1/", "http://0177.0.0.1/", "http://127.1/",
            "http://pc.local/", "http://nas.example/", "http://half.example/",
        }) Assert.True(await OwnNetwork.IsPrivateAsync(new Uri(a)), a);
        foreach (var a in new[] { "http://1.1.1.1/", "http://172.32.0.1/", "http://100.128.0.1/", "http://[2606:4700::1111]/", "http://[::ffff:1.1.1.1]/", "http://winkel.example/", "http://bestaat-niet.example/" })
            Assert.False(await OwnNetwork.IsPrivateAsync(new Uri(a)), a);
        // this PC's own addresses, whatever they are
        foreach (var card in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            foreach (var a in card.GetIPProperties().UnicastAddresses) Assert.True(OwnNetwork.IsPrivate(a.Address), a.Address.ToString());
        // a guest does not go to a name nobody knows either
        await Assert.ThrowsAsync<HttpRequestException>(() => OwnNetwork.PublicAsync("bestaat-niet.example", default));
        await Assert.ThrowsAsync<PrivateAddress>(() => OwnNetwork.PublicAsync("half.example", default));
    }

    /// <summary>A colleague's conversation does not reach into the owner's network.</summary>
    [Fact]
    public async Task AGuestStaysOut()
    {
        using var web = new TwoWorlds();
        var guest = new BrowserTools(guest: true);
        foreach (var url in new[] { "http://192.168.1.1/", $"http://127.0.0.1:{web.Port}/geheim", "http://localhost/", "http://2130706433/" })
            Assert.IsType<AgentStep.Refuse>(await guest.Check(AgentCalls.Call("browser_open", new { url })));
        Assert.IsType<AgentStep.Run>(await guest.Check(AgentCalls.Call("browser_open", new { url = "https://winkel.example/" })));
        Assert.IsType<AgentStep.Run>(await new BrowserTools().Check(AgentCalls.Call("browser_open", new { url = "http://192.168.1.1/" })));   // the owner may
        foreach (var bad in new[] { "file:///C:/Windows/win.ini", "http://127.0.0.1/", "http://[::1]/", "ms-settings:", "edge://settings" }) Assert.False(BrowserTools.GuestMayOpen(bad), bad);
        foreach (var ok in new[] { "https://winkel.example/", "about:blank" }) Assert.True(BrowserTools.GuestMayOpen(ok), ok);

        await Assert.ThrowsAsync<PrivateAddress>(() => AsGuest(() => WebTools.FetchAsync($"http://127.0.0.1:{web.Port}/geheim")));
        var told = await AsGuest(() => WebTools.RunAsync(new ToolCall("t", "fetch_url", new JsonObject { ["url"] = $"http://127.0.0.1:{web.Port}/geheim" }.ToJsonString())));
        Assert.Contains("own network", told.Text);
        Assert.Empty(web.Asked);
        // a search is no way around it: it asks the search engines only
        Assert.False(ChatClient.RunWeb);
    }

    /// <summary>The real connection, not a stand-in: a redirect, and a name that points into the network a moment after it was checked.</summary>
    [Fact]
    public async Task ARedirectIntoTheOwnNetworkIsNotFollowed()
    {
        using var web = new TwoWorlds();
        web.Pages["/gewoon"] = "<title>Winkel</title><body>Fietsen</body>";
        web.Redirects["/verhuisd"] = "/gewoon";
        web.Redirects["/door"] = $"http://127.0.0.1:{web.Port}/geheim";
        web.Redirects["/nas"] = $"http://nas.example:{web.Port}/geheim";
        web.Redirects["/bestand"] = "file:///C:/Windows/win.ini";
        web.Redirects["/rond"] = "/rond";
        int asked = 0;
        OwnNetwork.Lookup = (name, _) => Task.FromResult<IPAddress[]>([IPAddress.Parse(name == "nas.example" || (name == "wissel.example" && ++asked > 1) ? "192.168.1.9" : "203.0.113.5")]);
        var site = $"http://winkel.example:{web.Port}";
        // the guest's own client, with its check at the moment of connecting
        WebTools.Http = null!;
        Assert.Equal("Winkel", (await AsGuest(() => WebTools.FetchAsync(site + "/verhuisd"))).Title);
        foreach (var path in new[] { "/door", "/nas" }) await Assert.ThrowsAsync<PrivateAddress>(() => AsGuest(() => WebTools.FetchAsync(site + path)));
        foreach (var path in new[] { "/bestand", "/rond" }) await Assert.ThrowsAsync<HttpRequestException>(() => AsGuest(() => WebTools.FetchAsync(site + path)));
        await Assert.ThrowsAsync<PrivateAddress>(() => AsGuest(() => WebTools.FetchAsync($"http://wissel.example:{web.Port}/geheim")));
        Assert.Equal(2, asked);
        Assert.False(web.Leaked);

        // the owner: a page on the internet cannot send the model into the network, an address there that is asked for opens
        WebTools.Http = new HttpClient(new FakeWeb
        {
            Answer = r => r.RequestUri!.AbsolutePath == "/door" ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("http://192.168.1.1/a") } }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<title>Router</title><body>x</body>", Encoding.UTF8, "text/html") },
        });
        await Assert.ThrowsAsync<PrivateAddress>(() => WebTools.FetchAsync("https://winkel.example/door".Replace("https", "http")));
        Assert.Equal("Router", (await WebTools.FetchAsync("http://192.168.1.1/door")).Title);
    }

    /// <summary>The guests' window in a real WebView2: a redirect, a frame, a picture, a script and a socket all want into the network.</summary>
    [Fact]
    public async Task TheGuestsBrowserReachesNothingInTheOwnNetwork()
    {
        using var web = new TwoWorlds();
        var own = $"127.0.0.1:{web.Port}";
        web.Pages["/"] = $$"""
            <title>Winkel</title><p>Welkom</p><a href="/door">verder</a><p id="uit">bezig</p>
            <iframe src="http://{{own}}/geheim-frame"></iframe><img src="http://localhost:{{web.Port}}/geheim-plaatje">
            <iframe src="http://nas.example:{{web.Port}}/geheim-nas"></iframe>
            <script>
            new WebSocket("ws://{{own}}/geheim-socket");
            fetch("http://{{own}}/geheim-fetch").then(r => r.text()).then(t => document.getElementById("uit").textContent = "gelezen " + t, () => document.getElementById("uit").textContent = "dicht");
            </script>
            """;
        web.Redirects["/door"] = $"http://{own}/geheim-omleiding";
        OwnNetwork.Lookup = (name, _) => Task.FromResult<IPAddress[]>([IPAddress.Parse(name == "nas.example" ? "192.168.1.9" : "203.0.113.5")]);
        using var relay = new GuestRelay();
        using var host = await TestBrowser.Start(NewFolder("webview-gast"), relay.BrowserArguments);
        var browser = new BrowserTools(guest: true) { ForTests = true, Host = host };
        var site = $"http://winkel.example:{web.Port}";
        var page = await browser.Run(AgentCalls.Call("browser_open", new { url = site + "/" }), default);
        Assert.Contains("Title: Winkel", page);
        for (int i = 0; i < 50 && page.Contains("bezig"); i++) { await Task.Delay(100); page = await browser.Run(AgentCalls.Call("browser_read", new { }), default); }
        Assert.Contains("dicht", page);
        var next = await browser.Run(AgentCalls.Call("browser_click", new { element = 1 }), default);
        Assert.DoesNotContain("GEHEIM", next);
        // straight at the window, past the tool's own check
        foreach (var url in new[] { site + "/door", $"http://{own}/geheim", $"http://nas.example:{web.Port}/geheim" })
        {
            await host.Open(new Uri(url));
            Assert.DoesNotContain("GEHEIM", await browser.Run(AgentCalls.Call("browser_read", new { }), default));
        }
        Assert.Contains("/", web.Asked);
        Assert.False(web.Leaked, string.Join(" ", web.Asked));
    }
}
