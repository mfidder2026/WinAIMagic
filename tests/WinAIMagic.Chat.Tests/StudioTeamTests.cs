using System.Text.Json.Nodes;
using WinAIMagic.Core.Support;
using Xunit;
using static WinAIMagic.Chat.Tests.FakeEngine;

namespace WinAIMagic.Chat.Tests;

/// <summary>The Studio's team: starting, reusing, waiting for and stopping agents, the check on their work, attempts on two models and
/// drawing, against stand-ins for the engines. Two of these need git on the PATH.</summary>
public class StudioTeamTests : ChatTest
{
    private static readonly Uri Second = new("http://127.0.0.1:8082");

    private sealed class Host : IStudioHost
    {
        public string TeamModel => "Team";
        public Uri TeamUrl => Base;
        public string? ReviewModel { get; set; } = "Tweede";
        public string? ImageModel { get; set; }
        public int TeamSlots { get; private set; }
        public int ReviewSlots { get; private set; }
        public int Finished;
        public string? TeamProblem { get; set; }
        public string? ReviewProblem { get; set; }
        public Func<string, StudioDrawing>? Drawing { get; set; }
        public Task PrepareTeamAsync(int slots, int reviewSlots, CancellationToken ct) { TeamSlots = slots; return TeamProblem is { } p ? throw new StudioException(p) : Task.CompletedTask; }
        public Task<(Uri, ChatClient.RunEngine)> PrepareReviewAsync(int slots, CancellationToken ct)
        {
            ReviewSlots = slots;
            return ReviewProblem is { } p ? throw new StudioException(p) : Task.FromResult((Second, new ChatClient.RunEngine("Tweede", "qwen", false, 65_536)));
        }
        public void TeamFinished() => Interlocked.Increment(ref Finished);
        public Task<StudioDrawing> DrawAsync(string prompt, long? seed, CancellationToken ct) =>
            Task.FromResult(Drawing?.Invoke(prompt) ?? throw new StudioException("The image model has no room now."));
    }

    private readonly FakeEngine engine = new() { Always = _ => Say("KLAAR: gedaan.") };
    private readonly Host host = new();
    private readonly ConversationStore store = new();
    private readonly ChatClient chat;
    private readonly TeamStudio studio;
    private readonly string folder;

    public StudioTeamTests()
    {
        Settings.Shared.WorkspaceTools = true;
        Settings.Shared.LearnFromChats = false;
        TeamStudio.WaitStep = TimeSpan.FromMilliseconds(20);
        folder = NewFolder("project");
        chat = new ChatClient(engine.Client);
        studio = new TeamStudio(chat, store, host, Path.Combine(Root, "rollen"));
    }

    public override void Dispose()
    {
        TeamStudio.WaitLimit = TimeSpan.FromMinutes(20);
        TeamStudio.WaitStep = TimeSpan.FromSeconds(0.5);
        base.Dispose();
    }

    private async Task<Guid> Start(string brief = "Maak een spel")
    {
        var id = (await studio.StartAsync(folder, brief))!.Value;
        await chat.CompletionOf(id);
        return id;
    }

    private Task<string> Tool(Guid lead, string name, JsonObject? args = null, Guid? from = null) =>
        studio.HandleAsync(new ToolCall("1", name, (args ?? []).ToJsonString()), lead, from ?? lead, default);

    private static JsonObject Task_(string role, string task, bool fresh = false) => new() { ["role"] = role, ["task"] = task, ["fresh"] = fresh };
    private static string LastQuestion(JsonObject request) => request["messages"]!.AsArray().Last(m => m!["role"]!.GetValue<string>() == "user")!["content"]!.ToString();
    private static string System_(JsonObject request) => request["messages"]![0]!["content"]!.ToString();
    private static async Task Git(string dir, params string[] args)
    {
        var r = await GitRunner.RunAsync(dir, ["-c", "user.name=t", "-c", "user.email=t@t", .. args]);
        Assert.True(r.Ok, r.Out);
    }

    [Fact]
    public async Task AProjectIsTheDirectorsConversation()
    {
        var id = await Start();
        var c = store.Find(id)!;
        Assert.Equal(("Studio: project", folder, StudioDefaults.Lead), (c.Title, c.Workspace, c.StudioRole));
        Assert.Equal(id, store.Selection);
        Assert.Equal([id], studio.Projects.Select(p => p.Id));
        Assert.True(chat.IsTrusted(id), "it works on its own, as the setting says");
        // room for four on the team's engine, and for the director, the designer and the reviewer on the second model
        Assert.Equal((4, 3), (host.TeamSlots, host.ReviewSlots));
        Assert.Contains("programmeur (Programmeur, Team)", System_(engine.Requests[0]));
        Assert.Contains("reviewer (Reviewer, Tweede)", System_(engine.Requests[0]));
        Assert.Equal(Second.Port, engine.Urls[0].Port);
        await Until(() => host.Finished > 0);
        Assert.False(studio.Preparing);
        Assert.Null(studio.Problem);
    }

    [Fact]
    public async Task WithoutAnEngineThereIsAReasonAndNoConversation()
    {
        host.TeamProblem = "De engine is gestopt.";
        int before = store.Conversations.Count;
        Assert.Null(await studio.StartAsync(folder, "Maak een spel"));
        Assert.Equal(host.TeamProblem, studio.Problem);
        Assert.Equal(before, store.Conversations.Count);
        Assert.False(studio.Preparing);
    }

    /// <summary>Typed to the director later: it goes on as the director, not as an ordinary chat.</summary>
    [Fact]
    public async Task ATypedMessageKeepsTheRole()
    {
        var lead = await Start();
        Assert.True(await studio.ResumeAsync(lead, "Maak de held blauw"));
        await chat.CompletionOf(lead);
        Assert.Contains("Je bent de regisseur", System_(engine.Requests[^1]));
        Assert.Equal("Maak de held blauw", LastQuestion(engine.Requests[^1]));
        // and to an agent: its own files and its model
        await Tool(lead, StudioTools.Start, new JsonObject { ["role"] = "programmeur", ["task"] = "Schrijf main.asm", ["files"] = new JsonArray("main.asm") });
        await Tool(lead, StudioTools.Wait);
        var agent = studio.Agents(lead).Single();
        Assert.True(await studio.SendToAgentAsync(agent.Id, "Korter graag", []));
        await chat.CompletionOf(agent.Id);
        Assert.Contains("alleen deze bestanden schrijven of wijzigen: main.asm", System_(engine.Requests[^1]));
        Assert.Equal(Base.Port, engine.Urls[^1].Port);
        // not sent: the text stays with the user
        host.TeamProblem = "De engine is gestopt.";
        Assert.False(await studio.ResumeAsync(lead, "Nog iets"));
        Assert.False(await studio.SendToAgentAsync(agent.Id, "Nog iets", []));
    }

    [Fact]
    public async Task AFreeAgentGetsTheNextTask()
    {
        var lead = await Start();
        var said = await Tool(lead, StudioTools.Start, Task_("Programmeur", "Schrijf main.asm"));
        Assert.StartsWith("programmeur-1 (Programmeur, Team) started. It may write: ", said);
        Assert.Contains("## programmeur-1 (programmeur)\nGedaan.", await Tool(lead, StudioTools.Wait));
        Assert.Equal("project · programmeur-1", studio.Agents(lead)[0].Title);
        Assert.True(chat.IsTrusted(studio.Agents(lead)[0].Id));
        // the director stays on top of its agents
        Assert.Equal(lead, store.Conversations[0].Id);
        // fresh too: it finished well
        Assert.StartsWith("programmeur-1 ", await Tool(lead, StudioTools.Start, Task_("programmeur", "Voeg geluid toe", fresh: true)));
        await Tool(lead, StudioTools.Wait);
        Assert.StartsWith("Nieuwe taak; je vorige taak is af. Lees de bestanden opnieuw", LastQuestion(engine.Requests[^1]));
        Assert.Single(studio.Agents(lead));
        // two at the same time are two agents
        engine.Always = _ => Slow(Enumerable.Repeat("x ", 400), TimeSpan.FromMilliseconds(20));
        await Tool(lead, StudioTools.Start, Task_("programmeur", "Duurt lang"));
        Assert.StartsWith("programmeur-2 ", await Tool(lead, StudioTools.Start, Task_("programmeur", "Iets anders")));
        Assert.Contains("still working", await Tool(lead, StudioTools.Start, new JsonObject { ["role"] = "programmeur", ["agent"] = "programmeur-1", ["task"] = "nog iets" }));
        // stopped: free again with a word about the old task, unless a fresh one is asked
        Assert.Contains("is stopped", await Tool(lead, StudioTools.Stop, new JsonObject { ["agent"] = "programmeur-1" }));
        Assert.Contains("is stopped", await Tool(lead, StudioTools.Stop, new JsonObject { ["agent"] = "programmeur-2" }));
        await Until(() => !studio.IsWorking(store.Find(lead)!));
        engine.Always = _ => Say("KLAAR: gedaan.");
        // a fresh one instead of an agent that went wrong
        Assert.StartsWith("programmeur-3 ", await Tool(lead, StudioTools.Start, Task_("programmeur", "Opnieuw", fresh: true)));
        await Tool(lead, StudioTools.Wait);
        Assert.StartsWith("programmeur-1 ", await Tool(lead, StudioTools.Start, new JsonObject { ["agent"] = "programmeur-1", ["role"] = "programmeur", ["task"] = "Ga door" }));
        await Tool(lead, StudioTools.Wait);
        Assert.Equal(["programmeur-1", "programmeur-2", "programmeur-3"], studio.Agents(lead).Select(a => a.StudioAgent));
        // the whole team goes with its director
        store.Delete(lead);
        Assert.DoesNotContain(store.Conversations, c => c.StudioLead == lead);
    }

    [Fact]
    public async Task ARoleThatIsNotThereAndAnEmptyTask()
    {
        var lead = await Start();
        Assert.Contains("programmeur", await Tool(lead, StudioTools.Start, Task_("bakker", "Bak brood")));
        Assert.StartsWith("There is no role regisseur", await Tool(lead, StudioTools.Start, Task_("regisseur", "Leid")));
        Assert.Equal("Give the agent a task.", await Tool(lead, StudioTools.Start, Task_("tester", "")));
        Assert.Equal("No agent is working.", await Tool(lead, StudioTools.Wait));
        Assert.Equal("There is no agent called x.", await Tool(lead, StudioTools.Wait, new JsonObject { ["agents"] = "x" }));
        Assert.Empty(studio.Agents(lead));
    }

    /// <summary>The reviewer works on the second model; when that does not run, on the team's, and the screen says why.</summary>
    [Fact]
    public async Task TheReviewIsOnTheSecondModel()
    {
        var lead = await Start();
        Assert.Contains("reviewer-1 (Reviewer, Tweede)", await Tool(lead, StudioTools.Start, Task_("reviewer", "Lees main.asm na")));
        await Tool(lead, StudioTools.Wait);
        Assert.Equal(Second.Port, engine.Urls[^1].Port);
        Assert.Equal("Tweede", studio.ModelNameOf(studio.Agents(lead)[0]));
        host.ReviewProblem = "De engine is gestopt.";
        Assert.Contains("reviewer-1 (Reviewer, Team)", await Tool(lead, StudioTools.Start, Task_("reviewer", "Nog een keer")));
        await Tool(lead, StudioTools.Wait);
        Assert.Equal(Base.Port, engine.Urls[^1].Port);
        Assert.Equal(host.ReviewProblem, studio.Problem);
        // the user puts the role on the team's model
        studio.SetModel("reviewer", "team");
        Assert.False(studio.Roles.First(r => r.Id == "reviewer").OnReviewModel);
        Assert.Equal("Team", studio.ModelNameOf(studio.Agents(lead)[0]));
    }

    /// <summary>The harness runs the check after an agent that changed something, once per answer.</summary>
    [Fact]
    public async Task TheCheckRunsAfterAnAgentThatChangedFiles()
    {
        var lead = await Start();
        // the first try says at once that it does not hold yet
        var first = await Tool(lead, StudioTools.Check, new JsonObject { ["command"] = "Add-Content runs.log x; if (-not (Test-Path src/main.asm)) { exit 1 }" });
        Assert.StartsWith("The check is set.", first);
        Assert.Contains("FAILED", first);
        int Runs() => File.ReadAllLines(Path.Combine(folder, "runs.log")).Length;
        Assert.Equal(1, Runs());
        await Tool(lead, StudioTools.Start, Task_("programmeur", "Kijk alleen"));
        Assert.DoesNotContain("PASSED", await Tool(lead, StudioTools.Wait));
        Assert.Equal(1, Runs());
        engine.Then(_ => Call("write_file", new JsonObject { ["path"] = "src/main.asm", ["content"] = "rts" }));
        await Tool(lead, StudioTools.Start, Task_("programmeur", "Schrijf src/main.asm"));
        var report = await Tool(lead, StudioTools.Wait);
        Assert.Contains("PASSED", report);
        Assert.Equal(2, Runs());
        // asked again: the same report, not another run
        Assert.Equal(report, await Tool(lead, StudioTools.Wait, new JsonObject { ["agents"] = new JsonArray("programmeur-1") }));
        Assert.Equal(2, Runs());
        Assert.Equal("The check is off.", await Tool(lead, StudioTools.Check, new JsonObject { ["command"] = "" }));
    }

    [Fact]
    public async Task AfterAWhileTheDirectorHearsHowFarItIs()
    {
        var lead = await Start();
        TeamStudio.WaitLimit = TimeSpan.FromMilliseconds(300);
        engine.Always = _ => Slow(Enumerable.Repeat("bezig ", 400), TimeSpan.FromMilliseconds(20));
        await Tool(lead, StudioTools.Start, Task_("tester", "Test alles"));
        var said = await Tool(lead, StudioTools.Wait);
        Assert.StartsWith("Still working after", said);
        Assert.Contains("## tester-1 (1 steps)", said);
        Assert.Contains("stop_agent", said);
        studio.StopAll(lead);
        await Until(() => !studio.IsWorking(store.Find(lead)!));
    }

    [Fact]
    public async Task ALessonForEveryProjectComesFromTheDirector()
    {
        var lead = await Start();
        await Tool(lead, StudioTools.Start, Task_("tester", "Test alles"));
        await Tool(lead, StudioTools.Wait);
        var agent = studio.Agents(lead)[0].Id;
        var everywhere = Path.Combine(Root, "rollen", StudioLessons.FileName);
        Assert.Contains("Only the director", await Tool(lead, StudioTools.Lesson, new JsonObject { ["lesson"] = "Een les van de tester zelf", ["all_projects"] = true }, agent));
        Assert.Equal(["Een les van de tester zelf"], StudioLessons.Read(StudioLessons.In(folder)));
        Assert.Empty(StudioLessons.Read(everywhere));
        await Tool(lead, StudioTools.Lesson, new JsonObject { ["lesson"] = "Een les voor elk project", ["all_projects"] = true });
        Assert.Equal(["Een les voor elk project"], StudioLessons.Read(everywhere));
        Assert.StartsWith("Not added", await Tool(lead, StudioTools.Lesson, new JsonObject { ["lesson"] = "een les voor elk project", ["all_projects"] = true }));
        // both go with the next task
        await Tool(lead, StudioTools.Start, Task_("programmeur", "Schrijf main.asm"));
        await Tool(lead, StudioTools.Wait);
        Assert.Contains("- Een les van de tester zelf\n- Een les voor elk project", LastQuestion(engine.Requests[^1]).Replace("\r", ""));
    }

    /// <summary>Two attempts in copies of their own, the second on the other model; the one that passes the check is kept.</summary>
    [Fact]
    public async Task TwoAttemptsOnTwoModelsAndTheBestIsKept()
    {
        var lead = await Start();
        var attempts = new JsonObject { ["role"] = "programmeur", ["task"] = "Schrijf src/main.asm", ["attempts"] = 2 };
        Assert.Contains("git init", await Tool(lead, StudioTools.Start, attempts));
        File.WriteAllText(Path.Combine(folder, "README.md"), "spel\n");
        await Git(folder, "init", "-q");
        await Git(folder, "add", "-A");
        await Git(folder, "commit", "-qm", "start");
        studio.SetCheck("if ((Get-Content src/main.asm) -ne 'goed') { exit 1 }", lead);
        // the attempt on the second model gets it right
        engine.Always = r =>
        {
            bool second = engine.Urls[^1].Port == Second.Port;
            return r["messages"]!.AsArray()[^1]!["role"]!.GetValue<string>() == "tool" ? Say("KLAAR: geschreven.")
                : Call("write_file", new JsonObject { ["path"] = "src/main.asm", ["content"] = second ? "goed" : "fout" });
        };
        var started = await Tool(lead, StudioTools.Start, attempts);
        Assert.Contains("programmeur-1a on Team, programmeur-1b on Tweede", started);
        var copies = studio.Agents(lead).Select(a => a.Workspace!).ToList();
        Assert.All(copies, c => Assert.StartsWith(Paths.StudioAttempts, c));
        var report = await Tool(lead, StudioTools.Wait);
        Assert.Contains("only programmeur-1b passed the check", report);
        Assert.False(File.Exists(Path.Combine(folder, "src", "main.asm")), "the project itself is untouched until one is chosen");
        Assert.Contains("is not an attempt", await Tool(lead, StudioTools.Choose, new JsonObject { ["agent"] = "programmeur-9" }));
        var chosen = await Tool(lead, StudioTools.Choose, new JsonObject { ["agent"] = "programmeur-1b" });
        Assert.Contains("programmeur-1b is merged", chosen);
        Assert.Contains("PASSED", chosen);
        Assert.Equal("goed", File.ReadAllText(Path.Combine(folder, "src", "main.asm")).Trim());
        Assert.Equal(["dropped", "chosen"], studio.Agents(lead).Select(a => a.StudioOutcome));
        Assert.All(studio.Agents(lead), a => Assert.Equal(folder, a.Workspace));
        Assert.All(copies, c => Assert.False(Directory.Exists(c)));
        Assert.Contains("was not chosen", await Tool(lead, StudioTools.Start, new JsonObject { ["role"] = "programmeur", ["agent"] = "programmeur-1a", ["task"] = "Ga door" }));
        // an attempt is no free agent; the chosen one goes on when it is named, on its own model
        engine.Always = _ => Say("KLAAR: gedaan.");
        Assert.StartsWith("programmeur-2 ", await Tool(lead, StudioTools.Start, Task_("programmeur", "Iets nieuws")));
        Assert.StartsWith("programmeur-1b (Programmeur, Tweede)", await Tool(lead, StudioTools.Start, new JsonObject { ["role"] = "programmeur", ["agent"] = "programmeur-1b", ["task"] = "Ga door" }));
        await Tool(lead, StudioTools.Wait);
    }

    [Fact]
    public async Task AnAgentDrawsASprite()
    {
        var lead = await Start();
        await Tool(lead, StudioTools.Start, Task_("vormgever", "Teken de held"));
        await Tool(lead, StudioTools.Wait);
        var agent = studio.Agents(lead)[0].Id;
        var args = new JsonObject { ["description"] = "a small knight", ["path"] = "gfx/held.png", ["sprite"] = "c64-multicolor", ["seed"] = 7 };
        WorkspaceTools.Current = folder;
        Assert.Contains("no image model", await Tool(lead, StudioTools.Draw, args, agent));
        host.ImageModel = "FLUX";
        Assert.Contains("designer's work", await Tool(lead, StudioTools.Draw, args));
        Assert.Equal("The image model has no room now.", await Tool(lead, StudioTools.Draw, args, agent));
        string? prompt = null;
        host.Drawing = p => { prompt = p; return new StudioDrawing(Path.Combine(AppContext.BaseDirectory, "Fixtures", "flux-hero.png"), 7, 12.4); };
        var said = await Tool(lead, StudioTools.Draw, args, agent);
        Assert.StartsWith("Drawn in 12 s (seed 7): ", said);
        Assert.Contains("Sprite (12 x 21, c64-multicolor)", said);
        Assert.Equal(SpriteConverter.Prompt("a small knight", SpriteFormat.C64Multicolor), prompt);
        foreach (var f in new[] { "held.png", "held-sprite.png", "held-sprite.txt" }) Assert.True(File.Exists(Path.Combine(folder, "gfx", f)), f);
        var bytes = File.ReadAllText(Path.Combine(folder, "gfx", "held-sprite.txt"));
        Assert.Equal(63, bytes[bytes.IndexOf("bytes (3 per row):", StringComparison.Ordinal)..].Count(ch => ch == '$'));
        Assert.Contains("Unknown sprite format", await Tool(lead, StudioTools.Draw, new JsonObject { ["description"] = "x", ["path"] = "a.png", ["sprite"] = "amiga" }, agent));
        Assert.StartsWith("Cannot write", await Tool(lead, StudioTools.Draw, new JsonObject { ["description"] = "x", ["path"] = "..\\..\\a.png" }, agent));
    }
}
