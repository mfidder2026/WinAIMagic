using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WinAIMagic.Core.Support;

namespace WinAIMagic.Chat;

// The Studio's harness: what lies around the models so that they learn from each other, check each other and get to the best result.
// - a mistake made once becomes a lesson every later agent reads (StudioLessons);
// - a fixed check that gives the same answer every time runs after each agent, so a report "it works" always comes with a real build
//   or test (StudioCheck);
// - a step can be tried twice at once, each attempt in its own git worktree and on another model, and the attempt that passes the check
//   is kept (StudioAttempts);
// - the state lives in plain files and git, which the Studio screen reads (StudioBoard).

/// <summary>What the team learned: one line per lesson, in LESSONS.md in the project folder, and the lessons for every project in the
/// Studio's own folder. A new agent gets them with its task.</summary>
public static class StudioLessons
{
    public const string FileName = "LESSONS.md";
    public static string Global => Path.Combine(Paths.StudioRoles, FileName);
    public static string In(string folder) => Path.Combine(folder, FileName);

    private static readonly Regex Author = new(@"\s*_\([^)]*\)_$", RegexOptions.Compiled);

    /// <summary>The lessons in a file: its lines that start with "- ", without the name of the agent that wrote them ("_(tester-1)_").</summary>
    public static List<string> Read(string file) =>
        [.. (AtomicFile.ReadUtf8(file) ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("- ", StringComparison.Ordinal))
            .Select(l => Author.Replace(l[2..], "").Trim()).Where(l => l.Length > 0)];

    /// <summary>Adds a lesson, unless the file already has it. Returns false for an empty or known lesson.</summary>
    public static bool Add(string lesson, string agent, string file, string title)
    {
        var text = lesson.Replace("\r", "").Replace('\n', ' ').Trim();
        if (text.Length < 8 || Read(file).Exists(l => l.Equals(text, StringComparison.OrdinalIgnoreCase))) return false;
        var current = AtomicFile.ReadUtf8(file) is { Length: > 0 } c ? c : $"# {title}\n\n";
        if (!current.EndsWith('\n')) current += "\n";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            AtomicFile.Write(file, current + $"- {text} _({agent})_\n");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The lessons that go with a new task: the newest of the project and of all projects.</summary>
    public static string ForTask(string folder, string? global = null)
    {
        var own = Read(In(folder)).TakeLast(30).ToList();
        var all = Read(global ?? Global).TakeLast(15).Where(l => !own.Contains(l)).ToList();
        if (own.Count + all.Count == 0) return "";
        return "\n\n## Lessons of the team\nEach one comes from a mistake made earlier; do not make it again.\n"
            + string.Join("\n", own.Concat(all).Select(l => "- " + l));
    }
}

/// <summary>The project's fixed check: a command (build, tests) that says by its exit code whether the work holds.</summary>
public static class StudioCheck
{
    public sealed record Result(bool Passed, string Output, double Seconds);

    /// <summary>Runs the check in `folder`, behind the fence like every command an agent wrote. Passed: exit code 0.</summary>
    public static async Task<Result> RunAsync(string command, string folder, int timeout = 600, CancellationToken ct = default)
    {
        var clock = Stopwatch.StartNew();
        var text = await CommandRunner.RunAsync(command, folder, timeout, ct, new CommandOwner(ChatClient.RunConversation, Studio: true)).ConfigureAwait(false);
        return new Result(text.EndsWith("[exit code 0]", StringComparison.Ordinal), Tail(text, 40), clock.Elapsed.TotalSeconds);
    }

    public static string Tail(string text, int lines)
    {
        var all = text.Split('\n');
        return all.Length <= lines ? text : "…\n" + string.Join("\n", all[^lines..]);
    }

    /// <summary>The check's result as the director reads it beside an agent's report.</summary>
    public static string Report(Result r, string command) =>
        $"Harness check `{command}`: {(r.Passed ? "PASSED" : "FAILED")}" + string.Create(CultureInfo.InvariantCulture, $" ({r.Seconds:0} s)")
        + (r.Passed ? "" : $"\n```\n{r.Output}\n```");
}

/// <summary>git, for the app's own steps in a project (attempts, the board): without the hooks and helper programs that the project's own
/// settings could name.</summary>
public static class GitRunner
{
    private static readonly Lazy<string?> Found = new(() => (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Append(@"C:\Program Files\Git\cmd")
        .Select(d => { try { return Path.Combine(d, "git.exe"); } catch (ArgumentException) { return ""; } }).FirstOrDefault(File.Exists));
    public static bool Present => Found.Value != null;
    internal static string? Exe => Found.Value;

    public static async Task<(bool Ok, string Out)> RunAsync(string folder, params string[] args)
    {
        if (Found.Value is not { } git) return (false, "git is not on this PC.");
        var info = new ProcessStartInfo(git)
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "-c", "core.hooksPath=/dev/null", "-c", "core.fsmonitor=false", "-c", "core.quotepath=false", "-c", "commit.gpgsign=false" }.Concat(args)) info.ArgumentList.Add(a);
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        try
        {
            using var p = Process.Start(info)!;
            p.StandardInput.Close();
            var both = new[] { p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync() };
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try { await p.WaitForExitAsync(limit.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { p.Kill(true); return (false, "git did not finish within 2 minutes."); }
            var text = await Task.WhenAll(both).ConfigureAwait(false);
            bool ok = p.ExitCode == 0;
            // a warning about line ends is no part of the answer
            return (ok, (ok ? text[0] : (text[1] + text[0])).Trim());
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return (false, e.Message); }
    }
}

/// <summary>Two (or three) attempts at one step, each in a git worktree of its own outside the project folder.</summary>
public static class StudioAttempts
{
    private static readonly string[] Author = ["-c", "user.name=WinAIMagic Studio", "-c", "user.email=studio@winaimagic.local"];

    /// <summary>Why attempts cannot start in `folder`, or null: it must be a git repository with everything committed, or the attempts
    /// would miss the work that is not.</summary>
    public static async Task<string?> RefusalAsync(string folder)
    {
        if (!(await GitRunner.RunAsync(folder, "rev-parse", "--verify", "HEAD").ConfigureAwait(false)).Ok)
            return "Attempts need a git repository with at least one commit in the project folder. Run git init, git add -A and git commit first.";
        var status = await GitRunner.RunAsync(folder, "status", "--porcelain").ConfigureAwait(false);
        return status.Out.Length == 0 ? null
            : $"The project folder has changes that are not committed, and the attempts would not have them:\n{TextLimit.Prefix(status.Out, 800)}\nCommit them first (git add -A; git commit -m \"...\"), then start the attempts again.";
    }

    /// <summary>A worktree for one attempt, on a new branch from HEAD.</summary>
    public static async Task<(string Path, string Branch)> CreateAsync(string folder, string project, string name, string? root = null)
    {
        var path = Path.Combine(root ?? Paths.StudioAttempts, project, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (Directory.Exists(path)) await RemoveTree(folder, path).ConfigureAwait(false);
        var branch = $"studio/{name}-{Guid.NewGuid().ToString("N")[..6]}";
        var r = await GitRunner.RunAsync(folder, "worktree", "add", "-b", branch, path, "HEAD").ConfigureAwait(false);
        return r.Ok ? (path, branch) : throw new InvalidOperationException("git worktree add: " + r.Out);
    }

    /// <summary>Commits what an attempt made, so it can be compared and merged. Returns the change in short (git diff --stat).</summary>
    public static async Task<string> CommitAsync(string path, string name)
    {
        await GitRunner.RunAsync(path, "add", "-A").ConfigureAwait(false);
        await GitRunner.RunAsync(path, [.. Author, "commit", "-q", "--allow-empty", "-m", $"Studio: attempt {name}"]).ConfigureAwait(false);
        var stat = await GitRunner.RunAsync(path, "diff", "--stat", "HEAD~1", "HEAD").ConfigureAwait(false);
        return stat.Out.Length == 0 ? "(no changes)" : stat.Out;
    }

    /// <summary>Merges a chosen attempt into the project folder. Null when it worked, else why not (the merge is undone).</summary>
    public static async Task<string?> MergeAsync(string folder, string branch, string name)
    {
        if (await RefusalAsync(folder).ConfigureAwait(false) is { } why) return why;
        var r = await GitRunner.RunAsync(folder, [.. Author, "merge", "--no-ff", "--no-edit", "-m", $"Studio: {name} chosen", branch]).ConfigureAwait(false);
        if (r.Ok) return null;
        await GitRunner.RunAsync(folder, "merge", "--abort").ConfigureAwait(false);
        return $"The merge of {name} did not go cleanly, so it was undone:\n{TextLimit.Prefix(r.Out, 1500)}";
    }

    /// <summary>Removes an attempt's worktree and branch.</summary>
    public static async Task RemoveAsync(string folder, string path, string branch)
    {
        await RemoveTree(folder, path).ConfigureAwait(false);
        await GitRunner.RunAsync(folder, "branch", "-D", branch).ConfigureAwait(false);
    }

    private static async Task RemoveTree(string folder, string path)
    {
        await GitRunner.RunAsync(folder, "worktree", "remove", "--force", path).ConfigureAwait(false);
        // a program of the attempt may still hold a file: what git left goes here, or stays until the next time
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Info("Studio", $"{path}: {e.Message}"); }
        await GitRunner.RunAsync(folder, "worktree", "prune").ConfigureAwait(false);
    }

    /// <summary>The group an attempt belongs to: "programmeur-3a" → "programmeur-3".</summary>
    public static string GroupOf(string name) =>
        name.Length > 1 && name[^1] is 'a' or 'b' or 'c' && char.IsAsciiDigit(name[^2]) ? name[..^1] : name;
}

/// <summary>What the Studio screen shows of a project: the "Klaar als" checks with their last result, the rounds in git and the lessons.
/// Read from the files the team writes.</summary>
public sealed record StudioBoard(IReadOnlyList<StudioBoard.CheckLine> Checks, IReadOnlyList<StudioBoard.Commit> Commits, IReadOnlyList<string> Lessons)
{
    public static readonly StudioBoard Empty = new([], [], []);

    /// <param name="Passed">true PASS, false FAIL, null not tested yet.</param>
    public sealed record CheckLine(int Id, string Text, bool? Passed);
    public sealed record Commit(string Id, string Subject, DateTimeOffset At);

    public int Passed => Checks.Count(c => c.Passed == true);
    public int Failed => Checks.Count(c => c.Passed == false);

    private static readonly Regex Numbered = new(@"^(?:\*\*)?(\d{1,3})[.)](?:\*\*)?\s+(.+)$", RegexOptions.Compiled);
    private static readonly Regex Outcome = new(@"\b(PASS|FAIL)\b", RegexOptions.Compiled);
    private static readonly Regex Number = new(@"(?:^|[^\w$#.])(\d{1,3})(?![\d.,]?\d)", RegexOptions.Compiled);

    /// <summary>The numbered list under "Klaar als" (or "Done when") in DESIGN.md.</summary>
    public static List<(int Id, string Text)> ChecksIn(string design)
    {
        var list = new List<(int, string)>();
        bool inList = false;
        foreach (var line in design.Split('\n'))
        {
            var t = line.Trim();
            var lower = t.ToLowerInvariant();
            if (lower.Contains("klaar als") || lower.Contains("done when") || lower.Contains("klaar-als"))
            {
                inList = true;
                list.Clear();
                continue;
            }
            if (!inList) continue;
            if (t.StartsWith('#') && list.Count > 0) break;
            if (Numbered.Match(t) is { Success: true } m)
                list.Add((int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value.Replace("**", "").Replace("`", "")));
        }
        return list;
    }

    /// <summary>PASS or FAIL per number in TESTREPORT.md: the first number on a line and the first PASS or FAIL on it. A later line about
    /// the same number wins.</summary>
    public static Dictionary<int, bool> ResultsIn(string report)
    {
        var found = new Dictionary<int, bool>();
        foreach (var line in report.Split('\n'))
            if (Outcome.Match(line) is { Success: true } status && Number.Match(line) is { Success: true } number)
                found[int.Parse(number.Groups[1].Value, CultureInfo.InvariantCulture)] = status.Value == "PASS";
        return found;
    }

    /// <summary>The board of a project folder (reads files and git; not on the UI thread).</summary>
    public static async Task<StudioBoard> LoadAsync(string folder)
    {
        var results = ResultsIn(AtomicFile.ReadUtf8(Path.Combine(folder, "TESTREPORT.md")) ?? "");
        var checks = ChecksIn(AtomicFile.ReadUtf8(Path.Combine(folder, "DESIGN.md")) ?? "")
            .Select(c => new CheckLine(c.Id, c.Text, results.TryGetValue(c.Id, out var ok) ? ok : null)).ToList();
        var commits = new List<Commit>();
        if (Directory.Exists(Path.Combine(folder, ".git")) || File.Exists(Path.Combine(folder, ".git")))
        {
            var log = await GitRunner.RunAsync(folder, "log", "-n", "12", "--pretty=format:%h%x09%s%x09%ct").ConfigureAwait(false);
            if (log.Ok)
                commits.AddRange(log.Out.Split('\n').Select(l => l.Trim().Split('\t')).Where(p => p.Length == 3)
                    .Select(p => new Commit(p[0], p[1], DateTimeOffset.FromUnixTimeSeconds(long.TryParse(p[2], out var at) ? at : 0))));
        }
        return new StudioBoard(checks, commits, StudioLessons.Read(StudioLessons.In(folder)));
    }
}
