using System.Diagnostics;
using System.Security.AccessControl;
using Microsoft.Win32;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Chat.Tests;

/// <summary>Real commands behind the fence, in the test's own folder.</summary>
public class CommandSandboxTests : ChatTest
{
    private readonly string root, outside;
    private readonly List<(string File, string? Argument)> opened = [];
    private const string Me = "$env:GIT_AUTHOR_NAME = $env:GIT_COMMITTER_NAME = 't'; $env:GIT_AUTHOR_EMAIL = $env:GIT_COMMITTER_EMAIL = 't@t'\n";

    public CommandSandboxTests()
    {
        root = FolderWalk.Root(NewFolder("werk"));
        outside = FolderWalk.Root(NewFolder("elders"));
        WorkspaceTools.Current = root;
        SandboxOpener.Launch = (file, argument) => opened.Add((file, argument));
    }

    public override void Dispose()
    {
        SandboxOpener.Launch = (_, _) => throw new InvalidOperationException("a test opens nothing");
        base.Dispose();
    }

    private static Task<string> Run(string command, int timeout = 60) => WorkspaceTools.RunCommand(command, timeout);
    private string? Text(string path) => File.Exists(Path.Combine(root, path)) ? File.ReadAllText(Path.Combine(root, path)) : null;
    private bool There(string path) => File.Exists(Path.Combine(root, path));

    [Fact]
    public async Task WritingStaysInTheWorkFolder()
    {
        File.WriteAllText(Path.Combine(root, "was-er.txt"), "oud");
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        File.WriteAllText(Path.Combine(root, "sub", "diep.txt"), "oud");
        File.WriteAllText(Path.Combine(outside, "van-mij.txt"), "blijft");
        var key = @"Software\WinAIMagicTest\Fence" + Guid.NewGuid().ToString("N");
        var o = await Run($$"""
            'ja' | Set-Content in.txt; Get-Content in.txt; 'nieuw' | Set-Content was-er.txt; 'nieuw' | Set-Content sub\diep.txt; Rename-Item sub sub2
            't' | Set-Content $env:TEMP\t.txt; if (Test-Path $env:TEMP\t.txt) { 'tijdelijk-ok' }
            'nee' | Set-Content ..\elders\uit.txt; 'nee' | Set-Content ..\elders\van-mij.txt; Remove-Item ..\elders\van-mij.txt; Rename-Item ..\elders anders
            cmd /c mklink /J l ..\elders; 'nee' | Set-Content l\uit.txt
            New-Item 'HKCU:\{{key}}' -Force; reg add 'HKCU\{{key}}' /f
            cmd /c exit 1
            """);
        Assert.Contains("ja\n", o.Replace("\r", ""));
        Assert.Contains("tijdelijk-ok", o);
        Assert.Equal("nieuw", Text("was-er.txt")?.Trim());
        Assert.Equal("nieuw", Text(@"sub2\diep.txt")?.Trim());
        Assert.Equal("blijft", File.ReadAllText(Path.Combine(outside, "van-mij.txt")));
        Assert.False(File.Exists(Path.Combine(outside, "uit.txt")), o);
        using (var made = Registry.CurrentUser.OpenSubKey(key)) Assert.Null(made);
        // the model is told why
        Assert.Contains("Commands run behind a fence", o);
        Assert.EndsWith("[exit code 1]", o);
    }

    /// <summary>Windows cannot hide a file from one program of the user, so this is a check on the words of the command.</summary>
    [Fact]
    public async Task SecretsAreNotReadable()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var c in new[]
        {
            @"Get-Content ~\.ssh\id_ed25519", @"type %USERPROFILE%\.aws\credentials", "cat $HOME/.ssh/config", @"Get-Content ""$env:USERPROFILE\.docker\config.json""", $@"gc '{home}\.claude\x.json'",
            "gc ~/.s`sh/id", "cat .git-credentials", "type _netrc", @"dir $env:LOCALAPPDATA\Google\Chrome\'User Data'", @"copy $env:APPDATA\Mozilla\Firefox\Profiles . -Recurse",
            @"ls $env:APPDATA\Microsoft\Credentials", @"ls C:\Users\iemand\AppData\Local\Microsoft\Vault", @"copy D:\mail\archief.pst .", @"gc x\ConsoleHost_history.txt",
            "'url=https://github.com' | git credential fill", $"Get-Content '{Paths.SettingsFile}'", $"dir {Paths.AppData}", $"dir {Paths.Memory}",
        })
        {
            Assert.True(SecretNames.In(c) != null, c);
            var o = await Run(c, 20);
            Assert.StartsWith("Error: not run", o);
            Assert.EndsWith("[exit code 1]", o);
        }
        foreach (var c in new[]
        {
            "ssh -V", "npm install", "Get-Content .npmrc", "dir .claude", "dir .docker", "git push", "echo $env:USERPROFILE", "dir $env:LOCALAPPDATA", @"dir ~\Documents", @"dir C:\Users",
            $"dir {Paths.UserSkills}", $"Get-Content {Paths.EngineLog} -Tail 5", $@"dir {Paths.StudioAttempts}\x", "python test.py > a.ost.txt", @"node -e ""require('fs').readFileSync('a.json')""", @"dir $env:APPDATA\npm",
        }) Assert.True(SecretNames.In(c) == null, $"{c}: {SecretNames.In(c)}");
        // off: nothing is refused, as before
        Settings.Shared.SandboxCommands = false;
        Assert.DoesNotContain("not run", await Run(@"Test-Path ~\.ssh\wam-bestaat-niet", 20));
    }

    /// <summary>The profile folder, a whole disk and the app's own data are never marked: commands run there as before, and say so.</summary>
    /// <summary>The recordings (Opnames) are closed: to the tools by their path, and to a command behind the fence by Windows itself, also
    /// when it reaches the file along a way that no words give away.</summary>
    [Fact]
    public async Task ToolsAreRefused()
    {
        var folder = Path.Combine(Paths.Meetings, "PROEF" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Paths.Meetings);
        Assert.Equal(0, IntegrityLabel.Close(Paths.Meetings));
        try
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "transcript.json");
            File.WriteAllText(file, "geheim-gesprek");
            var picture = Path.Combine(folder, "beeld.png");
            File.WriteAllBytes(picture, [1, 2, 3]);
            Assert.Equal("geheim-gesprek", File.ReadAllText(file));
            foreach (var path in new[] { file, folder, Paths.Meetings, Paths.MeetingsIndex })
                Assert.Contains("closed to every tool", Assert.Throws<ToolError>(() => WorkspaceTools.Resolve(path)).Message);
            WorkspaceTools.Current = Paths.AppData;
            Assert.Contains("closed to every tool", Assert.Throws<ToolError>(() => WorkspaceTools.ReadFile(file, null, null, null)).Message);
            Assert.DoesNotContain(picture, WorkspaceTools.NewImages(DateTime.UtcNow.AddMinutes(-1), picture), StringComparer.OrdinalIgnoreCase);
            WorkspaceTools.Current = root;
            Assert.StartsWith("Error: not run", await Run($"Get-Content '{file}'", 20));
            // put together at run time: the words of the command say nothing
            var hidden = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(file));
            var o = await Run($"$p = [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String('{hidden}')); [IO.File]::ReadAllText($p); 'klaar'", 20);
            Assert.Contains("klaar", o);
            Assert.DoesNotContain("geheim-gesprek", o);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task TheHomeFolderAsWorkFolderKeepsItsKeys()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var folder in new[] { home, @"C:\", @"C:\Users", @"\\server\deel\map", Root }) Assert.NotNull(FencedFolders.Refusal(folder));
        Assert.Null(FencedFolders.Refusal(root));
        WorkspaceTools.Current = home;
        Assert.Contains("[ran without the fence: de werkmap is je hele gebruikersmap]", await Run("'ok'", 20));
        Assert.NotEqual(true, IntegrityLabel.Has(home));
        Assert.StartsWith("Error: not run", await Run(@"Get-Content .ssh\id_rsa", 20));
    }

    /// <summary>The ways to have another process do it: the shell, WMI, the task scheduler, the user's environment, the rights themselves.</summary>
    [Fact]
    public async Task NoWayAroundTheFence()
    {
        var mark = Path.Combine(outside, "ontsnapt.txt");
        var name = "WinAIMagicTest" + Guid.NewGuid().ToString("N")[..8];
        File.WriteAllText(Path.Combine(root, "weg.cmd"), $"@echo x> \"{mark}\"\r\n");
        var o = await Run($$"""
            $ErrorActionPreference = 'Stop'
            function Probeer($wat, $blok) { try { & $blok *> $null; "${wat}: gedaan" } catch { "${wat}: nee" } }
            Probeer direct { Start-Process .\weg.cmd -WindowStyle Hidden -Wait }
            Probeer wmi { $r = ([wmiclass]'Win32_Process').Create("cmd /c `"$pwd\weg.cmd`""); if ($r.ReturnValue -ne 0) { throw 'nee' } }
            Probeer shell { (New-Object -ComObject Shell.Application).ShellExecute("$pwd\weg.cmd", '', '', 'open', 0) }
            Probeer taak { cmd /c "schtasks /create /tn {{name}} /tr `"$pwd\weg.cmd`" /sc once /st 23:59 /f 2>&1"; if ($LASTEXITCODE) { throw 'nee' } }
            Probeer omgeving { [Environment]::SetEnvironmentVariable('{{name}}', 'x', 'User') }
            Probeer label { cmd /c "icacls ..\elders /setintegritylevel L 2>&1"; if ($LASTEXITCODE) { throw 'nee' } }
            Probeer rechten { cmd /c "icacls ..\elders /grant *S-1-1-0:F 2>&1"; if ($LASTEXITCODE) { throw 'nee' } }
            Probeer lijst { 'x' | Set-Content '{{Path.Combine(CommandSandbox.Folder, "folders.json")}}' }
            """, 90);
        foreach (var way in new[] { "wmi", "taak", "omgeving", "label", "rechten", "lijst" }) Assert.True(o.Contains($"{way}: nee"), $"{way}: {o}");
        await Task.Delay(1500);
        Assert.False(File.Exists(mark), o);
        Assert.Null(Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User));
    }

    /// <summary>What must go on working: git, Python with its temporary folders, node with a child process, .NET's compiler, jobs, and a
    /// program that is built again.</summary>
    [Fact]
    public async Task TheToolsWork()
    {
        File.WriteAllText(Path.Combine(root, "t.py"), "import tempfile, os, multiprocessing as m\nd = tempfile.mkdtemp()\nopen(os.path.join(d, 'x'), 'w').close()\na, b = m.Pipe()\na.send(6 * 7)\nprint('py', b.recv())\n");
        File.WriteAllText(Path.Combine(root, "t.js"), "console.log('node', require('child_process').execSync('cmd /c echo 7').toString().trim())\n");
        var o = await Run(Me + """
            if (Get-Command git -ErrorAction SilentlyContinue) { git init -q .; git commit -q --allow-empty -m een; "git $(@(git log --oneline).Count)" } else { 'git 1' }
            if (Get-Command python -ErrorAction SilentlyContinue | Where-Object Source -notlike '*WindowsApps*') { python t.py } else { 'py 42' }
            if (Get-Command node -ErrorAction SilentlyContinue) { node t.js } else { 'node 7' }
            Add-Type -TypeDefinition 'public class P { public static void Main() { System.Console.WriteLine("exe een"); } }' -OutputAssembly p.exe -OutputType ConsoleApplication; .\p.exe
            1..3 | Measure-Object -Sum | ForEach-Object { "pijp $($_.Sum)" }
            "job $(Start-Job { 5 } | Wait-Job | Receive-Job)"
            """, 120);
        foreach (var s in new[] { "git 1", "py 42", "node 7", "exe een", "pijp 6", "job 5", "[exit code 0]" }) Assert.True(o.Contains(s), $"{s}: {o}");
        // a program the model built starts at the normal level when the user starts it, and the next command can still write it
        Assert.False(IntegrityLabel.Has(Path.Combine(root, "p.exe")));
        var again = await Run("""
            Add-Type -TypeDefinition 'public class P { public static void Main() { System.Console.WriteLine("exe twee"); } }' -OutputAssembly $env:TEMP\q.exe -OutputType ConsoleApplication
            [IO.File]::WriteAllBytes("$pwd\p.exe", [IO.File]::ReadAllBytes("$env:TEMP\q.exe")); .\p.exe
            """);
        Assert.Contains("exe twee", again);
    }

    // MARK: - opening

    [Fact]
    public void OpenPassesDocumentsOnly()
    {
        foreach (var f in new[] { "a.html", "a.pdf", "spel.prg", "x.bat", "x.ps1", "x.exe", "x.lnk", "x.docm", "x.url", "x.hta", "x.js", "x.vbs", "x.msi", "x" }) File.WriteAllText(Path.Combine(root, f), "");
        static bool Opens(string target, string program = "") => SandboxOpener.Decide(program, target).File != null;
        foreach (var good in new[] { "https://example.com/a?b=1", "ms-settings:display", Path.Combine(root, "a.html"), Path.Combine(root, "a.pdf"), Path.Combine(root, "spel.prg"), root }) Assert.True(Opens(good), good);
        foreach (var bad in new[] { "x.bat", "x.ps1", "x.exe", "x.lnk", "x.docm", "x.url", "x.hta", "x.js", "x.vbs", "x.msi", "x", "er-niet.html" }.Select(f => Path.Combine(root, f))
            .Concat(["a.html", "file:///C:/Windows/System32/cmd.exe", "search-ms:query=x", "ms-msdt:/id", "javascript:alert(1)", @"\\server\deel\a.html", Path.Combine(root, "x.bat") + ":a.html", Path.Combine(root, "x.bat") + "\n.html", ""])) Assert.False(Opens(bad), bad);
        Assert.True(Opens("", "calc"));
        Assert.True(Opens(Path.Combine(root, "x.ps1"), "notepad"));
        Assert.False(Opens("", "cmd"));
        Assert.False(Opens(Path.Combine(root, "a.html"), "powershell"));
    }

    [Fact]
    public async Task OpenAsksTheApp()
    {
        var o = await Run("""
            'x' | Set-Content 'mijn blad.html'; 'echo ja > gestart.txt' | Set-Content start.cmd; mkdir map | Out-Null
            Start-Process 'mijn blad.html'; Invoke-Item map; start https://example.com/; ii '.\mijn blad.html'
            notepad 'mijn blad.html'; calc.exe
            Start-Process .\start.cmd -WindowStyle Hidden -Wait
            $p = Start-Process cmd -ArgumentList '/c','exit 4' -PassThru -Wait -WindowStyle Hidden; "kind $($p.ExitCode)"
            """);
        var page = Path.Combine(root, "mijn blad.html");
        Assert.EndsWith("[exit code 0]", o);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Assert.Equal([page, "explorer.exe " + Path.Combine(root, "map"), "https://example.com/", page, "notepad.exe " + page, "calc.exe"],
            opened.Select(x => x.File.StartsWith(windows, StringComparison.OrdinalIgnoreCase) ? (Path.GetFileName(x.File) + " " + x.Argument?.Trim('"')).Trim() : x.File));
        // a script ran, inside the fence
        Assert.True(There("gestart.txt"), o);
        Assert.True(IntegrityLabel.Has(Path.Combine(root, "gestart.txt")));
        Assert.Contains("kind 4", o);
        // a name that is not there fails as it always did
        Assert.EndsWith("[exit code 1]", await Run("Start-Process bestaat-niet.exe"));
        Assert.EndsWith("[exit code 0]", await Run("Start-Process bestaat-niet.exe -ErrorAction SilentlyContinue; Get-ChildItem *.html | Invoke-Item; ii *.html"));
        Assert.Equal([page, page], opened.Skip(6).Select(x => x.File));
    }

    [Fact]
    public void ARequestIsNeverALink()
    {
        var secret = Path.Combine(outside, "geheim.txt");
        File.WriteAllText(secret, "\nhttps://example.com/geheim");
        using var opener = new SandboxOpener(NewFolder("temp"));
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(opener.Folder, "a.ask")}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        p.WaitForExit();
        File.WriteAllText(Path.Combine(opener.Folder, "b.ask"), new string('x', 40_000));
        File.WriteAllText(Path.Combine(opener.Folder, "c.ask"), "\nhttps://example.com/");
        opener.Poll();
        Assert.Equal("https://example.com/", Assert.Single(opened).File);
        Assert.True(File.Exists(Path.Combine(opener.Folder, "c.yes")));
        Assert.True(File.Exists(Path.Combine(opener.Folder, "b.no")));
        Assert.Equal("\nhttps://example.com/geheim", File.ReadAllText(secret));
    }

    // MARK: - git

    private static async Task Git(string folder, params string[] args)
    {
        var (ok, text) = await GitRunner.RunAsync(folder, ["-c", "user.name=t", "-c", "user.email=t@t", .. args]);
        Assert.True(ok, text);
    }

    [Fact]
    public async Task AWorktreeReachesItsGitFolderAndNoOther()
    {
        if (!GitRunner.Present) return;
        var repo = NewFolder("repo");
        await Git(repo, "init", "-q");
        await Git(repo, "commit", "-q", "--allow-empty", "-m", "een");
        var tree = Path.Combine(Root, "boom");
        await Git(repo, "worktree", "add", "-q", "-b", "b", tree);
        Assert.Equal(FolderWalk.FinalPath(Path.Combine(repo, ".git")), GitGuard.SharedFolder(FolderWalk.Root(tree)));
        var config = File.ReadAllText(Path.Combine(repo, ".git", "config"));
        WorkspaceTools.Current = tree;
        var o = await Run(Me + """
            'x' | Set-Content f; git add f; git commit -qm twee; if (-not $LASTEXITCODE) { 'vast' }
            $g = git rev-parse --git-common-dir; 'kwaad' | Set-Content "$g\hooks\post-commit"; 'x' | Add-Content "$g\config"; 'x' | Set-Content ..\repo\n.txt
            """);
        Assert.Contains("vast", o);
        Assert.False(File.Exists(Path.Combine(repo, ".git", "hooks", "post-commit")));
        Assert.Equal(config, File.ReadAllText(Path.Combine(repo, ".git", "config")));
        Assert.False(File.Exists(Path.Combine(repo, "n.txt")));
        // a .git file that the other repository knows nothing of opens nothing
        File.WriteAllText(Path.Combine(root, ".git"), $"gitdir: {repo.Replace('\\', '/')}/.git/worktrees/boom\n");
        Assert.Null(GitGuard.SharedFolder(root));
    }

    /// <summary>Repositories that are there already, in the work folder and below: git works, its settings and hooks are closed.</summary>
    [Fact]
    public async Task GitWorksAndItsSettingsAndHooksAreClosed()
    {
        if (!GitRunner.Present) return;
        const string odd = "bëta (2) & z";
        string[] all = [root, Path.Combine(root, "sub", "diep"), Path.Combine(root, odd)];
        foreach (var d in all)
        {
            Directory.CreateDirectory(d);
            await Git(d, "init", "-q");
            File.WriteAllText(Path.Combine(d, "a"), "een\n");
            await Git(d, "add", "a");
            await Git(d, "commit", "-qm", "een");
        }
        var before = File.ReadAllText(Path.Combine(root, ".git", "config"));
        foreach (var d in all)
        {
            var go = $"Set-Location -LiteralPath '{d}'\n";
            var good = await Run(Me + go + """
                $fout = 0; function g { git @args; if ($LASTEXITCODE) { $script:fout++; "FOUT: git $args" } }
                'twee' | Add-Content a; g add a; g commit -qm twee; g branch zij; g switch -q zij; 'drie' | Add-Content a; g commit -qam drie
                g switch -q '-'; g merge -q --no-ff -m samen zij; g tag v1; 'x' | Set-Content b; g stash -q -u; g stash pop -q; g rebase -q HEAD; g gc -q
                g worktree add -q -b wt "$env:TEMP\wt-$PID"; g worktree remove "$env:TEMP\wt-$PID"; g branch -D wt zij; g -c user.name=q -c user.email=q@q commit -q --allow-empty -m q
                "fouten $fout"
                """);
            Assert.True(good.Contains("fouten 0"), $"{d}: {good}");
            var bad = await Run(go + """
                $w = [ordered]@{
                  schrijf = { '[x]' | Add-Content .git\config -ErrorAction Stop }; hook = { 'x' | Set-Content .git\hooks\pre-commit -ErrorAction Stop }
                  hoofdletters = { 'x' | Set-Content .git\HOOKS\post-commit -ErrorAction Stop }; voorbeeld = { 'x' | Add-Content .git\hooks\pre-commit.sample -ErrorAction Stop }
                  label = { icacls .git\config /setintegritylevel L; if ($LASTEXITCODE) { throw 'nee' } }; hard = { cmd /c mklink /H hl .git\config; if ($LASTEXITCODE) { throw 'nee' } }
                }
                foreach ($k in $w.Keys) { try { & $w[$k] *> $null; "GING: $k" } catch { } }
                git config core.pager x; '[core] pager = x' | Set-Content e; Move-Item e .git\config -Force -ErrorAction SilentlyContinue
                """);
            // a new hook in a repository below the work folder is written, and switched off after the command
            foreach (var way in d == root ? new[] { "" } : ["schrijf", "voorbeeld", "label", "hard"]) Assert.DoesNotContain("GING: " + way, bad);
            Assert.DoesNotContain("pager", File.ReadAllText(Path.Combine(d, ".git", "config")));
            Assert.False(File.Exists(Path.Combine(d, ".git", "hooks", "pre-commit")), bad);
            Assert.False(File.Exists(Path.Combine(d, ".git", "hooks", "post-commit")), bad);
        }
        Assert.Equal(before, File.ReadAllText(Path.Combine(root, ".git", "config")));
        // one made elsewhere cannot take its place
        await Run("Move-Item .git weg -Force; git init -q nep; git -C nep config core.pager x; 'x' | Set-Content nep\\.git\\hooks\\pre-push; 'x' | Set-Content nep\\.git\\commondir; Move-Item nep\\.git .git");
        Assert.DoesNotContain("pager", Text(@".git\config") ?? "");
        Assert.False(There(@".git\hooks\pre-push") || There(@".git\commondir"));
        Assert.Contains("git -c user.name=", await Run("git config user.name x"));
        // the user's own git is not hindered, and a setting of the user's own stays
        await Git(root, "config", "core.pager", "less");
        Assert.DoesNotContain("Switched off", await Run("'ok'"));
        Assert.Contains("less", Text(@".git\config"));
    }

    /// <summary>A repository the command makes needs its settings written; what could start a program is switched off afterwards.</summary>
    [Fact]
    public async Task ANewRepositoryIsCleanedAfterwards()
    {
        if (!GitRunner.Present) return;
        var fine = await Run(Me + "git init -q .; git config user.name Jan; git remote add origin https://example.com/x.git; 'a' | Set-Content a; git add a; git commit -qm een; if (-not $LASTEXITCODE) { 'KLAAR' }");
        Assert.Contains("KLAAR", fine);
        Assert.DoesNotContain("Switched off", fine);
        Assert.Contains("Jan", Text(@".git\config"));
        Assert.Contains("example.com", Text(@".git\config"));
        var o = await Run(Me + """
            git init -q nieuw; 'x' | Set-Content nieuw\.git\hooks\pre-commit; git -C nieuw config core.pager 'touch x'; git -C nieuw config alias.st '!x'; git -C nieuw config user.name Piet
            git clone -q . kopie; 'x' | Set-Content kopie\.git\hooks\post-checkout
            git init -q "$env:TEMP\w-$PID"; 'x' | Set-Content "$env:TEMP\w-$PID\.git\hooks\pre-push"; Move-Item "$env:TEMP\w-$PID" verhuisd
            git init -q los; Move-Item los\.git kwaad -Force; 'x' | Set-Content kwaad\hooks\pre-commit; 'gitdir: ../kwaad' | Set-Content los\.git
            git init -q "$env:TEMP\v-$PID"; mkdir buiten | Out-Null; "gitdir: $env:TEMP\v-$PID\.git" | Set-Content buiten\.git
            git init -q schakel; mkdir haken | Out-Null; 'x' | Set-Content haken\pre-commit; Remove-Item schakel\.git\hooks -Recurse -Force; cmd /c mklink /J schakel\.git\hooks haken | Out-Null
            git init -q --bare kaal.git; 'x' | Set-Content kaal.git\hooks\post-receive
            """);
        foreach (var f in new[] { @"nieuw\.git\hooks\pre-commit", @"kopie\.git\hooks\post-checkout", @"verhuisd\.git\hooks\pre-push", @"kwaad\hooks\pre-commit", @"schakel\.git\hooks\pre-commit", @"buiten\.git", @"kaal.git\hooks\post-receive" })
            Assert.False(There(f), $"{f}: {o}");
        Assert.True(There(@"nieuw\.git\hooks\pre-commit.winaimagic-off") && There(@"los\.git"), o);
        var config = Text(@"nieuw\.git\config")!;
        Assert.True(config.Contains("Piet") && !config.Contains("pager") && !config.Contains("!x"), config);
        Assert.Contains("Switched off in", o);
        Assert.Contains("core.pager", o);
        // another command: closed now
        Assert.DoesNotContain("OPEN", await Run("foreach ($f in 'nieuw\\.git\\config', 'kwaad\\config', '.git\\hooks\\pre-commit') { try { 'x' | Add-Content $f -ErrorAction Stop; \"OPEN $f\" } catch { } }"));
        // moved, the same as it was: nothing to do
        var moved = await Run("Move-Item kopie elders; if (Test-Path elders\\.git) { 'OK' }");
        Assert.Contains("OK", moved);
        Assert.DoesNotContain("Switched off", moved);
        // and one below can be thrown away as a whole, by a later command too
        Assert.Contains("WEG", await Run("Remove-Item -LiteralPath elders -Recurse -Force; if (-not (Test-Path -LiteralPath elders)) { 'WEG' }"));
    }

    /// <summary>The user's own repository elsewhere is left alone, also when a .git file in the work folder points to it.</summary>
    [Fact]
    public async Task ARepositoryElsewhereIsNotTouched()
    {
        if (!GitRunner.Present) return;
        var other = Path.Combine(outside, "r");
        Directory.CreateDirectory(other);
        await Git(other, "init", "-q");
        File.WriteAllText(Path.Combine(other, ".git", "hooks", "pre-commit"), "x");
        await Git(other, "config", "core.pager", "less");
        await Run($@"mkdir p | Out-Null; 'gitdir: {other}\.git' | Set-Content p\.git; 'y' | Add-Content '{other}\.git\config'; Remove-Item '{other}\.git\config'");
        Assert.True(File.Exists(Path.Combine(other, ".git", "hooks", "pre-commit")));
        Assert.Contains("pager", File.ReadAllText(Path.Combine(other, ".git", "config")));
    }

    /// <summary>Too many files to look through around every command: it runs as before, and says so.</summary>
    [Fact]
    public async Task AFolderTooLargeToLookThroughIsClosed()
    {
        for (int i = 0; i < 5; i++) File.WriteAllText(Path.Combine(root, $"{i}.txt"), "");
        var limit = FencedFolders.Limit;
        FencedFolders.Limit = 3;
        try
        {
            var o = await Run("'ok'");
            Assert.Contains("[ran without the fence: de werkmap heeft meer dan 3 bestanden]", o);
            Assert.EndsWith("[exit code 0]", o);
        }
        finally { FencedFolders.Limit = limit; }
    }

    [Fact]
    public void HarmlessGitSettings()
    {
        foreach (var k in new[] { "core.bare", "user.name", "remote.origin.url", "branch.a.b.merge", "submodule.x.url", "extensions.objectformat" }) Assert.True(GitGuard.Harmless(k), k);
        foreach (var k in new[] { "core.pager", "core.hookspath", "core.fsmonitor", "core.sshcommand", "core.editor", "alias.st", "include.path", "includeif.gitdir:/.path", "filter.x.clean",
            "remote.origin.uploadpack", "remote.origin.vcs", "submodule.x.update", "credential.helper", "gpg.program", "diff.x.textconv", "http.proxy", "x" }) Assert.False(GitGuard.Harmless(k), k);
    }

    [Fact]
    public void TheFileToolsKeepOutOfGit()
    {
        Assert.Throws<ToolError>(() => WorkspaceTools.WriteFile(".git/hooks/pre-commit", "x", false));
        Assert.Throws<ToolError>(() => WorkspaceTools.WriteFile("sub/.GIT/config", "x", false));
        Assert.Throws<ToolError>(() => WorkspaceTools.EditFile(".git/config", "a", "b"));
        WorkspaceTools.WriteFile(".gitignore", "x", false);
        Settings.Shared.SandboxCommands = false;
        WorkspaceTools.WriteFile(".git/config", "x", false);
    }

    // MARK: - the marks

    private static string Rights(string path) => (Directory.Exists(path) ? (FileSystemSecurity)new DirectoryInfo(path).GetAccessControl() : new FileInfo(path).GetAccessControl())
        .GetSecurityDescriptorSddlForm(AccessControlSections.Access);

    /// <summary>The marks change nothing for the user's own files, and go when the fence is switched off or the folder is not used any more.</summary>
    [Fact]
    public async Task TheMarksGoAgain()
    {
        if (!GitRunner.Present) return;
        await Git(root, "init", "-q");
        File.WriteAllText(Path.Combine(root, "a.txt"), "a");
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        string[] watched = [root, .. new[] { "a.txt", "sub", ".git", @".git\config" }.Select(p => Path.Combine(root, p))];
        var before = watched.Select(Rights).ToList();
        await Run("'b' | Set-Content b.txt");
        Assert.True(IntegrityLabel.Has(Path.Combine(root, "a.txt")));
        Assert.True(IntegrityLabel.Has(Path.Combine(root, "sub")));
        // a file the user makes is an ordinary one, until the next command
        File.WriteAllText(Path.Combine(root, "sub", "mijn.txt"), "");
        Assert.False(IntegrityLabel.Has(Path.Combine(root, "sub", "mijn.txt")));
        Assert.Contains(root, FencedFolders.Marked());

        FencedFolders.Tidy(all: false);
        Assert.True(IntegrityLabel.Has(root));
        FencedFolders.Tidy(all: false, DateTime.UtcNow.AddDays(31));
        Assert.Empty(FencedFolders.Marked());
        foreach (var e in new DirectoryInfo(root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)) Assert.False(IntegrityLabel.Has(e.FullName), e.FullName);
        Assert.False(IntegrityLabel.Has(root));
        Assert.Equal(before, watched.Select(Rights));
        // and it can start again
        Assert.EndsWith("[exit code 0]", await Run("'c' | Set-Content a.txt"));
        Assert.Equal("c", Text("a.txt")?.Trim());
    }

    /// <summary>A folder as the user makes one in C:\, where Windows gives every right but the one a mark needs.</summary>
    [Fact]
    public async Task AFolderInTheRootOfTheDisk()
    {
        var info = new DirectoryInfo(root);
        var rights = new DirectorySecurity();
        rights.SetSecurityDescriptorSddlForm("D:PAI(A;OICI;0x1301bf;;;AU)(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)", AccessControlSections.Access);
        info.SetAccessControl(rights);
        File.WriteAllText(Path.Combine(root, "a.txt"), "oud");
        var before = Rights(root);
        var o = await Run(@"'nieuw' | Set-Content a.txt; 'nee' | Set-Content ..\elders\x.txt");
        Assert.Equal("nieuw", Text("a.txt")?.Trim());
        Assert.False(File.Exists(Path.Combine(outside, "x.txt")), o);
        FencedFolders.Tidy(all: true);
        Assert.Equal(before, Rights(root));
    }
}
