using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using Xunit;
using Xunit.Abstractions;

namespace WinAIMagic.Chat.Tests;

public class ConversationSearchTests(ITestOutputHelper output) : ChatTest
{
    private ConversationSearch Index(string name = "s.sqlite") => new(Path.Combine(Root, name));

    private static Conversation Talk(string title, params (ChatRole Role, string Text)[] texts) => new()
    {
        Title = title,
        Messages = [.. texts.Select(t => new ChatMessage { Role = t.Role, Text = t.Text })],
    };

    private static List<ConversationSearch.Source> Sources(IEnumerable<Conversation> list) => [.. list.Select(ConversationSearch.Source.Of).OfType<ConversationSearch.Source>()];

    private static IReadOnlyList<ConversationSearch.Hit> Search(ConversationSearch s, IEnumerable<Conversation> list, string typed)
    {
        s.Update(Sources(list));
        return s.Find(typed);
    }

    [Fact]
    public void FindsWordsInAllConversations()
    {
        using var s = Index();
        var hidden = Talk("Hartslag", (ChatRole.Assistant, "rasterlijn"));
        hidden.Hidden = true;
        var auto = Talk("Auto", (ChatRole.User, "ga door met rasterlijn"));
        auto.Messages[0].Automatic = true;
        List<Conversation> list =
        [
            Talk("C64-demo", (ChatRole.User, "Zet de kleur in $D020 op zwart"), (ChatRole.Assistant, "Een café met een rasterlijn op 100"), (ChatRole.Tool, "rasterlijn uitvoer")),
            Talk("Recept", (ChatRole.User, "Hoe maak ik erwtensoep?"), (ChatRole.Assistant, "Met \"spek\" en rookworst")), hidden, auto,
        ];
        var hits = Search(s, list, "raster");
        Assert.Equal([list[0].Messages[1].Id], hits.Select(h => h.Message));   // half a word; not tools, hidden checks or the app's own notes
        Assert.Contains("\u0002rasterlijn\u0003", hits[0].Snippet);
        Assert.Single(s.Find("cafe"));                                          // without the accent
        Assert.True(s.Find("$d020 zwart")[0].Mine);
        Assert.Empty(s.Find("zwart erwtensoep"));                               // every word in one message
        Assert.Equal((list[1].Id, list[1].Id), (s.Find("recept")[0].Conversation, s.Find("recept")[0].Message));   // a title
        foreach (var odd in new[] { "\"", "spek\" OR text:*", "NEAR(", "-", "*", "a", "", "' ; DROP TABLE texts" }) s.Find(odd);
        Assert.Single(s.Find("spek"));
    }

    [Fact]
    public void FollowsChangesAndForgetsWhatIsDeleted()
    {
        var file = Path.Combine(Root, "s.sqlite");
        using var s = new ConversationSearch(file);
        List<Conversation> list = [Talk("Een", (ChatRole.User, "geheimwoordalfa")), Talk("Twee", (ChatRole.User, "tweede"))];
        Assert.Single(Search(s, list, "geheimwoordalfa"));
        list[1].Messages.Add(new ChatMessage { Role = ChatRole.Assistant, Text = "antwoordbeta" });
        Assert.Single(Search(s, list, "antwoordbeta"));
        s.Remove(list[0].Id);
        Assert.Empty(s.Find("geheimwoordalfa"));
        s.Dispose();
        Assert.Equal(-1, File.ReadAllBytes(file).AsSpan().IndexOf("geheimwoordalfa"u8));   // nor in the file itself
        // a damaged index is made again
        var broken = Path.Combine(Root, "b.sqlite");
        File.WriteAllBytes(broken, [.. Enumerable.Repeat((byte)7, 9000)]);
        using var again = new ConversationSearch(broken);
        Assert.Single(Search(again, list, "tweede"));
    }

    /// <summary>The store's own index: beside the conversations, and a deleted conversation leaves it without a search.</summary>
    [Fact]
    public async Task ADeletedConversationLeavesTheIndex()
    {
        var store = new ConversationStore();
        var c = Talk("Weg", (ChatRole.User, "geheimwoordalfa"));
        store.Insert(c);
        store.Search.Update(store.SearchSources());
        Assert.Single(store.Search.Find("geheimwoordalfa"));
        Assert.True(File.Exists(Path.Combine(Paths.AppData, "conversations.search.sqlite")));
        store.Delete(c.Id);
        await Until(() => store.Search.Find("geheimwoordalfa").Count == 0);
        store.Search.Dispose();
    }

    [Fact]
    public void Speed()
    {
        var words = Enumerable.Range(0, 4000).Select(n => "woord" + n).ToArray();
        var list = Enumerable.Range(0, 300).Select(n => Talk("G" + n, [.. Enumerable.Range(0, 40).Select(m =>
            (m % 2 == 0 ? ChatRole.User : ChatRole.Assistant, string.Join(" ", Enumerable.Range(0, 120).Select(k => words[(n * 31 + m * 17 + k * 7) % 4000]))))])).ToList();
        using var s = Index();
        var sources = Sources(list);
        var clock = Stopwatch.StartNew();
        s.Update(sources);
        var index = clock.Elapsed;
        clock.Restart();
        s.Update(Sources(list));
        var hits = s.Find("woord12 woord19");
        output.WriteLine($"SEARCH 12,000 messages: index {index.TotalSeconds:F2} s, again and a search {clock.Elapsed.TotalMilliseconds:F0} ms, {hits.Count} hits, "
            + $"{new FileInfo(Path.Combine(Root, "s.sqlite")).Length / 1e6:F1} MB");
        Assert.NotEmpty(hits);
        Assert.True(clock.Elapsed.TotalSeconds < 1);
    }

    /// <summary>The SQLite in the app: its version, and that it has FTS5.</summary>
    [Fact]
    public void TheBundledSqliteHasFullTextSearch()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var ask = db.CreateCommand();
        ask.CommandText = "SELECT sqlite_version() || ' ' || sqlite_compileoption_used('ENABLE_FTS5')";
        var said = (string)ask.ExecuteScalar()!;
        output.WriteLine("SQLITE " + said);
        Assert.EndsWith(" 1", said);
    }

    [Fact]
    public void TheRowOfAHit()
    {
        ChatMessage q = new() { Role = ChatRole.User, Text = "v" }, a = new() { Role = ChatRole.Assistant, Text = "a" }, b = new() { Role = ChatRole.Assistant, Text = "b" };
        Assert.Equal(a.Id, ChatItem.Row(b.Id, [q, a, b]));
        Assert.Equal(q.Id, ChatItem.Row(q.Id, [q, a, b]));
        Assert.Null(ChatItem.Row(Guid.NewGuid(), [q, a, b]));
        Assert.Equal([("een ", false), ("twee", true), (" drie vier", false)], ConversationSearch.Marked("een \u0002twee\u0003 drie\nvier"));
    }
}

public class MemoryTests : ChatTest
{
    private readonly string dir;

    public MemoryTests()
    {
        dir = Memory.Folder;
        Directory.CreateDirectory(dir);
    }

    [Fact]
    public void ReadableFiles()
    {
        var a = Memory.Add("De gebruiker schrijft\n  het liefst in KickAssembler.\u202E", conversation: "C64 \"demo\"");
        Assert.Equal("De gebruiker schrijft het liefst in KickAssembler.", a.Text);
        var raw = File.ReadAllText(a.File);
        Assert.StartsWith("---\ndatum: 20", raw);
        Assert.Contains("gesprek: \"C64 'demo'\"", raw);
        Assert.EndsWith("KickAssembler.\n", raw);
        Assert.Equal("de-gebruiker-schrijft-het-liefst-in.md", Path.GetFileName(a.File));
        var b = Memory.Add("De gebruiker schrijft het liefst in ACME.", replaces: a.Name);
        Assert.Equal([b.Text], Memory.All().Select(i => i.Text));
        Assert.True(File.Exists(Path.Combine(dir, "Oud", a.Name + ".md")));   // the old one is kept
        // a file the user wrote, without a header; and one from Notepad, with a mark at its start and Windows line ends
        File.WriteAllText(Path.Combine(dir, "zelf.md"), "Ik woon in Utrecht.\n");
        File.WriteAllText(Path.Combine(dir, "kladblok.md"), "---\r\ndatum: 2026-12-20\r\n---\r\nIk heb een kat.\r\n", new UTF8Encoding(true));
        Assert.Equal([b.Text, "Ik heb een kat.", "Ik woon in Utrecht."], Memory.All().Select(i => i.Text).Order());
        Memory.Add("Iets", replaces: "../../weg");
        Assert.Equal(4, Memory.All().Count);
        // a name Windows keeps for a device
        Assert.Equal("nul-geheugen.md", Path.GetFileName(Memory.Add("Nul").File));
    }

    [Fact]
    public void OnlyTheUsersOwnConversations()
    {
        Assert.True(Memory.BelongsTo(new Conversation()));
        Assert.False(Memory.BelongsTo(new Conversation { Web = "x" }));
        Assert.False(Memory.BelongsTo(new Conversation { Telegram = 1 }));
        Assert.False(Memory.BelongsTo(new Conversation { Task = Guid.NewGuid() }));
        Assert.False(Memory.BelongsTo(new Conversation { StudioLead = Guid.NewGuid() }));
    }

    [Fact]
    public void NothingFromATurnThatReadTheWeb()
    {
        static Memory.Rule Rule(string[][] turns, bool offline = false) => Memory.RuleFor(new Conversation
        {
            Messages = [.. turns.SelectMany(names => new[]
            {
                new ChatMessage { Role = ChatRole.User, Text = "v" },
                new ChatMessage { Role = ChatRole.Assistant, ToolCalls = [.. names.Select(n => new ToolCall(Guid.NewGuid().ToString(), n, "{}"))] },
            })],
        }, offline);
        Assert.Equal(Memory.Rule.Allow, Rule([["remember"]]));
        Assert.Equal(Memory.Rule.Allow, Rule([["list_dir", "write_file", "remember"]]));
        foreach (var web in new[] { "web_search", "fetch_url", "browser_open", "mail_read", "mcp__x__y", "system_read", "run_command" })
        {
            Assert.Equal(Memory.Rule.Refuse, Rule([[web, "remember"]]));
            Assert.Equal(Memory.Rule.Ask, Rule([[web], ["remember"]]));   // in an earlier turn: the user sees it first
        }
        Assert.Equal(Memory.Rule.Ask, Rule([["run_command", "remember"]], offline: true));
        Assert.Equal(Memory.Rule.Ask, Rule([["read_file", "remember"]]));
    }

    [Fact]
    public void NoSecrets()
    {
        foreach (var s in new[] { "Mijn wachtwoord is hunter2", "api key: abc", "sk-abcdefghijklmnopqrstuv", "ghp_abcdefghijklmnopqrstuvwxyz" }) Assert.True(Memory.LooksSecret(s), s);
        foreach (var s in new[] { "De gebruiker houdt van korte antwoorden", "Het project gebruikt tokens van 4 tekens" }) Assert.False(Memory.LooksSecret(s), s);
    }

    [Fact]
    public void OnlyWhatFits()
    {
        var items = Enumerable.Range(0, 40).Select(n => new Memory.Item("n" + n, new string('x', 400), DateTime.UtcNow, dir)).ToList();
        Assert.True(Memory.PromptSection(items).Length <= Memory.MaxPromptCharacters + 1200);
        Assert.Equal("n0", Memory.Fitting(items)[0].Name);
        Assert.True(Memory.Fitting(items).Count < 16);
    }

    /// <summary>What the pane does: the user changes the sentence, and the file keeps its header.</summary>
    [Fact]
    public void AChangedSentenceKeepsItsHeader()
    {
        var a = Memory.Add("Ik heb een kat.", conversation: "Dieren", now: new DateTime(2026, 12, 1));
        Memory.Change(a, "Ik heb\ntwee katten.");
        Assert.Equal("---\ndatum: 2026-12-01\ngesprek: \"Dieren\"\n---\nIk heb twee katten.\n", File.ReadAllText(a.File).Replace("\r\n", "\n"));
        Assert.Equal(["Ik heb twee katten."], Memory.All().Select(i => i.Text));
        File.WriteAllText(Path.Combine(dir, "zelf.md"), "Ik woon in Utrecht.\n");
        Memory.Change(Memory.All().First(i => i.Name == "zelf"), "Ik woon in Breda.");
        Assert.Equal("Ik woon in Breda.\n", File.ReadAllText(Path.Combine(dir, "zelf.md")));
    }

    /// <summary>The start of a prompt that is under way never changes: not by switching the memory on or off, not by a new memory.</summary>
    [Fact]
    public async Task TheStartOfARunningPromptStays()
    {
        var store = new ConversationStore();
        async Task<(string System, List<string> Tools)> Start(Guid id)
        {
            var engine = new FakeEngine(() => FakeEngine.Say("dag"));
            var chat = new ChatClient(engine.Client);
            chat.Send("hoi", [], id, store, Base);
            await chat.Completion;
            var asked = engine.Requests[0];
            return (asked["messages"]![0]!["content"]!.GetValue<string>(),
                [.. (asked["tools"] as JsonArray ?? []).Select(t => t!["function"]!["name"]!.GetValue<string>())]);
        }
        Guid Fresh(params ChatMessage[] messages)
        {
            var c = new Conversation { Messages = [.. messages] };
            store.Insert(c);
            return c.Id;
        }
        Settings.Shared.Memory = false;
        var off = Fresh();
        var before = await Start(off);
        Assert.DoesNotContain("remember", before.Tools);
        Settings.Shared.Memory = true;
        Memory.Add("De gebruiker heet Test.");
        var still = await Start(off);
        Assert.Equal(before.System, still.System);
        Assert.Equal(before.Tools, still.Tools);
        // an old conversation of a version without this
        var old = Fresh(new ChatMessage { Role = ChatRole.User, Text = "hoi" }, new ChatMessage { Role = ChatRole.Assistant, Text = "dag" });
        Assert.DoesNotContain("remember", (await Start(old)).Tools);

        var on = Fresh();
        var with = await Start(on);
        Assert.Contains("De gebruiker heet Test.", with.System);
        Assert.Contains("remember", with.Tools);
        Memory.Add("Nog iets.");
        Settings.Shared.Memory = false;
        var kept = await Start(on);
        Assert.Equal(with.System, kept.System);
        Assert.Equal(with.Tools, kept.Tools);
        // the memory off: a new conversation is as before
        Assert.Equal(before.System, (await Start(Fresh())).System);
        // shared chats never
        Settings.Shared.Memory = true;
        var web = Fresh();
        store.Update(web, c => c.Web = "collega");
        Assert.DoesNotContain("heet Test", (await Start(web)).System);
    }
}
