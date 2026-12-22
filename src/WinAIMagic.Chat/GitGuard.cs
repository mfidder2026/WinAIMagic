using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using WinAIMagic.Core.Support;

namespace WinAIMagic.Chat;

/// <summary>The settings and hooks of the git repositories a command can reach. git runs what they name (a hook, core.pager, an alias) as the
/// user, outside the fence, the next time the user or their editor runs git in that folder. So:
/// <para>- of a repository that is there when the command starts, they do not get the fence's label: Windows refuses every change to them.
/// In the work folder's own .git they cannot be replaced either; a repository in a folder below can still be thrown away;</para>
/// <para>- a repository the command made (git init, git clone) needs them written. What a fenced program wrote carries the fence's label, so
/// after the command those hooks are switched off, settings that can start a program are taken out, and the rest is closed like any
/// other.</para></summary>
internal static class GitGuard
{
    /// <summary>What a switched-off hook, or the settings as they were, are called afterwards.</summary>
    public const string Off = ".winaimagic-off";

    // MARK: - looking

    private static FolderEntry? Find(List<FolderEntry> entries, string name)
    {
        foreach (var e in entries) if (e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return e;
        return null;
    }

    /// <summary>A git folder as git knows it, whatever it is called: a .git, a bare repository, a submodule's or worktree's own part.</summary>
    internal static bool IsRepository(List<FolderEntry> entries) =>
        Find(entries, "HEAD") != null && (Find(entries, "commondir") != null || Find(entries, "objects") != null && Find(entries, "refs") != null);

    private static bool IsRepository(string folder) => FolderWalk.List(folder) is { } entries && IsRepository(entries);

    /// <summary>The git folder of the work folder itself, or a worktree's shared one.</summary>
    private static bool IsMain(string root, string folder) =>
        folder.Equals(root, StringComparison.OrdinalIgnoreCase) || folder.Equals(Path.Combine(root, ".git"), StringComparison.OrdinalIgnoreCase);

    private static bool IsSetting(string name) => name.ToLowerInvariant() is "config" or "config.worktree" or "commondir";
    private static bool IsGit(string name) => name.Equals(".git", StringComparison.OrdinalIgnoreCase);
    private static bool IsHooks(string folder) => Path.GetFileName(folder).Equals("hooks", StringComparison.OrdinalIgnoreCase) && IsRepository(Path.GetDirectoryName(folder)!);

    /// <summary>The links that stand in the place of git's folders and files. The user may have made them; a new one is a command's.</summary>
    public static void Links(string folder, List<FolderEntry> entries, HashSet<string> found)
    {
        bool repository = IsRepository(entries);
        foreach (var e in entries)
            if (e.IsLink && (IsGit(e.Name) || repository && (IsSetting(e.Name) || e.Name.Equals("hooks", StringComparison.OrdinalIgnoreCase)))) found.Add(LinkId(folder, e));
    }

    private static string LinkId(string folder, FolderEntry e) => Path.Combine(folder, e.Name).ToUpperInvariant() + ">" + FolderWalk.FinalPath(Path.Combine(folder, e.Name));

    // MARK: - before a command

    /// <summary>Is this one kept closed: must it stay without the fence's label?</summary>
    public static bool IsClosed(string root, string folder, List<FolderEntry> entries, FolderEntry e)
    {
        if (e.IsFolder) return e.Name.Equals("hooks", StringComparison.OrdinalIgnoreCase) && IsMain(root, folder) && IsRepository(entries);
        return IsGit(e.Name) || IsSetting(e.Name) && IsRepository(entries) || IsHooks(folder);
    }

    /// <summary>Takes away the label that the hooks folder got from the folder it was made in, and the right to replace what is closed.</summary>
    public static void Close(string root, string folder, List<FolderEntry> entries)
    {
        bool pointer = folder.Equals(root, StringComparison.OrdinalIgnoreCase) && Find(entries, ".git") is { IsFile: true };
        bool main = IsMain(root, folder) && IsRepository(entries);
        if (main && Find(entries, "hooks") is { IsFolder: true } hooks && IntegrityLabel.Has(Path.Combine(folder, hooks.Name)) == true) IntegrityLabel.Remove(Path.Combine(folder, hooks.Name));
        if (main || pointer) IntegrityLabel.CloseFolder(folder, true);
    }

    /// <summary>The marks go: also the refusal to replace what is closed.</summary>
    public static void Open(string folder, List<FolderEntry> entries)
    {
        if (IsRepository(entries) || Find(entries, ".git") is { IsFile: true }) IntegrityLabel.CloseFolder(folder, false);
    }

    /// <summary>The git folder outside a worktree that it shares with its project, when the project knows this worktree: git writes its
    /// commits there. A .git file that names another repository opens nothing.</summary>
    public static string? SharedFolder(string root)
    {
        if (FolderWalk.Entry(Path.Combine(root, ".git")) is not { IsFile: true }) return null;
        if (Pointer(Path.Combine(root, ".git"), "gitdir:") is not { } own || Pointer(Path.Combine(own, "commondir"), "") is not { } shared) return null;
        // the worktree's own part names the worktree back, and lies in the shared folder
        if (Pointer(Path.Combine(own, "gitdir"), "") is not { } back || !back.Equals(FolderWalk.FinalPath(Path.Combine(root, ".git")), StringComparison.OrdinalIgnoreCase)) return null;
        return FolderWalk.IsInside(own, Path.Combine(shared, "worktrees")) && !FolderWalk.IsInside(shared, root) && IsRepository(shared) ? shared : null;
    }

    // MARK: - after a command

    /// <summary>Looks at one folder. What a fenced program made of git's settings and hooks there is cleaned and closed; gives what was
    /// switched off. `known`: the links that were there before the command (null: do not look at links).</summary>
    public static List<string> Check(string root, string folder, List<FolderEntry> entries, HashSet<string>? known)
    {
        var gone = new List<string>();
        bool Made(FolderEntry e) => e.IsLink ? known != null && !known.Contains(LinkId(folder, e)) : IntegrityLabel.Has(Path.Combine(folder, e.Name)) == true;
        string In(string name) => Path.Combine(folder, name);

        if (Find(entries, ".git") is { IsFolder: false } git && Made(git))
        {
            // it must lead to a repository that is looked at itself, or that no command can write
            if (LeadsWell(root, git.IsLink ? FolderWalk.FinalPath(In(git.Name)) : Pointer(In(git.Name), "gitdir:"))) { if (!git.IsLink) IntegrityLabel.Remove(In(git.Name)); }
            else if (Aside(In(git.Name))) gone.Add(".git");
        }
        if (IsRepository(entries))
        {
            foreach (var e in entries)
            {
                if (!IsSetting(e.Name) || !Made(e)) continue;
                var file = In(e.Name);
                if (e.Name.Equals("commondir", StringComparison.OrdinalIgnoreCase))
                {
                    if (!e.IsLink && LeadsWell(root, Pointer(file, ""))) IntegrityLabel.Remove(file);
                    else if (Aside(file)) gone.Add("commondir");
                }
                else if (!e.IsFile) { if (Aside(file)) gone.Add(e.Name); }
                else gone.AddRange(Clean(file));
            }
            if (Find(entries, "hooks") is { } hooks)
            {
                if (hooks.IsLink) { if (Made(hooks) && Aside(In(hooks.Name))) gone.Add("hooks"); }
                else if (hooks.IsFolder)
                    foreach (var h in FolderWalk.List(In(hooks.Name)) ?? [])
                    {
                        var file = Path.Combine(folder, hooks.Name, h.Name);
                        if (h.IsFolder || !h.IsLink && IntegrityLabel.Has(file) != true) continue;
                        if (!h.Name.EndsWith(".sample", StringComparison.OrdinalIgnoreCase) && !h.Name.EndsWith(Off, StringComparison.OrdinalIgnoreCase) && Aside(file)) gone.Add($"hook {h.Name}");
                        else if (!h.IsLink) IntegrityLabel.Remove(file);
                    }
            }
        }
        if (gone.Count == 0) return [];
        var where = Path.GetRelativePath(root, folder);
        AppLog.Info("Afscherming", $"uitgezet in git ({folder}): {string.Join(", ", gone)}");
        return [$"{where}: {string.Join(", ", gone)}"];
    }

    private static bool LeadsWell(string root, string? target)
    {
        if (target == null || !IsRepository(target)) return false;
        var shared = File.Exists(Path.Combine(target, "commondir")) ? Pointer(Path.Combine(target, "commondir"), "") : target;
        if (shared == null || FolderWalk.List(shared) is not { } entries || Find(entries, "commondir") != null || !IsRepository(entries)) return false;
        return new[] { target, shared }.All(f => FolderWalk.IsInside(f, root) || !IntegrityLabel.IsLowered(f));
    }

    /// <summary>The path in a small file of git (`gitdir: …`, commondir), against the folder the file is in.</summary>
    private static string? Pointer(string file, string prefix)
    {
        try
        {
            if (FolderWalk.Entry(file) is not { IsFile: true, Size: < 65_536 }) return null;
            var text = AtomicFile.ReadUtf8(file);
            if (text == null || !text.StartsWith(prefix, StringComparison.Ordinal)) return null;
            var path = text[prefix.Length..].Trim();
            return path.Length == 0 || path.Contains('\0') ? null : FolderWalk.FinalPath(Path.GetFullPath(path.Replace('/', '\\'), Path.GetDirectoryName(file)!));
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { return null; }
    }

    private static string FreeName(string path)
    {
        var to = path + Off;
        for (int n = 2; FolderWalk.Entry(to) != null; n++) to = $"{path}-{n}{Off}";
        return to;
    }

    private static bool Aside(string path)
    {
        var to = FreeName(path);
        try
        {
            // (a link: the link itself)
            if ((File.GetAttributes(path) & FileAttributes.Directory) != 0) Directory.Move(path, to); else File.Move(path, to);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Afscherming", $"{path}: {e.Message}");
            return false;
        }
    }

    /// <summary>Takes the settings that can start a program out of a file with settings, and keeps the file as it was beside it.</summary>
    private static List<string> Clean(string file)
    {
        var gone = new List<string>();
        var keys = Keys(file);
        if (keys == null) { if (Aside(file)) gone.Add(Path.GetFileName(file)); return gone; }
        var bad = keys.Where(k => !Harmless(k)).Distinct().Order(StringComparer.Ordinal).ToList();
        if (bad.Count > 0)
        {
            try
            {
                var copy = FreeName(file);
                File.Copy(file, copy);
                foreach (var k in bad) Git("config", "--file", file, "--unset-all", k);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Error("Afscherming", $"{file}: {e.Message}"); }
            if (Keys(file) is { } left && left.All(Harmless)) gone.AddRange(bad.Select(k => $"setting {k}"));
            else if (Aside(file)) { gone.Add(Path.GetFileName(file)); return gone; }
        }
        IntegrityLabel.Remove(file);
        return gone;
    }

    private static List<string>? Keys(string file) =>
        Git("config", "--file", file, "--no-includes", "--null", "--list") is { } text ? [.. text.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('\n')[0])] : null;

    private static readonly Dictionary<string, HashSet<string>> Allowed = new()
    {
        ["core"] = ["repositoryformatversion", "filemode", "bare", "logallrefupdates", "ignorecase", "precomposeunicode", "symlinks", "worktree", "autocrlf", "eol", "safecrlf",
            "quotepath", "sparsecheckout", "sparsecheckoutcone", "sharedrepository", "compression", "longpaths", "fscache", "untrackedcache", "preloadindex", "hidedotfiles"],
        ["extensions"] = ["objectformat", "compatobjectformat", "refstorage", "worktreeconfig", "partialclone", "relativeworktrees", "preciousobjects", "noop"],
        ["user"] = ["name", "email"], ["author"] = ["name", "email"], ["committer"] = ["name", "email"],
        ["remote"] = ["url", "pushurl", "fetch", "push", "tagopt", "prune", "mirror", "promisor", "partialclonefilter"],
        ["branch"] = ["remote", "merge", "pushremote", "rebase", "description"],
        ["submodule"] = ["url", "active", "branch"],
        ["pull"] = ["rebase", "ff"], ["push"] = ["default", "autosetupremote", "followtags"], ["fetch"] = ["prune", "prunetags"],
        ["merge"] = ["ff", "conflictstyle"], ["init"] = ["defaultbranch"], ["rerere"] = ["enabled"], ["commit"] = ["gpgsign"], ["tag"] = ["gpgsign"],
    };

    /// <summary>Settings that name no program and no other file with settings. Everything else goes: git gets new ones.</summary>
    internal static bool Harmless(string key)
    {
        var parts = key.Split('.');
        if (parts.Length < 2) return false;
        var section = parts[0].ToLowerInvariant();
        return section is "advice" or "color" || Allowed.TryGetValue(section, out var names) && names.Contains(parts[^1].ToLowerInvariant());
    }

    /// <summary>git on one file with settings, in no repository. Null when it failed, or git is not on this PC.</summary>
    private static string? Git(params string[] args)
    {
        if (GitRunner.Exe is not { } git) return null;
        var info = new ProcessStartInfo(git, args)
        {
            WorkingDirectory = Environment.SystemDirectory, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var name in info.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList()) info.Environment.Remove(name);
        info.Environment["GIT_CONFIG_GLOBAL"] = "NUL";
        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        try
        {
            using var p = Process.Start(info)!;
            p.StandardInput.Close();
            p.ErrorDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0 ? text : null;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException) { return null; }
    }
}
