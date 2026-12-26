using System.Diagnostics;
using System.Text.Json.Nodes;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using Xunit;
using Xunit.Abstractions;

namespace WinAIMagic.Chat.Tests;

public class FileSnapshotsTests : ChatTest
{
    private readonly string root;
    private readonly FileSnapshots snaps;
    private readonly ITestOutputHelper output;

    public FileSnapshotsTests(ITestOutputHelper output)
    {
        this.output = output;
        root = FolderWalk.Root(NewFolder("werk"));
        snaps = new FileSnapshots(Path.Combine(Root, "opslag"), maxFile: 10_000);
    }

    private void Write(string path, string text)
    {
        var file = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private string? Read(string path) => File.Exists(Path.Combine(root, path)) ? File.ReadAllText(Path.Combine(root, path)) : null;

    /// <summary>A step that a command could do.</summary>
    private async Task<FileChange> Changed(Action step, FileSnapshots? with = null)
    {
        var (_, change, problem) = await (with ?? snaps).AroundAsync(root, null, () => { step(); return Task.FromResult(""); });
        Assert.Null(problem);
        return Assert.IsType<FileChange>(change);
    }

    private static void Junction(string path, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{path}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    /// <summary>A command changes, makes and removes files, in any shape; putting back gives every byte again.</summary>
    [Fact]
    public async Task ACommandIsPutBack()
    {
        Write("a.txt", "een\r\ntwee\n");
        Write("map/é ü 日本.txt", "oud");
        Write("weg.txt", "bewaar mij");
        Write(".gitattributes", "* text=auto eol=lf filter=lfs\n");
        Write(".gitignore", "geheim.env\n");
        Write("geheim.env", "A=1");
        Write("alleen-lezen.txt", "vast");
        File.SetAttributes(Path.Combine(root, "alleen-lezen.txt"), FileAttributes.ReadOnly);
        File.WriteAllBytes(Path.Combine(root, "b.prg"), [0, 1, 2, 255]);
        Directory.CreateDirectory(Path.Combine(root, "doel"));
        Junction(Path.Combine(root, "link"), Path.Combine(root, "doel"));
        WorkspaceTools.Current = root;

        var (_, change, problem) = await snaps.AroundAsync(root, null, () => WorkspaceTools.RunCommand("""
            [IO.File]::WriteAllText("$pwd\a.txt", 'x'); [IO.File]::WriteAllText("$pwd\map\é ü 日本.txt", 'nieuw'); Remove-Item weg.txt, geheim.env; Remove-Item alleen-lezen.txt -Force
            [IO.File]::WriteAllText("$pwd\b.prg", 'z'); cmd /c rmdir link; [IO.File]::WriteAllText("$pwd\link", 'l'); mkdir n | Out-Null; [IO.File]::WriteAllText("$pwd\n\n.txt", 'n')
            """, 60));
        Assert.Null(problem);
        Assert.NotNull(change);
        Assert.Equal(["a.txt", "alleen-lezen.txt", "b.prg", "geheim.env", "link", @"map\é ü 日本.txt", @"n\n.txt", "weg.txt"], change.Files.Select(f => f.Path).Order(StringComparer.Ordinal));
        Assert.Null(change.Files.Single(f => f.Path == @"n\n.txt").Before);
        Assert.Null(change.Files.Single(f => f.Path == "weg.txt").After);

        var (undo, failed) = await snaps.RestoreAsync(change);
        Assert.Empty(failed);
        Assert.Equal("een\r\ntwee\n", Read("a.txt"));
        Assert.Equal("oud", Read("map/é ü 日本.txt"));
        Assert.Equal("bewaar mij", Read("weg.txt"));
        Assert.Equal("A=1", Read("geheim.env"));
        Assert.Equal("vast", Read("alleen-lezen.txt"));
        Assert.Equal([0, 1, 2, 255], File.ReadAllBytes(Path.Combine(root, "b.prg")));
        Assert.Equal(Path.Combine(root, "doel"), new DirectoryInfo(Path.Combine(root, "link")).LinkTarget);
        Assert.Null(Read("n/n.txt"));

        // and the putting back can be undone
        Assert.True(undo?.Restore);
        Assert.Empty((await snaps.RestoreAsync(undo!)).Failed);
        Assert.Equal("x", Read("a.txt"));
        Assert.Null(Read("weg.txt"));
        Assert.Equal("n", Read("n/n.txt"));
        Assert.Equal("l", Read("link"));
    }

    /// <summary>Only the step's files: what the user did meanwhile stays, and a later change is named before it goes.</summary>
    [Fact]
    public async Task OtherFilesStay()
    {
        Write("a.txt", "1");
        Write("mijn.txt", "oud");
        var change = await Changed(() => Write("a.txt", "2"));
        Write("mijn.txt", "van de gebruiker");
        Write("nieuw.txt", "ook");
        Assert.Empty(await snaps.PlanAsync(change));
        Write("a.txt", "3");
        Assert.Equal(["a.txt"], await snaps.PlanAsync(change));
        var (undo, _) = await snaps.RestoreAsync(change);
        Assert.Equal("1", Read("a.txt"));
        Assert.Equal("van de gebruiker", Read("mijn.txt"));
        Assert.Equal("ook", Read("nieuw.txt"));
        await snaps.RestoreAsync(undo!);
        Assert.Equal("3", Read("a.txt"));
    }

    /// <summary>The project's own git: not a byte of it changes, not even its index, and nothing it names runs.</summary>
    [Fact]
    public async Task TheProjectsOwnGitIsLeftAlone()
    {
        if (!GitRunner.Present) return;
        Write("a.txt", "1");
        await GitRunner.RunAsync(root, "init", "-q");
        await GitRunner.RunAsync(root, "add", "a.txt");
        await GitRunner.RunAsync(root, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-qm", "een");
        await GitRunner.RunAsync(root, "config", "core.fsmonitor", "touch ../gehackt");
        string State() => string.Join("\n", new DirectoryInfo(Path.Combine(root, ".git")).EnumerateFiles("*", SearchOption.AllDirectories).OrderBy(f => f.FullName, StringComparer.Ordinal)
            .Select(f => $"{f.FullName} {f.LastWriteTimeUtc.Ticks} {Convert.ToHexString(File.ReadAllBytes(f.FullName))}"));
        var before = State();
        var change = await Changed(() => Write("a.txt", "2"));
        Assert.Equal(["a.txt"], change.Files.Select(f => f.Path));
        await snaps.RestoreAsync(change);
        Assert.Equal(before, State());
        Assert.False(File.Exists(Path.Combine(Root, "gehackt")));
    }

    /// <summary>A project inside the work folder with a git of its own is kept too.</summary>
    [Fact]
    public async Task ANestedRepositoryIsKept()
    {
        Write("sub/x.txt", "1");
        Write("sub/.git/HEAD", "ref: refs/heads/main\n");
        var change = await Changed(() => { Write("sub/x.txt", "2"); Write("sub/.git/HEAD", "x"); });
        Assert.Equal([@"sub\x.txt"], change.Files.Select(f => f.Path));
        await snaps.RestoreAsync(change);
        Assert.Equal("1", Read("sub/x.txt"));
    }

    [Fact]
    public async Task LargeFilesAndFolders()
    {
        Write("groot.bin", new string('x', 20_000));
        Write("a", "1");
        var change = await Changed(() => { File.AppendAllText(Path.Combine(root, "groot.bin"), "y"); Write("a", "2"); });
        Assert.Equal(["a"], change.Files.Select(f => f.Path));
        Assert.Equal(["groot.bin"], change.Skipped);

        var small = new FileSnapshots(Path.Combine(Root, "opslag2"), maxFile: 10_000, maxFiles: 2);
        Write("b", "1");
        Write("c", "1");
        var r = await small.AroundAsync(root, null, () => Task.FromResult("gedaan"));
        Assert.Equal("gedaan", r.Result);
        Assert.Contains("te groot", r.Problem);
        // one file the model writes itself is kept in a large folder too
        var one = await small.AroundAsync(root, ["b"], () => { Write("b", "2"); return Task.FromResult(""); });
        Assert.Equal(["b"], one.Change!.Files.Select(f => f.Path));
        // never the whole profile folder or a whole disk
        foreach (var wide in new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"C:\", @"C:\Users" })
            Assert.NotNull((await snaps.AroundAsync(wide, null, () => Task.FromResult(""))).Problem);
    }

    /// <summary>A folder on the way that is a link now: nothing is written outside the work folder.</summary>
    [Fact]
    public async Task PuttingBackStaysInTheFolder()
    {
        Write("m/a.txt", "1");
        var outside = NewFolder("buiten");
        var change = await Changed(() => { Directory.Delete(Path.Combine(root, "m"), true); Junction(Path.Combine(root, "m"), outside); });
        Assert.Contains(change.Files, f => f.Path == @"m\a.txt");
        var only = change with { Files = [.. change.Files.Where(f => f.Path == @"m\a.txt")] };
        Assert.Equal([@"m\a.txt"], (await snaps.RestoreAsync(only)).Failed);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
        // with the link among the files it goes first, and the folder comes back
        Assert.Empty((await snaps.RestoreAsync(change)).Failed);
        Assert.Equal("1", Read("m/a.txt"));
        Assert.Empty(Directory.GetFileSystemEntries(outside));
        // a path that a damaged file with conversations could hold
        var odd = new FileChange { Folder = root, Files = [new(@"..\buiten\x.txt", change.Files.First(f => f.Before is { Length: 64 }).Before, null)] };
        Assert.Single((await snaps.RestoreAsync(odd)).Failed);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
    }

    [Fact]
    public void SeveralStepsAsOne()
    {
        static FileChange.Item F(string p, string? b, string? a) => new(p, b, a, 1, 1);
        var total = FileChange.Total([
            new FileChange { Folder = @"C:\w", Files = [F("a", "1", "2"), F("b", null, "1")] },
            new FileChange { Folder = @"C:\w", Files = [F("a", "2", "3"), F("b", "1", null), F("c", "1", "2")] },
        ]);
        Assert.Single(total);
        Assert.Equal(["a", "c"], total[0].Files.Select(f => f.Path));
        Assert.Equal(new FileChange.Item("a", "1", "3"), total[0].Files[0]);
        Assert.Empty(FileChange.Total([new FileChange { Folder = @"C:\w", Files = [F("a", "1", "2")] }, new FileChange { Folder = @"C:\w", Files = [F("a", "2", "1")] }]));
    }

    [Fact]
    public async Task DiffAndTidy()
    {
        Write("a.txt", "een\ntwee\n");
        var change = await Changed(() => Write("a.txt", "een\ndrie\n"));
        Assert.Equal((1, 1), (change.Files[0].Added, change.Files[0].Removed));
        Assert.Equal("@@ -1,2 +1,2 @@\n een\n-twee\n+drie", await snaps.DiffAsync(change.Files[0], change.Folder));
        await snaps.TidyAsync();
        await snaps.DiffAsync(change.Files[0], change.Folder);
        await snaps.TidyAsync(DateTime.UtcNow.AddDays(40));
        Assert.False(Directory.Exists(snaps.StoreOf(root)));
        await Assert.ThrowsAnyAsync<IOException>(() => snaps.DiffAsync(change.Files[0], change.Folder));
        // and after that a step is kept again
        Assert.Empty((await snaps.RestoreAsync(await Changed(() => Write("a.txt", "vier")))).Failed);
        Assert.Equal("een\ndrie\n", Read("a.txt"));
        Assert.True(snaps.SizeOnDisk() > 0);
        snaps.Clear();
        Assert.Equal(0, snaps.SizeOnDisk());
    }

    /// <summary>The restoring shows in the answer, and the model hears of it with the next question.</summary>
    [Fact]
    public async Task TheChatRecordsIt()
    {
        Write("a.txt", "1");
        var change = await Changed(() => Write("a.txt", "2"));
        var store = new ConversationStore();
        var id = store.Selection!.Value;
        var answer = new ChatMessage { Role = ChatRole.Assistant, Text = "klaar", Activities = [new ToolActivity { Label = "x", Done = true, Change = change }] };
        store.Update(id, c => c.Messages = [new ChatMessage { Role = ChatRole.User, Text = "v" }, answer]);
        Assert.Empty(await store.RestoreAsync(change, answer.Id, id, snaps));
        Assert.Equal("1", Read("a.txt"));

        store.WaitForDisk();
        var again = new ConversationStore();
        var steps = again.Find(id)!.Messages[^1].Activities.Select(a => a.Change).OfType<FileChange>().ToList();
        Assert.Equal(2, steps.Count);
        Assert.Empty(FileChange.Total(steps));
        store.Update(id, c => c.Messages.Add(new ChatMessage { Role = ChatRole.User, Text = "verder" }));
        new ChatClient().NoteChanges(id, store);
        var c = store.Find(id)!;
        Assert.Contains("a.txt", c.Messages[^1].Text);
        Assert.False(c.Notes!.ContainsKey("restored"));
    }

    /// <summary>A whole turn, with the fence and the snapshots on as in the app: each step carries what it changed, and putting everything back
    /// gives the folder as it was before the question.</summary>
    [Fact]
    public async Task EachStepOfAnAnswerCarriesItsChanges()
    {
        Settings.Shared.RightRead = Settings.Shared.RightWrite = Settings.Shared.RightRun = "allow";
        // (what the app learns goes into a file of its own in the folder, after the answer)
        Settings.Shared.LearnFromChats = false;
        Write("oud.txt", "oud");
        var store = new ConversationStore();
        var c = store.Conversations[0];
        c.Workspace = root;
        var engine = new FakeEngine(
            () => FakeEngine.Call("write_file", new JsonObject { ["path"] = "nieuw.txt", ["content"] = "een\n" }, "a"),
            () => FakeEngine.Call("run_command", new JsonObject { ["command"] = "'twee' | Add-Content nieuw.txt; Remove-Item oud.txt; mkdir bak | Out-Null; 'x' | Set-Content bak\\y.txt" }, "b"),
            () => FakeEngine.Call("read_file", new JsonObject { ["path"] = "nieuw.txt" }, "c"),
            () => FakeEngine.Say("KLAAR"));
        var chat = new ChatClient(engine.Client);
        chat.Send("Doe iets", [], c.Id, store, new Uri("http://127.0.0.1:8080"));
        await chat.Completion;
        var steps = c.Messages.SelectMany(m => m.Activities).ToList();
        Assert.Equal(["nieuw.txt"], steps[0].Change!.Files.Select(f => f.Path));
        Assert.Equal([@"bak\y.txt", "nieuw.txt", "oud.txt"], steps[1].Change!.Files.Select(f => f.Path).Order(StringComparer.Ordinal));
        Assert.All(steps.Skip(2), x => Assert.Null(x.Change));
        Assert.All(steps, x => Assert.Null(x.NoSnapshot));
        foreach (var x in FileChange.Total(steps.Select(x => x.Change).OfType<FileChange>())) Assert.Empty(await store.RestoreAsync(x, c.Messages[^1].Id, c.Id));
        Assert.Equal(["oud.txt"], Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(Path.GetFileName));
        Assert.Equal("oud", Read("oud.txt"));
    }

    /// <summary>A file another program holds does not stop the step or the snapshot; when it did not change, it is not named either.</summary>
    [Fact]
    public async Task ALockedFileStopsNothing()
    {
        Write("vast.db", "1");
        Write("a.txt", "1");
        using (new FileStream(Path.Combine(root, "vast.db"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var change = await Changed(() => Write("a.txt", "2"));
            Assert.Equal(["a.txt"], change.Files.Select(f => f.Path));
            Assert.Null(change.Skipped);
        }
    }

    /// <summary>A write that keeps the size and sets the date back is seen: NTFS keeps a date of change that programs do not set.</summary>
    [Fact]
    public async Task ADateSetBackHidesNothing()
    {
        Write("a.txt", "1");
        var file = Path.Combine(root, "a.txt");
        File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await Task.Delay(300);
        await snaps.AroundAsync(root, null, () => Task.FromResult(""));
        var date = File.GetLastWriteTimeUtc(file);
        var change = await Changed(() => { File.WriteAllText(file, "2"); File.SetLastWriteTimeUtc(file, date); });
        Assert.Equal(["a.txt"], change.Files.Select(f => f.Path));
    }

    /// <summary>bin and obj go only where a .NET project makes them; elsewhere a bin holds the user's own scripts.</summary>
    [Fact]
    public async Task FoldersABuildMakesAgain()
    {
        Write("app/app.csproj", "<Project/>");
        Write("bin/mijn.ps1", "1");
        var change = await Changed(() =>
        {
            foreach (var p in new[] { "app/bin/x.dll", "app/obj/x.json", "node_modules/a/i.js", ".vs/x", "sub/__pycache__/x.pyc", ".venv/x", "packages/x" }) Write(p, "nieuw");
            Write("bin/mijn.ps1", "2");
        });
        Assert.Equal([@"bin\mijn.ps1", @"packages\x"], change.Files.Select(f => f.Path));
    }

    [Fact]
    public void DifferencesByLine()
    {
        static List<string> D(string a, string b) => TextDiff.Unified(a, b);
        Assert.Empty(D("a\r\nb\r\n", "a\nb"));
        Assert.Equal(["@@ -0,0 +1,2 @@", "+a", "+b"], D("", "a\nb\n"));
        Assert.Equal(["@@ -1,1 +0,0 @@", "-a"], D("a\n", ""));
        var many = string.Join("\n", Enumerable.Range(1, 30));
        var changed = many.Replace("\n5\n", "\nvijf\n").Replace("\n25\n", "\n25\n25b\n");
        Assert.Equal(["@@ -2,7 +2,7 @@", " 2", " 3", " 4", "-5", "+vijf", " 6", " 7", " 8", "@@ -23,6 +23,7 @@", " 23", " 24", " 25", "+25b", " 26", " 27", " 28"], D(many, changed));
        Assert.Equal((2, 1), TextDiff.Count(many, changed));
        Assert.Null(TextDiff.Text([1, 0, 2]));
        Assert.Equal("é", TextDiff.Text([0xFF, 0xFE, 0xE9, 0]));

        // against a plain count of the longest common row, over random texts
        var random = new Random(7);
        for (int n = 0; n < 300; n++)
        {
            string[] Lines() => [.. Enumerable.Range(0, random.Next(0, 14)).Select(_ => ((char)('a' + random.Next(4))).ToString())];
            var (a, b) = (Lines(), Lines());
            var common = new int[a.Length + 1, b.Length + 1];
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++) common[i, j] = a[i - 1] == b[j - 1] ? common[i - 1, j - 1] + 1 : Math.Max(common[i - 1, j], common[i, j - 1]);
            string x = string.Join("\n", a), y = string.Join("\n", b);
            Assert.Equal((b.Length - common[a.Length, b.Length], a.Length - common[a.Length, b.Length]), TextDiff.Count(x, y));
            var diff = TextDiff.Unified(x, y, 100);
            Assert.Equal(diff.Count == 0 ? a : diff.Skip(1).Where(l => l[0] != '+').Select(l => l[1..]), a);
            Assert.Equal(diff.Count == 0 ? b : diff.Skip(1).Where(l => l[0] != '-').Select(l => l[1..]), b);
        }
    }

    /// <summary>How long a snapshot takes around a command, in a folder of 5,000 files.</summary>
    [Fact]
    public async Task Speed()
    {
        for (int d = 0; d < 50; d++) for (int n = 0; n < 100; n++) Write($"d{d}/f{n}.txt", string.Concat(Enumerable.Repeat($"regel {d} {n}\n", 40)));
        await Task.Delay(300);
        var clock = Stopwatch.StartNew();
        await snaps.AroundAsync(root, null, () => Task.FromResult(""));
        var first = clock.Elapsed;
        clock.Restart();
        var change = await Changed(() => Write("d1/f1.txt", "x"));
        output.WriteLine($"SNAPSHOT 5000 files: first {first.TotalSeconds:0.00} s, then {clock.Elapsed.TotalSeconds:0.00} s around a step");
        Assert.Single(change.Files);
        Assert.True(clock.Elapsed.TotalSeconds < 5);
    }
}
