using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Chat.Tests;

/// <summary>The Studio's harness: lessons, the fixed check, attempts in git worktrees and the board the screen reads. The names follow the
/// Mac's tests. The git tests need git on the PATH.</summary>
public class StudioHarnessTests : ChatTest
{
    [Fact]
    public void LessonsAreAddedOnceAndGoWithATask()
    {
        var dir = NewFolder("project");
        var global = Path.Combine(Root, "global", "LESSONS.md");
        var file = StudioLessons.In(dir);
        const string lesson = "lda HEART_CHAR zonder # leest zero page, niet het teken: schrijf lda #HEART_CHAR";
        Assert.True(StudioLessons.Add(lesson, "reviewer-1", file, "Lessen"));
        Assert.False(StudioLessons.Add(lesson.Replace("lda HEART", "LDA HEART"), "tester-1", file, "Lessen"), "the same lesson twice");
        Assert.False(StudioLessons.Add("kort", "x", file, "Lessen"), "too short to be a lesson");
        Assert.True(StudioLessons.Add("Kick Assembler schrijft .byte, niet !byte", "regisseur", global, "Alles"));
        Assert.Equal([lesson], StudioLessons.Read(file));   // read without the agent's name
        Assert.Contains("_(reviewer-1)_", File.ReadAllText(file));
        var task = StudioLessons.ForTask(dir, global);
        Assert.Contains("HEART_CHAR", task);
        Assert.Contains(".byte", task);
        Assert.Equal("", StudioLessons.ForTask(NewFolder("empty"), Path.Combine(Root, "none.md")));
    }

    [Fact]
    public async Task TheCheckPassesOnlyOnExitCodeZero()
    {
        var dir = NewFolder("project");
        var ok = await StudioCheck.RunAsync("'gebouwd'", dir);
        Assert.True(ok.Passed, ok.Output);
        var bad = await StudioCheck.RunAsync("[Console]::Error.WriteLine('fout: label ontbreekt'); exit 2", dir);
        Assert.False(bad.Passed);
        Assert.Contains("label ontbreekt", bad.Output);
        Assert.Contains("FAILED", StudioCheck.Report(bad, ".\\build.ps1"));
        Assert.DoesNotContain("```", StudioCheck.Report(ok, ".\\build.ps1"));   // a passed check needs no output
    }

    private static async Task<string> Git(string dir, params string[] args)
    {
        var r = await GitRunner.RunAsync(dir, ["-c", "user.name=t", "-c", "user.email=t@t", .. args]);
        Assert.True(r.Ok, r.Out);
        return r.Out;
    }

    [Fact]
    public async Task TheBoardReadsDesignTestReportAndGit()
    {
        const string design = """
            # Ontwerp
            ## Klaar als
            1. `./build.ps1` bouwt zonder fouten
            2. **De speler** loopt naar rechts met --joy right
            3) Het scherm toont 3 harten
            ## Rondes
            1. Iets anders
            """;
        var checks = StudioBoard.ChecksIn(design);
        Assert.Equal([1, 2, 3], checks.Select(c => c.Id));
        Assert.Equal("De speler loopt naar rechts met --joy right", checks[1].Text);
        const string report = """
            | # | Controle | Uitslag |
            |---|---|---|
            | 1 | build | PASS |
            | 2 | x van $90 naar 144 | FAIL |
            3. PASS: drie harten op $0400
            Controle 2: PASS na de reparatie
            """;
        Assert.Equal(new Dictionary<int, bool> { [1] = true, [2] = true, [3] = true }, StudioBoard.ResultsIn(report));
        Assert.Equal(new Dictionary<int, bool> { [2] = false }, StudioBoard.ResultsIn("- 2: FAIL (speler blijft op 0.5 s)"));

        var dir = NewFolder("project");
        File.WriteAllText(Path.Combine(dir, "DESIGN.md"), design);
        File.WriteAllText(Path.Combine(dir, "TESTREPORT.md"), "1 PASS\n2 FAIL\n");
        await Git(dir, "init", "-q");
        await Git(dir, "add", "-A");
        await Git(dir, "commit", "-qm", "Ronde 0: start");
        var board = await StudioBoard.LoadAsync(dir);
        Assert.Equal([true, false, null], board.Checks.Select(c => c.Passed));
        Assert.Equal((1, 1), (board.Passed, board.Failed));
        Assert.Equal("Ronde 0: start", board.Commits[0].Subject);
    }

    [Fact]
    public async Task TwoAttemptsAndTheChosenOneIsMerged()
    {
        var dir = NewFolder("project");
        var main = Path.Combine(dir, "main.txt");
        Assert.NotNull(await StudioAttempts.RefusalAsync(dir));   // not a repository yet
        await Git(dir, "init", "-q");
        File.WriteAllText(main, "1\n");
        await Git(dir, "add", "-A");
        await Git(dir, "commit", "-qm", "start");
        Assert.Null(await StudioAttempts.RefusalAsync(dir));
        File.WriteAllText(Path.Combine(dir, "los.txt"), "x");
        Assert.Contains("los.txt", await StudioAttempts.RefusalAsync(dir));   // uncommitted work would be missing from the attempts
        File.Delete(Path.Combine(dir, "los.txt"));

        var root = Path.Combine(Root, "attempts");
        var a = await StudioAttempts.CreateAsync(dir, "test", "programmeur-1a", root);
        var b = await StudioAttempts.CreateAsync(dir, "test", "programmeur-1b", root);
        Assert.True(File.Exists(Path.Combine(a.Path, "main.txt")));
        File.WriteAllText(Path.Combine(a.Path, "main.txt"), "1\nA\n");
        File.WriteAllText(Path.Combine(b.Path, "main.txt"), "1\nB\n");
        Assert.Contains("main.txt", await StudioAttempts.CommitAsync(a.Path, "programmeur-1a"));
        await StudioAttempts.CommitAsync(b.Path, "programmeur-1b");
        // b is chosen: its work is in the project, a is gone
        Assert.Null(await StudioAttempts.MergeAsync(dir, b.Branch, "programmeur-1b"));
        Assert.Equal("1\nB\n", File.ReadAllText(main).Replace("\r\n", "\n"));
        await StudioAttempts.RemoveAsync(dir, a.Path, a.Branch);
        await StudioAttempts.RemoveAsync(dir, b.Path, b.Branch);
        Assert.False(Directory.Exists(a.Path));
        Assert.Equal("", await Git(dir, "branch", "--list", "studio/*"));
        Assert.Contains("programmeur-1b chosen", await Git(dir, "log", "--oneline", "-n", "1"));
    }

    [Theory]
    [InlineData("programmeur-3a", "programmeur-3")]
    [InlineData("programmeur-3b", "programmeur-3")]
    [InlineData("programmeur-3", "programmeur-3")]
    [InlineData("vormgever-12c", "vormgever-12")]
    public void AnAttemptsGroup(string name, string group) => Assert.Equal(group, StudioAttempts.GroupOf(name));
}
