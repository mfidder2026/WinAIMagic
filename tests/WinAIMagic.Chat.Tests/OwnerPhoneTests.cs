using System.Text;
using System.Text.Json.Nodes;
using WinAIMagic.Chat.Share;
using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Chat.Tests;

/// <summary>The owner's own phone (Instellingen → Delen → Je eigen telefoon): over Tailscale, or the PC's own network when that is turned
/// on, with a key of its own.</summary>
public class OwnerPhoneTests : ChatTest
{
    [Fact]
    public void OnlyTailscaleAndThisPcCount()
    {
        foreach (var a in new[] { "100.64.0.1", "100.101.102.103", "100.127.255.254", "127.0.0.1", "::1", "fd7a:115c:a1e0::1a2b", "FD7A:115C:A1E0:AB12::1", "::ffff:100.100.1.2" })
            Assert.True(ShareNetwork.IsTailscaleOrLocal(a), a);
        foreach (var a in new[] { "100.63.255.255", "100.128.0.1", "192.168.1.20", "10.0.0.5", "172.16.0.1", "fe80::1", "fd00::1", "8.8.8.8", "", "?" })
            Assert.False(ShareNetwork.IsTailscaleOrLocal(a), a);
    }

    [Fact]
    public void BothEndsMustBeTailscale()
    {
        Assert.True(ShareNetwork.ViaTailscale("100.70.1.2", "100.80.3.4"));
        Assert.True(ShareNetwork.ViaTailscale("127.0.0.1", "127.0.0.1"));
        Assert.False(ShareNetwork.ViaTailscale("192.168.1.5", "100.80.3.4"));   // a phone on the Wi-Fi
        Assert.False(ShareNetwork.ViaTailscale("100.70.1.2", "192.168.1.10"));   // reached on the Wi-Fi address
        Assert.False(ShareNetwork.ViaTailscale("100.70.1.2", null));   // unknown: refused
    }

    [Fact]
    public void LocalNetworkAddresses()
    {
        foreach (var a in new[] { "192.168.1.20", "10.0.0.5", "10.255.255.255", "172.16.0.1", "172.31.255.254", "169.254.3.4", "fe80::1", "FE80::1c2b:3d4e", "fd00::1", "fc12::5", "::ffff:192.168.0.7" })
            Assert.True(ShareNetwork.IsLocalNetwork(a), a);
        foreach (var a in new[] { "172.15.0.1", "172.32.0.1", "192.169.1.1", "8.8.8.8", "100.70.1.2", "2a02:a46b::1", "127.0.0.1", "", "?", "fd7a:115c:a1e0::1" })
            Assert.False(ShareNetwork.IsLocalNetwork(a), a);
    }

    [Fact]
    public void WiFiOnlyWhenTurnedOn()
    {
        Assert.False(ShareNetwork.OwnerAllowed("192.168.1.5", "192.168.1.10", lan: false));   // off: Tailscale only
        Assert.True(ShareNetwork.OwnerAllowed("192.168.1.5", "192.168.1.10", lan: true));
        Assert.True(ShareNetwork.OwnerAllowed("fe80::1", "fe80::2", lan: true));   // the PC's .local name over IPv6
        Assert.True(ShareNetwork.OwnerAllowed("100.70.1.2", "100.80.3.4", lan: false));   // Tailscale always
        Assert.False(ShareNetwork.OwnerAllowed("84.80.12.3", "192.168.1.10", lan: true));   // the internet, through a router
        Assert.False(ShareNetwork.OwnerAllowed("192.168.1.5", "84.80.12.3", lan: true));   // a public address of the PC
        Assert.False(ShareNetwork.OwnerAllowed("192.168.1.5", null, lan: true));   // unknown: refused
    }

    [Fact]
    public void WhoIsConnectedNow()
    {
        var c = new Connections();
        var t = DateTimeOffset.UtcNow;
        var phone = Connections.PhoneId(Guid.NewGuid());
        Assert.True(c.Saw(phone, "iPhone", PeerKind.Phone, t));   // a new one changes the list
        Assert.False(c.Saw(phone, "iPhone", PeerKind.Phone, t.AddSeconds(8)));   // the next question only moves the time on
        Assert.True(c.Saw("page:abc", "192.168.1.30", PeerKind.Colleague, t.AddSeconds(9)));
        Assert.True(c.Saw("api:192.168.1.40", "192.168.1.40", PeerKind.Program, t.AddSeconds(1)));
        Assert.Equal([PeerKind.Phone, PeerKind.Colleague, PeerKind.Program], c.Connected.Select(p => p.Kind));   // phones first
        Assert.Empty(c.Prune(t.AddSeconds(20)));   // 20 seconds after the last question: still there
        Assert.Equal(["api:192.168.1.40"], c.Prune(t.AddSeconds(21.5)).Select(p => p.Id));
        var gone = c.Prune(t.AddSeconds(30));
        Assert.Equal(new[] { phone, "page:abc" }.Order(), gone.Select(p => p.Id).Order());
        Assert.Equal(t.AddSeconds(8), gone.First(p => p.Id == phone).Last);   // when it was last there
        Assert.Empty(c.Connected);
        c.Saw(phone, "iPhone", PeerKind.Phone, t.AddSeconds(31));
        Assert.True(c.Forget(phone));   // unpaired: gone at once
        Assert.False(c.Forget(phone));
    }

    [Fact]
    public void APhoneIsKnownByItsKeyOnly()
    {
        var token = ShareServer.NewToken();
        Assert.Equal(64, token.Length);
        Assert.All(token, x => Assert.True(char.IsAsciiHexDigit(x)));
        Assert.NotEqual(token, ShareServer.NewToken());
        static OwnerDevice Device(string name, string key) => new(Guid.NewGuid(), name, ShareServer.Hash(key), DateTimeOffset.UtcNow);
        var phone = Device("iPhone", token);
        Assert.NotEqual(token, phone.Hash);   // only the hash is kept
        OwnerDevice[] list = [Device("iPad", ShareServer.NewToken()), phone];
        Assert.Equal(phone.Id, ShareServer.DeviceFor(token, list)?.Id);
        Assert.Null(ShareServer.DeviceFor(ShareServer.NewToken(), list));
        Assert.Null(ShareServer.DeviceFor(phone.Hash.ToUpperInvariant(), list));   // the hash itself is not a key
        Assert.Null(ShareServer.DeviceFor(token[..^1], list));
        Assert.Null(ShareServer.DeviceFor(null, list));
        Assert.Null(ShareServer.DeviceFor(token, []));
        // kept in the settings and read back; something broken there is no phone, not a crash
        Assert.Equal(list, OwnerDevice.Load(OwnerDevice.Save(list)));
        Assert.DoesNotContain(token, OwnerDevice.Save(list));
        Assert.Empty(OwnerDevice.Load("{kapot"));
        Assert.Empty(OwnerDevice.Load(""));
    }

    [Fact]
    public void ThePairingCodeTravelsAfterTheHash()
    {
        var url = ShareServer.PairingUrl("http://100.101.1.2:8090", "ABCD-EFGH-JKMN");
        Assert.Equal("http://100.101.1.2:8090/#pair=ABCD-EFGH-JKMN", url);
        // the QR code reads back as the address, as a phone's camera reads it
        Assert.Equal(url, QrReader.Read(QrCode.Of(url)!.Dark));
    }

    /// <summary>Every version, with the reader below: written from the standard, apart from the generator.</summary>
    [Fact]
    public void AQrCodeReadsBack()
    {
        var versions = new HashSet<int>();
        foreach (var length in new[] { 1, 14, 15, 26, 27, 42, 43, 62, 63, 84, 85, 106, 107, 122, 123, 152, 153, 180, 181, 213 })
        {
            var text = string.Concat(Enumerable.Range(0, length).Select(i => (char)('!' + (i * 37 + length) % 90)));
            var code = QrCode.Of(text)!;
            versions.Add(code.Version);
            Assert.Equal(text, QrReader.Read(code.Dark));
        }
        Assert.Equal(Enumerable.Range(1, 10), versions.Order());
        Assert.Equal("één café", QrReader.Read(QrCode.Of("één café")!.Dark));
        Assert.Null(QrCode.Of(new string('x', 214)));
        // known answers: the correction of "HELLO WORLD" (1-M), and the format and version bits of the standard
        Assert.Equal([196, 35, 39, 119, 235, 215, 231, 226, 93, 23], QrCode.Correction([32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17], 10));
        Assert.Equal(0b101010000010010, QrCode.Format(0));
        Assert.Equal(0b100000011001110, QrCode.Format(5));
        Assert.Equal(0b000111110010010100, QrCode.WithCheck(7, 12, 0x1F25));
    }
}

/// <summary>Reads a QR code of bytes with error correction M from its modules, the way the standard (ISO/IEC 18004) describes it: the
/// format from both places, the mask off, the bits in columns, the blocks apart, and no error in any of them.</summary>
internal static class QrReader
{
    public static string Read(bool[,] dark)
    {
        int size = dark.GetLength(0), version = (size - 17) / 4;
        bool At(int row, int column) => dark[row, column];
        // the three large squares and the timing lines
        foreach (var (r, c) in new[] { (0, 0), (0, size - 7), (size - 7, 0) })
            for (int y = 0; y < 7; y++)
                for (int x = 0; x < 7; x++)
                    Assert.Equal(y is 0 or 6 || x is 0 or 6 || (y is >= 2 and <= 4 && x is >= 2 and <= 4), At(r + y, c + x));
        for (int i = 8; i < size - 8; i++) { Assert.Equal(i % 2 == 0, At(6, i)); Assert.Equal(i % 2 == 0, At(i, 6)); }
        Assert.True(At(size - 8, 8));

        // the format, most significant bit first, in both places
        (int, int)[] first = [(8, 0), (8, 1), (8, 2), (8, 3), (8, 4), (8, 5), (8, 7), (8, 8), (7, 8), (5, 8), (4, 8), (3, 8), (2, 8), (1, 8), (0, 8)];
        var second = Enumerable.Range(0, 7).Select(i => (size - 1 - i, 8)).Concat(Enumerable.Range(0, 8).Select(i => (8, size - 8 + i)));
        int Bits(IEnumerable<(int R, int C)> places) => places.Aggregate(0, (v, p) => v << 1 | (At(p.R, p.C) ? 1 : 0));
        int format = Bits(first);
        Assert.Equal(format, Bits(second));
        format ^= 0b101010000010010;
        Assert.Equal(0, Remainder(format, 0b10100110111, 14));
        Assert.Equal(0, format >> 13);   // correction M
        int mask = format >> 10 & 7;
        if (version >= 7)
        {
            int below = 0, right = 0;
            for (int i = 17; i >= 0; i--)
            {
                below = below << 1 | (At(size - 11 + i % 3, i / 3) ? 1 : 0);
                right = right << 1 | (At(i / 3, size - 11 + i % 3) ? 1 : 0);
            }
            Assert.Equal(below, right);
            Assert.Equal(version, below >> 12);
            Assert.Equal(0, Remainder(below, 0b1111100100101, 17));
        }

        // which modules carry data
        int[] centres = version switch { 1 => [], < 7 => [6, 10 + 4 * version], 7 => [6, 22, 38], 8 => [6, 24, 42], 9 => [6, 26, 46], _ => [6, 28, 50] };
        bool Data(int r, int c)
        {
            if (r == 6 || c == 6) return false;
            if ((r < 9 && c < 9) || (r < 9 && c >= size - 8) || (r >= size - 8 && c < 9)) return false;
            if (version >= 7 && ((r < 6 && c >= size - 11) || (c < 6 && r >= size - 11))) return false;
            foreach (var y in centres)
                foreach (var x in centres)
                    if (!((y, x) == (6, 6) || (y, x) == (6, centres[^1]) || (y, x) == (centres[^1], 6)) && Math.Abs(r - y) <= 2 && Math.Abs(c - x) <= 2) return false;
            return true;
        }
        bool Flip(int i, int j) => mask switch
        {
            0 => (i + j) % 2 == 0, 1 => i % 2 == 0, 2 => j % 3 == 0, 3 => (i + j) % 3 == 0, 4 => (i / 2 + j / 3) % 2 == 0,
            5 => i * j % 2 + i * j % 3 == 0, 6 => (i * j % 2 + i * j % 3) % 2 == 0, _ => ((i + j) % 2 + i * j % 3) % 2 == 0,
        };
        var bits = new List<bool>();
        bool up = true;
        for (int right = size - 1; right > 0; right -= 2)
        {
            if (right == 6) right--;
            foreach (int r in up ? Enumerable.Range(0, size).Reverse() : Enumerable.Range(0, size))
                foreach (int c in new[] { right, right - 1 })
                    if (Data(r, c)) bits.Add(At(r, c) ^ Flip(r, c));
            up = !up;
        }
        var words = bits.Chunk(8).Where(b => b.Length == 8).Select(b => b.Aggregate(0, (v, x) => v << 1 | (x ? 1 : 0))).ToList();

        // per version: blocks of (data) codewords, and the correction codewords each has (table 9 of the standard)
        (int[] Blocks, int Correction) table = version switch
        {
            1 => ([16], 10), 2 => ([28], 16), 3 => ([44], 26), 4 => ([32, 32], 18), 5 => ([43, 43], 24), 6 => ([27, 27, 27, 27], 16),
            7 => ([31, 31, 31, 31], 18), 8 => ([38, 38, 39, 39], 22), 9 => ([36, 36, 36, 37, 37], 22), _ => ([43, 43, 43, 43, 44], 26),
        };
        var blocks = table.Blocks.Select(_ => new List<int>()).ToList();
        int at = 0;
        for (int i = 0; i < table.Blocks.Max(); i++) for (int b = 0; b < blocks.Count; b++) if (i < table.Blocks[b]) blocks[b].Add(words[at++]);
        for (int i = 0; i < table.Correction; i++) foreach (var b in blocks) b.Add(words[at++]);
        Assert.Equal(words.Count, at);
        // a block without errors is zero at every root of its generator
        foreach (var block in blocks)
            for (int root = 0; root < table.Correction; root++)
                Assert.Equal(0, block.Aggregate(0, (v, w) => Multiply(v, Power(root)) ^ w));

        var stream = blocks.SelectMany((b, i) => b.Take(table.Blocks[i])).SelectMany(w => Enumerable.Range(0, 8).Select(i => w >> (7 - i) & 1)).ToList();
        int Take(ref int from, int count) { int v = 0; for (int i = 0; i < count; i++) v = v << 1 | stream[from++]; return v; }
        int place = 0;
        Assert.Equal(4, Take(ref place, 4));   // bytes
        int length = Take(ref place, version < 10 ? 8 : 16);
        var text = new byte[length];
        for (int i = 0; i < length; i++) text[i] = (byte)Take(ref place, 8);
        return Encoding.UTF8.GetString(text);
    }

    private static int Remainder(int value, int divisor, int top)
    {
        int degree = 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)divisor);
        for (int i = top; i >= degree; i--) if ((value >> i & 1) == 1) value ^= divisor << (i - degree);
        return value;
    }

    private static int Power(int n) { int v = 1; for (int i = 0; i < n; i++) v = Multiply(v, 2); return v; }

    private static int Multiply(int a, int b)
    {
        int o = 0;
        for (; b > 0; b >>= 1)
        {
            if ((b & 1) == 1) o ^= a;
            a <<= 1;
            if (a > 255) a ^= 0b100011101;
        }
        return o;
    }
}

/// <summary>The real server, on a free test port, over this PC itself (as Tailscale would reach it).</summary>
public class OwnerPhoneAppTests : ShareTest
{
    private Task<(int Status, JsonObject Json)> Pair(string? code, string name = "iPhone") =>
        Call("POST", "/api/owner/pair", new JsonObject { ["code"] = code, ["name"] = name }, code: null);

    [Fact]
    public async Task APairedPhoneGetsInAndAnUnpairedOneDoesNot()
    {
        Settings.Shared.ShareEnabled = false;
        Settings.Shared.SharePhone = true;
        await Apply();
        Assert.True(Share.Running);
        Assert.Equal(404, (await Call("GET", "/api/info")).Status);   // the phone alone does not open the door for colleagues
        Assert.Equal(404, (await Call("GET", "/v1/models")).Status);
        Assert.Equal(401, (await Pair("ABCD-EFGH-JKMN")).Status);   // no pairing code shown on the PC

        var code = Share.StartPairing().Code;
        var (status, paired) = await Pair(code.ToLowerInvariant());
        Assert.Equal(200, status);
        var key = paired["token"]!.GetValue<string>();
        Assert.Equal(64, key.Length);
        Assert.Equal("iPhone", Share.Devices[^1].Name);
        Assert.NotEqual(key, Share.Devices[^1].Hash);
        Assert.Null(Share.Pairing);   // the code works once
        Assert.Equal(401, (await Pair(code)).Status);
        await OnUi(() => { });
        Assert.Contains(Share.Devices[^1].Hash, Settings.Shared.ShareDevices);
        Assert.DoesNotContain(key, File.ReadAllText(Path.Combine(Paths.AppData, "settings.json")));

        Assert.Empty(Share.Activity.Connected);   // pairing alone is not being connected
        var (ok, info) = await Call("GET", "/api/owner/info", owner: key);
        Assert.Equal(200, ok);
        Assert.True(info["owner"]!.GetValue<bool>());
        Assert.Equal("iPhone", info["device"]!.GetValue<string>());
        Assert.Equal((Connections.PhoneId(Share.Devices[^1].Id), "iPhone"), (Share.Activity.Connected.Single().Id, Share.Activity.Connected.Single().Name));
        var (listed, list) = await Call("GET", "/api/chats", owner: key);
        Assert.Equal(200, listed);
        Assert.NotNull(list["chats"] as JsonArray);
        Assert.Equal(401, (await Call("GET", "/api/owner/info", owner: ShareServer.NewToken())).Status);

        await Apply(s => (s.SharePhone, s.ShareEnabled) = (false, true));
        Assert.Equal(404, (await Call("GET", "/api/owner/info", owner: key)).Status);   // turned off on the PC
        await Apply(s => (s.SharePhone, s.ShareEnabled) = (true, false));

        Assert.Equal(200, (await Call("POST", "/api/owner/unpair", [], owner: key)).Status);
        Assert.Empty(Share.Activity.Connected);   // unpaired: no longer connected
        Assert.Empty(Share.Devices);
        Assert.Equal(401, (await Call("GET", "/api/owner/info", owner: key)).Status);   // an unpaired phone no longer gets in

        // a page left open with its old key asks on: that does not close the door to pairing again
        for (int i = 0; i < 12; i++) await Call("GET", "/api/chats", owner: key);
        Assert.Equal(200, (await Pair(Share.StartPairing().Code)).Status);

        // a colleague's chat page and a program (VS Code, without X-Client) are connected too, after the phone
        await Apply(s => s.ShareEnabled = true);
        Assert.Equal(200, (await Call("GET", "/api/info")).Status);
        Assert.Equal(200, (await Call("GET", "/api/info", client: null)).Status);
        Assert.Equal([PeerKind.Colleague, PeerKind.Program], Share.Activity.Connected.Select(p => p.Kind));
        await OnUi(Share.Stop);
        Assert.Empty(Share.Activity.Connected);   // off: nobody connected
    }

    [Fact]
    public async Task WrongPairingCodesCloseTheDoor()
    {
        Settings.Shared.SharePhone = true;
        await Apply();
        var code = Share.StartPairing().Code;
        for (int i = 0; i < ShareServer.MaxFailures; i++) Assert.Equal(401, (await Pair("AAAA-AAAA-AAAA")).Status);
        Assert.Equal(429, (await Pair(code)).Status);
        Assert.Empty(Share.Devices);
        Assert.NotNull(Share.Pairing);
        await OnUi(Share.CancelPairing);
        Assert.Null(Share.Pairing);
    }

    [Fact]
    public async Task ACodePairsOnePhoneAlsoWhenTwoComeAtOnce()
    {
        Settings.Shared.SharePhone = true;
        await Apply();
        var code = Share.StartPairing().Code;
        var both = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Pair(code, "Telefoon " + i)));
        Assert.Single(both, x => x.Status == 200);
        Assert.Single(Share.Devices);
    }

    /// <summary>The phone sees the owner's conversations, not a colleague's, and may use everything.</summary>
    [Fact]
    public async Task ThePhoneSeesTheOwnersConversationsAndSendsAsOnThePc()
    {
        Settings.Shared.SharePhone = true;
        await Apply();
        var key = (await Pair(Share.StartPairing().Code)).Json["token"]!.GetValue<string>();
        Conversation own = new() { Title = "Van mij" }, theirs = new() { Title = "Van een collega", Web = "other-browser" }, agent = new() { Title = "Agent", StudioLead = Guid.NewGuid() },
            hidden = new() { Title = "Verborgen", Hidden = true };
        for (int i = 0; i < 100; i++) own.Messages.Add(new ChatMessage { Role = i % 2 == 0 ? ChatRole.User : ChatRole.Assistant, Text = "bericht " + i });
        own.Messages[98].Attachments.Add(new Attachment { Filename = "x.jpg", Jpeg = [1, 2, 3] });
        await OnUi(() => Store.Conversations = [own, theirs, agent, hidden]);
        var chats = (await Call("GET", "/api/chats", owner: key)).Json;
        Assert.Equal(["Van mij"], chats["chats"]!.AsArray().Select(c => c!["title"]!.GetValue<string>()));
        Assert.True(chats["folders"]!.GetValue<bool>());
        Assert.Equal(404, (await Call("GET", "/api/chats/" + theirs.Id, owner: key)).Status);
        Assert.Equal(200, (await Call("GET", "/api/chats/" + agent.Id, owner: key)).Status);   // opened from the director's

        // a long conversation comes from its end, pictures by address
        var state = (await Call("GET", "/api/chats/" + own.Id, owner: key)).Json;
        Assert.Equal((60, 40, 100), (state["messages"]!.AsArray().Count, state["earlier"]!.GetValue<int>(), state["total"]!.GetValue<int>()));
        var picture = state["messages"]!.AsArray().Single(m => m!["images"] != null)!["images"]![0]!.GetValue<string>();
        Assert.Equal($"img:{own.Messages[98].Id}:0", picture);
        using (var ask = new HttpRequestMessage(HttpMethod.Get, $"{Address}/api/chats/{own.Id}/image?m={own.Messages[98].Id}&i=0"))
        {
            ask.Headers.Add("X-Owner", key);
            ask.Headers.Add("X-Client", "test-browser-1");
            using var answer = await Http.SendAsync(ask);
            Assert.Equal([1, 2, 3], await answer.Content.ReadAsByteArrayAsync());
        }
        Assert.Equal(404, (await Call("GET", $"/api/chats/{own.Id}/image?m={own.Messages[98].Id}&i=1", owner: key)).Status);
        state = (await Call("GET", $"/api/chats/{own.Id}?after={own.Messages[97].Id}", owner: key)).Json;
        Assert.Equal(2, state["messages"]!.AsArray().Count);
        Assert.Equal(own.Messages[97].Id.ToString(), state["after"]!.GetValue<string>());
        Assert.Equal(100, (await Call("GET", $"/api/chats/{own.Id}?n=500", owner: key)).Json["messages"]!.AsArray().Count);

        // a question while the model works goes with its next step
        Engine.Then(_ => FakeEngine.Slow(["Een ", "lang ", "antwoord."], TimeSpan.FromMilliseconds(300)));
        Engine.Then(_ => FakeEngine.Say("Tweede."));
        var (sent, reply) = await Call("POST", $"/api/chats/{own.Id}/send", new JsonObject { ["text"] = "eerste vraag" }, owner: key);
        Assert.Equal((200, false), (sent, reply["queued"]!.GetValue<bool>()));
        await Until(() => Engine.Requests.Count == 1);
        (sent, reply) = await Call("POST", $"/api/chats/{own.Id}/send", new JsonObject { ["text"] = "en nog iets" }, owner: key);
        Assert.Equal((200, true), (sent, reply["queued"]!.GetValue<bool>()));
        await Until(() => Engine.Requests.Count == 2 && !Chat.IsBusy(own.Id));
        Assert.Equal(["eerste vraag", "Een lang antwoord.", "en nog iets", "Tweede."], own.Messages.Skip(100).Select(m => m.Text));
        Assert.Null(own.Web);

        // a director goes on as the director; what the Studio could not send stays in the conversation
        var asked = new List<(string, Guid)>();
        bool starts = true;
        Share.SendToTeam = (text, _, c) => { asked.Add((text, c.Id)); return Task.FromResult(starts); };
        var director = new Conversation { StudioRole = StudioDefaults.Lead };
        await OnUi(() => Store.Insert(director));
        Assert.Equal(200, (await Call("POST", $"/api/chats/{director.Id}/send", new JsonObject { ["text"] = "ga door" }, owner: key)).Status);
        Assert.Empty(director.Messages);
        starts = false;
        Assert.Equal(200, (await Call("POST", $"/api/chats/{director.Id}/send", new JsonObject { ["text"] = "nog eens" }, owner: key)).Status);
        Assert.Equal([("ga door", director.Id), ("nog eens", director.Id)], asked);
        await Until(() => director.Messages.Count == 2);
        Assert.Equal("nog eens", director.Messages[0].Text);
        Assert.NotNull(director.Messages[1].Error);
        Assert.Equal(2, Engine.Requests.Count);

        // the phone may work in the owner's own folders
        var roots = (await Call("GET", "/api/folders", owner: key)).Json["roots"]!.AsArray();
        Assert.Contains(roots, r => r!["path"]!.GetValue<string>() == Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    [Fact]
    public async Task QuestionsWaitTogetherWhileTheModelLoads()
    {
        Settings.Shared.SharePhone = true;
        await Apply();
        var key = (await Pair(Share.StartPairing().Code)).Json["token"]!.GetValue<string>();
        EngineRuns = false;
        var loading = new TaskCompletionSource<bool>();
        Start = () => loading.Task;
        var id = (await Call("POST", "/api/chats", [], owner: key)).Json["id"]!.GetValue<string>();
        Assert.Equal(200, (await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "een" }, owner: key)).Status);
        var state = (await Call("GET", $"/api/chats/{id}", owner: key)).Json;
        Assert.True(state["busy"]!.GetValue<bool>());   // the page shows the question, and that it waits
        Assert.Equal("een", state["messages"]!.AsArray().Single()!["text"]!.GetValue<string>());
        Assert.Equal(200, (await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "twee" }, owner: key)).Status);
        Engine.Then(_ => FakeEngine.Say("Hier."));
        EngineRuns = true;
        loading.SetResult(true);
        var c = Store.Find(Guid.Parse(id))!;
        await Until(() => c.Messages.Count == 2 && !Chat.IsBusy(c.Id));
        Assert.Equal(["een\n\ntwee", "Hier."], c.Messages.Select(m => m.Text));

        // stopped while it loads: the question stays, nothing is asked
        EngineRuns = false;
        loading = new TaskCompletionSource<bool>();
        await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "drie" }, owner: key);
        await Call("POST", $"/api/chats/{id}/stop", [], owner: key);
        loading.SetResult(true);
        await OnUi(() => { });
        Assert.Equal("drie", c.Messages[^1].Text);
        Assert.Single(Engine.Requests);

        // it cannot load: the page says so
        loading = new TaskCompletionSource<bool>();
        await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "vier" }, owner: key);
        loading.SetResult(false);
        await Until(() => c.Messages[^1].Error != null);
        Assert.Contains("op de pc", (await Call("GET", $"/api/chats/{id}", owner: key)).Json["messages"]!.AsArray()[^1]!["error"]!.GetValue<string>());
    }
}
