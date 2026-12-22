using System.Text.Json.Nodes;
using WinAIMagic.Core.Support;
using Xunit;
using static WinAIMagic.Chat.Tests.FakeEngine;

namespace WinAIMagic.Chat.Tests;

/// <summary>The Studio's roles, what they may write, and the model gate with several slots. The names follow the Mac's tests.</summary>
public class StudioRoleTests : ChatTest
{
    private static StudioRole Role(string id) => StudioDefaults.Roles.First(r => r.Id == id);
    private static ToolCall Call(string tool, JsonObject args) => new("1", tool, args.ToJsonString());

    /// <summary>The director writes notes, never code: in a long project on the Mac it repaired the code itself for 75 minutes.</summary>
    [Fact]
    public void TheDirectorWritesNoCode()
    {
        var lead = Role(StudioDefaults.Lead);
        var run = new StudioRun(lead, Guid.NewGuid(), true);
        WorkspaceTools.Current = NewFolder("lead");
        ToolCall File(string tool, string path) => Call(tool, new JsonObject { ["path"] = path, ["content"] = "x" });
        Assert.NotNull(run.Refusal(File("write_file", "main.asm")));
        Assert.NotNull(run.Refusal(File("edit_file", "tools/mkmap.py")));
        Assert.Null(run.Refusal(File("write_file", "DESIGN.md")));
        Assert.Null(run.Refusal(File("read_file", "main.asm")));
        Assert.NotNull(run.Refusal(Call("run_command", new JsonObject { ["command"] = "Set-Content main.asm 'x'" })));
        Assert.Null(run.Refusal(Call("run_command", new JsonObject { ["command"] = "git status" })));
        Assert.Contains("iets meet aan het draaiende programma", lead.Prompt);
        Assert.Contains("pas door als je hem zelf in de huidige code hebt gelezen of nagemeten", lead.Prompt);
    }

    /// <summary>An agent cut off for length three times without writing a file stops: it goes in circles.</summary>
    [Fact]
    public void AnAgentCutOffThreeTimesStops() => Assert.Equal(3, ChatClient.MaxCutOffs);

    /// <summary>The director's shell may build, run and read, but not change code in place.</summary>
    [Fact]
    public void TheDirectorsShellChangesNoCode()
    {
        foreach (var c in new[]
        {
            "sed -i 's/lda #0$/lda scrollAcc/' main.asm", "perl -pi -e 's/a/b/' main.asm", "Set-Content -Path main.asm -Value $x",
            "(Get-Content main.asm) -replace 'a','b' | Set-Content main.asm", "Get-Content a | Out-File -Encoding utf8 main.asm",
            "python gen.py >> figuren.asm", "'x' > src\\main.c", "\"x\" | Tee-Object main.asm", "Add-Content -LiteralPath 'main.asm' 'x'",
            "[IO.File]::WriteAllText('main.asm', $t)",
        })
            Assert.True(StudioRole.LeadEditsCode(c), c);
        foreach (var c in new[]
        {
            ".\\build.ps1 main.asm 2>&1 | Select-Object -Last 3", "Get-Content main.asm -TotalCount 302", "git diff main.asm > $null",
            "python \"$r\" build\\main.prg --shot build\\x.png > $env:TEMP\\run.txt 2>&1", "git log --oneline > notes.txt",
            "Select-String x main.asm 2> err.log", "if ($a -gt 3) { 'ok' }", "Set-Content PLAN.md 'ronde 1'", "$x = $a.Where{ $_ -ge 2 }",
        })
            Assert.False(StudioRole.LeadEditsCode(c), c);
    }

    [Fact]
    public void ARoleFileReadsBack()
    {
        var r = new StudioRole("tester", "Tester", "team", ["tests/*", "TESTREPORT.md"], "speelt het", "Je bent de tester.\nTweede regel.");
        foreach (var text in new[] { r.FileText, r.FileText.Replace("\n", "\r\n") })
        {
            var back = StudioRole.Parse(text, "x")!;
            Assert.Equal((r.Id, r.Title, r.Model, r.Summary, r.Prompt), (back.Id, back.Title, back.Model, back.Summary, back.Prompt));
            Assert.Equal(r.Writes, back.Writes);
        }
        Assert.Null(StudioRole.Parse("geen voorwerk", "x"));
    }

    [Fact]
    public void WhatARoleMayWrite()
    {
        var r = new StudioRole("graphics", "", "team", ["assets/*", "src/gfx*"], "", "");
        Assert.True(r.Allows("assets/sprites/ship.bin"), "* goes into folders");
        Assert.True(r.Allows("assets\\sprites\\ship.bin"), "and Windows' own separator");
        Assert.True(r.Allows("./src/gfx.asm"));
        Assert.False(r.Allows("src/main.asm"));
        Assert.False(r.Allows("DESIGN.md"));
        Assert.True(new StudioRole("a", "", "team", [], "", "").Allows("anything"));
    }

    [Fact]
    public void TheDefaultsAreWrittenOnceAndTheUsersChangeStays()
    {
        var dir = NewFolder("studio");
        var first = StudioRoles.Load(dir);
        Assert.Equal(StudioDefaults.Roles.Select(r => r.Id), first.Select(r => r.Id));
        Assert.Equal("review", first.First(r => r.Id == "reviewer").Model);
        // the user gives the programmer the review model and adds a role
        var file = Path.Combine(dir, "programmeur.md");
        File.WriteAllText(file, File.ReadAllText(file).Replace("model: team", "model: review"));
        File.WriteAllText(Path.Combine(dir, "muzikant.md"), "---\nname: muzikant\ntitle: Muzikant\nmodel: team\nwrites: music/*\nsummary: muziek\n---\nJe maakt muziek.\n");
        var again = StudioRoles.Load(dir);
        Assert.Equal("review", again.First(r => r.Id == "programmeur").Model);
        Assert.Equal("muzikant", again[^1].Id);
        Assert.Equal(["music/*"], again[^1].Writes);
    }

    [Fact]
    public void ANewerDefaultReplacesOnlyAnUnchangedRole()
    {
        var dir = NewFolder("studio");
        StudioRoles.Load(dir);
        // as if an older app wrote these: the file and the app's copy say "oud"
        foreach (var id in new[] { "tester", "reviewer" })
        {
            var old = $"---\nname: {id}\ntitle: Oud\nmodel: team\nwrites:\nsummary: oud\n---\nOude tekst.\n";
            File.WriteAllText(Path.Combine(dir, id + ".md"), old);
            File.WriteAllText(Path.Combine(dir, ".standaard", id + ".md"), old);
        }
        // the user changed the reviewer
        File.WriteAllText(Path.Combine(dir, "reviewer.md"), "---\nname: reviewer\ntitle: Mijn reviewer\nmodel: review\nwrites: REVIEW.md\nsummary: eigen\n---\nMijn tekst.\n");
        var roles = StudioRoles.Load(dir);
        Assert.Equal(StudioDefaults.Roles.First(r => r.Id == "tester").Prompt, roles.First(r => r.Id == "tester").Prompt);
        Assert.Equal("Mijn tekst.", roles.First(r => r.Id == "reviewer").Prompt);
    }

    /// <summary>The Studio makes any kind of project: no role names a platform; the tools come from a skill that fits.</summary>
    [Fact]
    public void EveryRoleFindsItsToolsInASkillAndNamesNoPlatform()
    {
        foreach (var r in StudioDefaults.Roles)
        {
            Assert.Contains("use_skill", r.Prompt);
            // "c64-ontwikkelaar" is an example of a role of the user's own, "C64" would be a platform
            foreach (var word in new[] { "Commodore", "C64", "VICE", "Kick Assembler", "6502", "$02a7" })
                Assert.False(r.Prompt.Contains(word) || r.Summary.Contains(word) || r.Title.Contains(word), $"{r.Id}: {word}");
        }
    }

    /// <summary>The old default graphics role goes when it is unchanged, and stays as the user's own role when they changed it.</summary>
    [Fact]
    public void ARetiredRoleGoesOnlyWhenUnchanged()
    {
        foreach (var changed in new[] { false, true })
        {
            var dir = NewFolder("studio-" + changed);
            Directory.CreateDirectory(Path.Combine(dir, ".standaard"));
            const string old = "---\nname: graphics\ntitle: Graphics\nmodel: team\nwrites: gfx/*\nsummary: oud\n---\nOude tekst.\n";
            File.WriteAllText(Path.Combine(dir, "graphics.md"), changed ? old + "Mijn regel.\n" : old);
            File.WriteAllText(Path.Combine(dir, ".standaard", "graphics.md"), old);
            var roles = StudioRoles.Load(dir);
            Assert.Equal(changed, roles.Any(r => r.Id == "graphics"));
            Assert.Contains(roles, r => r.Id == "vormgever");
        }
    }

    [Fact]
    public async Task TheGateLetsAsManyInAsItHasSlots()
    {
        var gate = new ModelGate { Capacity = 2 };
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
        Assert.True(await gate.AcquireAsync(a, default));
        Assert.True(await gate.AcquireAsync(b, default));
        var third = gate.AcquireAsync(c, default);
        Assert.Equal([c], gate.Waiting);
        Assert.False(third.IsCompleted);
        gate.Release(b);
        Assert.True(await third.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(new[] { a, c }.Order(), gate.Holders.Order());
        gate.Release(a);
        gate.Release(c);
        Assert.Null(gate.Holder);
    }

    /// <summary>An agent can go round in circles for hours: the director hears after a while how far it is, and can stop it.</summary>
    [Fact]
    public void TheDirectorCanStopAStuckAgent()
    {
        Assert.Contains(StudioTools.Stop, StudioTools.Names);
        var names = StudioTools.Definitions.Select(d => d["function"]!["name"]!.GetValue<string>()).ToHashSet();
        // draw_image is the agents' own, not the director's
        Assert.True(names.SetEquals(StudioTools.Names.Except([StudioTools.Draw])));
        Assert.Contains("stop_agent", Role(StudioDefaults.Lead).Prompt);
    }

    [Fact]
    public void OnlyTheDirectorGetsTheStudioTools()
    {
        Settings.Shared.WorkspaceTools = true;
        var roles = StudioDefaults.Roles;
        var lead = new StudioRun(roles[0], Guid.NewGuid(), true) { Team = [.. roles.Skip(1)] };
        var agent = new StudioRun(roles[2], Guid.NewGuid(), false);
        static HashSet<string> Studio(StudioRun? run)
        {
            ChatClient.runStudio.Value = run;
            try { return [.. new ChatClient(new FakeEngine().Client).RunTools().Select(t => t!["function"]!["name"]!.GetValue<string>()).Where(StudioTools.Names.Contains)]; }
            finally { ChatClient.runStudio.Value = null; }
        }
        Assert.True(Studio(lead).SetEquals(StudioTools.Names.Except([StudioTools.Draw])), "the director hands drawing to the designer");
        // an agent has only add_lesson of the Studio's tools: the lessons come from everyone; and draw_image when there is an image model
        Assert.Equal([StudioTools.Lesson], Studio(agent));
        Assert.True(Studio(agent with { ImageModel = "FLUX.2 Klein 4B" }).SetEquals(StudioTools.AgentNames));
        Assert.Empty(Studio(null));
        Assert.Contains("draw_image", (lead with { ImageModel = "FLUX.2 Klein 4B" }).PromptSection);   // the director knows the team can draw
        Assert.DoesNotContain("draw_image", lead.PromptSection);
        Assert.Contains("programmeur", lead.PromptSection);   // the director knows its team
        Assert.Contains("src/*", agent.PromptSection);   // an agent knows what it may write
    }
}

/// <summary>The director and an agent against a stand-in for the engine.</summary>
public class StudioRunTests : ChatTest
{
    private sealed class FakeStudio : IStudioHandling
    {
        public List<string> Calls { get; } = [];
        public Task<string> HandleAsync(ToolCall call, Guid lead, Guid from, CancellationToken ct)
        {
            lock (Calls) Calls.Add(call.Name);
            return Task.FromResult(call.Name == StudioTools.Start ? "programmeur-1 started." : "## programmeur-1\nKLAAR: src/main.asm geschreven.");
        }
    }

    [Fact]
    public async Task TheDirectorHandsWorkOutAndWaits()
    {
        Settings.Shared.WorkspaceTools = true;
        Settings.Shared.LearnFromChats = false;
        var engine = new FakeEngine(
            () => Call(StudioTools.Start, new JsonObject { ["role"] = "programmeur", ["task"] = "Schrijf src/main.asm." }),
            () => Call(StudioTools.Wait, new JsonObject(), id: "call_2"),
            () => Say("KLAAR: het spel is geschreven."));
        var store = new ConversationStore();
        var id = store.Conversations[0].Id;
        store.Update(id, c => c.Workspace = NewFolder("project"));
        var studio = new FakeStudio();
        var chat = new ChatClient(engine.Client) { Studio = studio };
        var roles = StudioDefaults.Roles;
        chat.Send("Maak een spel", [], id, store, Base, studio: new StudioRun(roles[0], id, true) { Team = [.. roles.Skip(1)] });
        await chat.CompletionOf(id);
        Assert.Equal([StudioTools.Start, StudioTools.Wait], studio.Calls);
        Assert.Contains("geschreven", store.Find(id)!.Messages.Last(m => m.Role == ChatRole.Assistant && m.Text.Length > 0).Text);
        // the director's role is in its system prompt
        Assert.Contains("Je bent de regisseur", engine.Requests[0]["messages"]![0]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task AnAgentWritesOnlyItsOwnFiles()
    {
        Settings.Shared.WorkspaceTools = true;
        Settings.Shared.RightWrite = "allow";
        Settings.Shared.LearnFromChats = false;
        // the model writes x.txt, which is not the programmer's
        var engine = new FakeEngine(
            () => Call("write_file", new JsonObject { ["path"] = "x.txt", ["content"] = "hallo" }),
            () => Say("KLAAR"));
        var store = new ConversationStore();
        var id = store.Conversations[0].Id;
        var dir = NewFolder("project");
        store.Update(id, c => c.Workspace = dir);
        var chat = new ChatClient(engine.Client);
        chat.Send("Schrijf", [], id, store, Base, studio: new StudioRun(StudioDefaults.Roles.First(r => r.Id == "programmeur"), Guid.NewGuid(), false));
        await chat.CompletionOf(id);
        Assert.False(File.Exists(Path.Combine(dir, "x.txt")));
        Assert.Contains("may only write", store.Find(id)!.Messages.First(m => m.Role == ChatRole.Tool).Text);
    }
}
