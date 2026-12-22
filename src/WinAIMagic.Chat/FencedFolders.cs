using System.Collections.Concurrent;
using System.Text.Json;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat;

/// <summary>The work folders a fenced command may write in. Windows lets a program below the normal level write only in files that carry a
/// label of that level, so the app labels what is in the folder. The label changes nothing for the user and their own programs, and it
/// goes again when the fence is switched off or the folder was not used for a month.</summary>
internal static class FencedFolders
{
    /// <summary>A folder with more files is not marked: looking through it around every command would take seconds.</summary>
    internal static int Limit { get; set; } = 200_000;
    public const int Days = 30;

    /// <summary>One marked folder, while the app runs.</summary>
    internal sealed class Top(string path)
    {
        public readonly string Path = path;
        public readonly object Gate = new();
        /// <summary>Commands at work in it, and commands that left a program running.</summary>
        public int Commands, Programs;
        /// <summary>What has the label, with its date of change then: the same date means the same label, so it is not asked again.</summary>
        public ConcurrentDictionary<string, long> Known = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>The links in the place of git's folders that were there before the first command at work now.</summary>
        public HashSet<string> GitLinks = [];
    }

    private static readonly ConcurrentDictionary<string, Top> tops = new(StringComparer.OrdinalIgnoreCase);

    // MARK: - may this folder be marked

    /// <summary>Why commands in this folder run without the fence, or null. The user reads it in the settings, the model with the result.</summary>
    public static string? Refusal(string folder)
    {
        var root = FolderWalk.Root(folder);
        if (root.StartsWith(@"\\", StringComparison.Ordinal) || IsNetwork(root)) return L("de map staat op een netwerkschijf");
        if (FileSnapshots.TooWide(root) is { } wide) return wide;
        // the app's own settings and conversations must stay out of reach
        if (FolderWalk.IsInside(FolderWalk.Root(Paths.AppData), root)) return L("in de map staan de gegevens van WinAIMagic");
        return null;
    }

    private static bool IsNetwork(string root)
    {
        try { return Path.GetPathRoot(root) is { Length: > 0 } drive && new DriveInfo(drive).DriveType == DriveType.Network; }
        catch (Exception e) when (e is ArgumentException or IOException) { return false; }
    }

    // MARK: - around a command

    /// <summary>Marks the folders for a command. Null when it worked, else why not (then nothing is held).</summary>
    public static string? Enter(IReadOnlyList<Top> folders)
    {
        for (int i = 0; i < folders.Count; i++)
        {
            var top = folders[i];
            string? why;
            lock (top.Gate)
            {
                why = Mark(top);
                if (why == null && ++top.Commands == 1 && top.Programs == 0) Remember(top.Path, busy: true);
            }
            if (why == null) continue;
            foreach (var done in folders.Take(i)) Leave(done);
            return why;
        }
        return null;
    }

    public static Top At(string folder) => tops.GetOrAdd(FolderWalk.Root(folder), p => new Top(p));

    /// <summary>The command left a program running: until that ends, the programs in the folder keep the label it can write.</summary>
    public static void Hold(Top top) { lock (top.Gate) top.Programs++; }

    /// <summary>After a command (or the program it left): the last one out looks at git, and gives the user's programs their normal level
    /// back. Returns what was switched off in git.</summary>
    public static List<string> Leave(Top top, bool program = false)
    {
        lock (top.Gate)
        {
            if (program) top.Programs--; else top.Commands--;
            if (top.Commands > 0) return [];
            var told = Settle(top.Path, top.GitLinks, top.Programs == 0);
            if (top.Programs == 0) Remember(top.Path, busy: false);
            return told;
        }
    }

    /// <summary>Programs whose file has a level below normal start at that level, also when the user starts them.</summary>
    private static bool IsProgram(string name) => Path.GetExtension(name).ToLowerInvariant() is ".exe" or ".com" or ".scr";

    private static List<string> Settle(string root, HashSet<string>? links, bool programs)
    {
        var told = new List<string>();
        Walk(root, int.MaxValue, (folder, entries) =>
        {
            told.AddRange(GitGuard.Check(root, folder, entries, links));
            if (programs)
                foreach (var e in entries)
                    if (e.IsFile && IsProgram(e.Name) && IntegrityLabel.Has(Path.Combine(folder, e.Name)) == true) IntegrityLabel.Remove(Path.Combine(folder, e.Name));
        });
        return told;
    }

    /// <summary>Everything in the folder gets the label, except what git's guard keeps closed.</summary>
    private static string? Mark(Top top)
    {
        var root = top.Path;
        // a disk without rights (a USB stick) has no labels either, and everything on it can be written
        if (!HasRights(root)) return null;
        var todo = new List<(string Path, FolderEntry Entry)>();
        int count = 0;
        var links = new HashSet<string>();
        bool whole = Walk(root, Limit, (folder, entries) =>
        {
            if (top.Commands == 0)
            {
                // a program left running can write in git after its command was looked at
                GitGuard.Check(root, folder, entries, null);
                GitGuard.Links(folder, entries, links);
            }
            GitGuard.Close(root, folder, entries);
            foreach (var e in entries)
            {
                count++;
                if (e.IsLink || GitGuard.IsClosed(root, folder, entries, e)) continue;
                var path = Path.Combine(folder, e.Name);
                if (!top.Known.TryGetValue(path, out var when) || when != e.Changed) todo.Add((path, e));
            }
        });
        if (!whole) return L($"de werkmap heeft meer dan {Limit:N0} bestanden");
        if (top.Commands == 0) top.GitLinks = links;

        int error = IntegrityLabel.Has(root) == true ? 0 : IntegrityLabel.Set(root, true);
        if (error == AccessDenied && IntegrityLabel.AllowMarking(root))
        {
            Remember(root, rights: true);
            error = IntegrityLabel.Set(root, true);
        }
        if (error != 0)
        {
            AppLog.Info("Afscherming", $"{root} is niet te markeren (fout {error})");
            return L("je hebt niet genoeg rechten op de map");
        }
        var refused = new ConcurrentBag<string>();
        void All(IReadOnlyCollection<(string Path, FolderEntry Entry)> list) => Parallel.ForEach(list, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) }, x =>
        {
            if (IntegrityLabel.Has(x.Path) == true)
            {
                if (!IsProgram(x.Path)) top.Known[x.Path] = x.Entry.Changed;
            }
            else if (IntegrityLabel.Set(x.Path, x.Entry.IsFolder) == AccessDenied) refused.Add(x.Path);
        });
        All(todo);
        if (!refused.IsEmpty)
        {
            // files that came from elsewhere with rights of their own, or a folder where only the top could be marked
            var again = todo.Where(x => refused.Contains(x.Path)).ToList();
            refused.Clear();
            if (IntegrityLabel.AllowMarking(root)) { Remember(root, rights: true); All(again); } else foreach (var x in again) refused.Add(x.Path);
            if (!refused.IsEmpty) AppLog.Info("Afscherming", $"{refused.Count} bestanden in {root} blijven dicht voor commando's, zoals {refused.First()}");
        }
        if (top.Known.Count > count) top.Known.Clear();
        return null;
    }

    private const int AccessDenied = 5;

    /// <summary>Every folder from `root` down with what is in it, without following links. False when there are more than `limit` files.</summary>
    internal static bool Walk(string root, int limit, Action<string, List<FolderEntry>> visit)
    {
        int count = 0;
        var todo = new Stack<string>([root]);
        while (todo.TryPop(out var folder))
        {
            if (FolderWalk.List(folder) is not { } entries) continue;
            if ((count += entries.Count) > limit) return false;
            visit(folder, entries);
            foreach (var e in entries) if (e.IsFolder) todo.Push(Path.Combine(folder, e.Name));
        }
        return true;
    }

    private static bool HasRights(string root)
    {
        try { return new DriveInfo(Path.GetPathRoot(root)!).DriveFormat is "NTFS" or "ReFS"; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return true; }
    }

    // MARK: - taking the marks away

    /// <summary>The labels go, with the rights that were needed to put them there.</summary>
    internal static void Unmark(string root, bool rights)
    {
        if (!Directory.Exists(root) || !HasRights(root)) return;
        Walk(root, int.MaxValue, (folder, entries) =>
        {
            GitGuard.Open(folder, entries);
            foreach (var e in entries)
                if (!e.IsLink && IntegrityLabel.Has(Path.Combine(folder, e.Name)) == true) IntegrityLabel.Remove(Path.Combine(folder, e.Name));
        });
        if (IntegrityLabel.Has(root) == true) IntegrityLabel.Remove(root);
        if (rights) IntegrityLabel.ForgetMarking(root);
    }

    private sealed record Entry(string Path, DateTime Used, bool Rights = false, bool Busy = false);

    private static readonly object listGate = new();
    private static string ListFile => System.IO.Path.Combine(CommandSandbox.Folder, "folders.json");

    private static List<Entry> Read()
    {
        try { return AtomicFile.ReadUtf8(ListFile) is { } text ? JsonSerializer.Deserialize<List<Entry>>(text) ?? [] : []; }
        catch (JsonException) { return []; }
    }

    private static void Write(List<Entry> list)
    {
        try
        {
            Directory.CreateDirectory(CommandSandbox.Folder);
            AtomicFile.Write(ListFile, JsonSerializer.Serialize(list));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Info("Afscherming", $"de lijst met mappen: {e.Message}"); }
    }

    private static void Remember(string root, bool? busy = null, bool rights = false)
    {
        lock (listGate)
        {
            var list = Read();
            var old = list.Find(x => x.Path.Equals(root, StringComparison.OrdinalIgnoreCase));
            list.RemoveAll(x => x.Path.Equals(root, StringComparison.OrdinalIgnoreCase));
            list.Add(new Entry(root, DateTime.UtcNow, rights || old is { Rights: true }, busy ?? old is { Busy: true }));
            Write(list);
        }
    }

    /// <summary>The marked folders, for the settings.</summary>
    public static List<string> Marked() { lock (listGate) return [.. Read().Select(x => x.Path)]; }

    /// <summary>At the app's start, and when the fence is switched off: folders that no longer need the marks lose them, and a folder that a
    /// crash left in the middle of a command is put in order.</summary>
    public static void Tidy(bool all, DateTime? now = null)
    {
        List<Entry> list;
        lock (listGate) list = Read();
        foreach (var x in list)
        {
            var top = tops.GetOrAdd(x.Path, p => new Top(p));
            lock (top.Gate)
            {
                if (top.Commands + top.Programs > 0) continue;
                try
                {
                    if (all || !Directory.Exists(x.Path) || (now ?? DateTime.UtcNow) - x.Used > TimeSpan.FromDays(Days))
                    {
                        Unmark(x.Path, x.Rights);
                        top.Known.Clear();
                        lock (listGate) Write([.. Read().Where(y => !y.Path.Equals(x.Path, StringComparison.OrdinalIgnoreCase))]);
                    }
                    else if (x.Busy)
                    {
                        Settle(x.Path, null, true);
                        Remember(x.Path, busy: false);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Info("Afscherming", $"{x.Path}: {e.Message}"); }
            }
        }
    }
}
