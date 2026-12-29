using System.Diagnostics;
using System.Text.Json.Nodes;
using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Chat.Tests;

/// <summary>The start of a new conversation (instructions and tools) is read once and kept (SlotKeeper.StartOf), so a first question
/// does not wait for it again, also after a restart. Against the Mac's stand-in for the engine.</summary>
public sealed class KeptStartTests : ChatTest
{
    private const string Key = "model-c65536-v1-s0";
    private readonly Process server;
    private readonly int port;
    private readonly string dir;

    public KeptStartTests()
    {
        dir = NewFolder("start");
        port = McpFixtures.FreePort();
        var psi = new ProcessStartInfo(McpFixtures.Python) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-I", McpFixtures.Script("fake_engine.py"), port.ToString(), dir }) psi.ArgumentList.Add(a);
        server = Process.Start(psi)!;
        Assert.Contains("READY", server.StandardOutput.ReadLine());
        Settings.Shared.KeepEngineMemory = true;
        Settings.Shared.LearnFromChats = false;
        Settings.Shared.Workspace = "";
    }

    public override void Dispose()
    {
        try { server.Kill(true); } catch (InvalidOperationException) { }
        server.Dispose();
        base.Dispose();
    }

    private Uri Url => new($"http://127.0.0.1:{port}");

    private SlotKeeper Keeper()
    {
        var k = new SlotKeeper(dir);
        k.Started(Url, Key);
        return k;
    }

    private static (ConversationStore Store, List<Guid> Ids) Store(int n)
    {
        var s = new ConversationStore();
        var ids = new List<Guid>();
        for (int i = 0; i < n; i++)
        {
            var c = new Conversation();
            s.Insert(c);
            ids.Add(c.Id);
        }
        return (s, ids);
    }

    private async Task Ask(ChatClient c, ConversationStore s, Guid id, string text = "hallo")
    {
        c.Send(text, [], id, s, Url);
        await Until(() => !c.IsBusy(id));
    }

    private static string Id(Guid g) => g.ToString("D").ToUpperInvariant();
    private Task Rest(ChatClient c, SlotKeeper k, string last) => Until(() => k.Log.Contains(last) && c.Gate(Url).Holder == null);

    /// <summary>Right after loading the start is read and kept; the first question of a new conversation gets it back. The start worked
    /// out beforehand must be the very start of that question, else it is of no use.</summary>
    [Fact]
    public async Task TheStartReadAfterLoadingFitsTheFirstQuestion()
    {
        // with everything that is in the prompt of a new conversation
        Settings.Shared.Skills = Settings.Shared.AppTools = Settings.Shared.SystemManagement = Settings.Shared.Memory = true;
        var (s, ids) = Store(2);
        var keeper = Keeper();
        var c = new ChatClient { Tasks = new TaskStore() };
        c.PrepareStart(Url);
        await Rest(c, keeper, "save start");
        Assert.Equal(["save start"], keeper.Log);
        await Ask(c, s, ids[0]);
        Assert.Equal(["save start", "restore start", "save " + Id(ids[0])], keeper.Log);
        // the next question of that conversation uses its own state, a new conversation the start again
        await Ask(c, s, ids[0], "verder");
        await Ask(c, s, ids[1]);
        Assert.Equal(2, keeper.Log.Count(l => l == "restore start"));

        // the engine started again: nothing is read, the kept start comes back
        keeper.Stopped();
        var again = Keeper();
        var (s2, ids2) = Store(1);
        var c2 = new ChatClient { Tasks = new TaskStore() };
        c2.PrepareStart(Url);
        await Task.Delay(500);
        Assert.Empty(again.Log);     // kept already
        await Ask(c2, s2, ids2[0]);
        Assert.Equal("restore start", again.Log[0]);
        GC.KeepAlive(again);
    }

    /// <summary>A start nobody read beforehand (another folder, other tools) is kept after the first answer, and the conversation that
    /// was in the engine is saved first.</summary>
    [Fact]
    public async Task AStartThatIsNotThereYetIsKeptAfterTheAnswer()
    {
        var (s, ids) = Store(2);
        var keeper = Keeper();
        var c = new ChatClient();
        await Ask(c, s, ids[0]);
        await Rest(c, keeper, "save start");
        var a = Id(ids[0]);
        Assert.Equal(["save " + a, "save start"], keeper.Log);
        await Ask(c, s, ids[0], "verder");
        Assert.Equal(["restore " + a, "save " + a], keeper.Log.TakeLast(2));     // the conversation comes back from its own file
        await Ask(c, s, ids[1]);
        Assert.Contains("restore start", keeper.Log);
    }

    /// <summary>Another setting that changes the instructions or the tools is another start; the question itself is not part of it.</summary>
    [Fact]
    public void TheStartFollowsTheInstructionsNotTheQuestion()
    {
        static SlotKeeper.StartOf Start(string system, string question, bool thinking = true) => ChatClient.PromptStart(new JsonObject
        {
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = system }, new JsonObject { ["role"] = "user", ["content"] = question }),
            ["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = thinking },
            ["temperature"] = 0.5,
        })!;
        var a = Start("regels", "hoe laat is het");
        Assert.Equal(a, Start("regels", "iets anders"));
        Assert.NotEqual(a.Id, Start("andere regels", "hoe laat is het").Id);
        Assert.NotEqual(a.Id, Start("regels", "hoe laat is het", false).Id);
        Assert.DoesNotContain("hoe laat", a.Body);     // no question of the user in it
        Assert.Null(ChatClient.PromptStart(new JsonObject { ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "hoi" }) }));
    }

    /// <summary>On a slow pc the start takes a while: another conversation that wants the model gets it at once, and the start is read
    /// another time. A first question with the same start waits for it, because it would read the same.</summary>
    [Fact]
    public async Task AnotherQuestionDoesNotWaitForTheStart()
    {
        var (s, ids) = Store(1);
        s.Update(ids[0], x => x.Messages.AddRange([new ChatMessage { Role = ChatRole.User, Text = "hoi" }, new ChatMessage { Role = ChatRole.Assistant, Text = "Hallo." }]));
        var keeper = Keeper();
        var c = new ChatClient();
        var began = false;
        c.Gate(Url).Changed += () => began |= c.Gate(Url).Holder == ChatClient.StartOwner;
        c.PrepareStart(Url);
        await Until(() => began);
        await Ask(c, s, ids[0], "verder");
        Assert.Equal("save " + Id(ids[0]), keeper.Log[0]);
        await Rest(c, keeper, "save start");     // after the answer after all
        Assert.Equal(2, keeper.Log.Count);
    }

    /// <summary>The setting off: nothing is read beforehand and nothing is kept.</summary>
    [Fact]
    public async Task NothingIsKeptWithTheSettingOff()
    {
        Settings.Shared.KeepEngineMemory = false;
        var (s, ids) = Store(1);
        var keeper = Keeper();
        var c = new ChatClient();
        c.PrepareStart(Url);
        await Ask(c, s, ids[0]);
        await Task.Delay(300);
        Assert.Empty(keeper.Log);
        Assert.Empty(Directory.GetFiles(dir, "*.bin"));
    }

    /// <summary>Only the newest starts stay, none older than a week; conversations are not touched by that.</summary>
    [Fact]
    public void OldStartsGo()
    {
        var keeper = new SlotKeeper(dir);
        void Put(string name, double daysAgo)
        {
            var f = Path.Combine(dir, name);
            File.WriteAllBytes(f, new byte[10]);
            File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-daysAgo));
        }
        for (int i = 0; i < 8; i++) Put(SlotKeeper.StartName("m", $"s{i}"), i * 0.1);
        Put(SlotKeeper.StartName("m", "oud"), 8);
        var conversation = SlotKeeper.FileName("m", Guid.NewGuid());
        Put(conversation, 30);
        keeper.Prune(1_000_000);
        var left = Directory.GetFiles(dir, "*.bin").Select(Path.GetFileName).ToList();
        Assert.Equal(Enumerable.Range(0, 6).Select(i => SlotKeeper.StartName("m", $"s{i}")), left.Where(n => n!.Contains("--start-")).Order());
        Assert.Contains(conversation, left);
    }
}
