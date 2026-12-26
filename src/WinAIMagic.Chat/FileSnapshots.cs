using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat;

/// <summary>What one step (or one answer) changed in the work folder: per file the content before and after, as objects in the app's own
/// store (FileSnapshots). Kept with the step, so the chat shows it and can put it back after a restart.</summary>
public sealed record FileChange
{
    /// <param name="Before">The content's id in the store; null: the file was not there.</param>
    /// <param name="Added">Lines added and removed; null for a binary file.</param>
    public sealed record Item(string Path, string? Before, string? After, int? Added = null, int? Removed = null);

    public string Folder { get; init; } = "";
    public List<Item> Files { get; init; } = [];
    /// <summary>Changed files that are too large to keep, so they cannot be put back.</summary>
    public List<string>? Skipped { get; init; }
    /// <summary>This change is itself a putting back.</summary>
    public bool? Restore { get; init; }

    /// <summary>Several changes as one: per file the first content before and the last content after. A file that ended as it began is
    /// left out.</summary>
    public static List<FileChange> Total(IEnumerable<FileChange> changes)
    {
        var folders = new List<(string Folder, List<string> Order, Dictionary<string, Item> Files, List<string> Skipped)>();
        foreach (var c in changes)
        {
            int i = folders.FindIndex(f => f.Folder.Equals(c.Folder, StringComparison.OrdinalIgnoreCase));
            if (i < 0)
            {
                i = folders.Count;
                folders.Add((c.Folder, [], new(StringComparer.OrdinalIgnoreCase), []));
            }
            var (_, order, files, skipped) = folders[i];
            foreach (var f in c.Files)
            {
                if (files.TryGetValue(f.Path, out var known)) files[f.Path] = known with { After = f.After, Added = null, Removed = null };
                else
                {
                    files[f.Path] = f;
                    order.Add(f.Path);
                }
            }
            skipped.AddRange((c.Skipped ?? []).Where(s => !skipped.Contains(s, StringComparer.OrdinalIgnoreCase)));
        }
        return [.. folders.Select(f => new FileChange
        {
            Folder = f.Folder,
            Files = [.. f.Order.Select(p => f.Files[p]).Where(x => x.Before != x.After)],
            Skipped = f.Skipped.Count == 0 ? null : f.Skipped,
        }).Where(c => c.Files.Count > 0 || c.Skipped != null)];
    }
}

/// <summary>Snapshots of the work folder in a store of the app's own (Paths.Snapshots), taken before and after each step that can change
/// files. It needs no git, which many PCs do not have, and never reads or writes the project's own .git.
/// <para>A file is kept as it is, byte for byte: compressed, under the SHA-256 of its content, once per content. A step holds the ids of
/// what it changed. Putting back touches only those files, so what the user did in other files stays.</para></summary>
public sealed class FileSnapshots
{
    public static FileSnapshots Shared { get; } = new(null);

    private readonly string? own;
    private readonly long maxFile, maxTotal;
    private readonly int maxFiles;
    /// <summary>The store: Paths.Snapshots, or a test's own.</summary>
    public string Store => own ?? Paths.Snapshots;

    /// <summary>The limits: a file above 50 MB is not kept (a model, a disk image), and a folder with more than 20,000 files or 1 GB gets no
    /// snapshot around a command, only of the files the model writes itself.</summary>
    public FileSnapshots(string? store = null, long maxFile = 50 << 20, int maxFiles = 20_000, long maxTotal = 1 << 30) =>
        (own, this.maxFile, this.maxFiles, this.maxTotal) = (store, maxFile, maxFiles, maxTotal);

    private sealed class Failure(string message) : IOException(message);

    /// <summary>Folders that a build or an install makes again: not kept.</summary>
    internal static readonly HashSet<string> Regenerated = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", ".venv", "venv", "__pycache__", ".next", ".gradle", ".tox", ".mypy_cache", ".pytest_cache", ".vs", "$RECYCLE.BIN", "System Volume Information",
    };

    /// <summary>The folders in `entries` to leave out. bin and obj are only a build's own beside a project file of .NET (elsewhere a bin
    /// often holds the user's scripts or programs), and so is target beside a Cargo.toml.</summary>
    internal static bool IsRegenerated(FolderEntry folder, List<FolderEntry> beside) =>
        Regenerated.Contains(folder.Name)
        || folder.Name.ToLowerInvariant() switch
        {
            "bin" or "obj" => beside.Exists(e => Path.GetExtension(e.Name).ToLowerInvariant() is ".csproj" or ".vbproj" or ".fsproj"),
            "target" => beside.Exists(e => e.Name.Equals("Cargo.toml", StringComparison.OrdinalIgnoreCase)),
            _ => false,
        };

    /// <summary>One file of a snapshot: the id of its content, or null when that is not kept (too large, locked, only in the cloud).</summary>
    private readonly record struct Kept(string? Id, long Size, long Written);

    /// <summary>What was last read of a file. Its dates and size say that it did not change since, so it is not read again.</summary>
    private readonly record struct Known(long Size, long Written, long Changed, string Id);

    private sealed class Folder(string root, string store)
    {
        public readonly string Root = root, Store = store;
        /// <summary>One thing at a time per folder: several agents of the Studio work in one.</summary>
        public readonly SemaphoreSlim Gate = new(1, 1);
        public Dictionary<string, Known> Known = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly ConcurrentDictionary<string, Folder> folders = new(StringComparer.OrdinalIgnoreCase);

    // MARK: - around a step

    /// <summary>Runs `step` with a snapshot before and after it. `paths`: only these files (relative to the folder); null: the whole
    /// folder (a command). Gives what changed, or why there is no snapshot. A snapshot that fails never stops the step.</summary>
    public async Task<(string Result, FileChange? Change, string? Problem)> AroundAsync(string folder, IReadOnlyList<string>? paths, Func<Task<string>> step)
    {
        Folder f;
        Dictionary<string, Kept> before;
        try
        {
            f = Open(folder);
            before = await Locked(f, () => Mark(f, paths)).ConfigureAwait(false);
        }
        catch (Exception e) when (IsExpected(e))
        {
            AppLog.Info("Momentopnamen", $"voor een stap in {folder}: {e.Message}");
            return (await step().ConfigureAwait(false), null, e.Message);
        }
        var result = await step().ConfigureAwait(false);
        try
        {
            return (result, await Locked(f, () => Difference(f, before, Mark(f, paths))).ConfigureAwait(false), null);
        }
        catch (Exception e) when (IsExpected(e))
        {
            AppLog.Info("Momentopnamen", $"na een stap in {folder}: {e.Message}");
            return (result, null, e.Message);
        }
    }

    private static bool IsExpected(Exception e) => e is Failure or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException;

    // MARK: - putting back

    /// <summary>The files of a change that changed again after it: that work goes too (it is kept in a new snapshot).</summary>
    public async Task<List<string>> PlanAsync(FileChange change)
    {
        var f = Open(change.Folder);
        return await Locked(f, () =>
        {
            var now = Mark(f, [.. change.Files.Select(x => x.Path)]);
            string? Now(string path) => now.TryGetValue(path, out var k) ? k.Id ?? "?" : null;
            return change.Files.Where(x => Now(x.Path) != x.After && Now(x.Path) != x.Before).Select(x => x.Path).ToList();
        }).ConfigureAwait(false);
    }

    /// <summary>Puts the files of a change back as they were before it. Gives that as a change of its own, so it can be undone the same way,
    /// and the files that could not be put back.</summary>
    public async Task<(FileChange? Change, List<string> Failed)> RestoreAsync(FileChange change)
    {
        var f = Open(change.Folder);
        return await Locked(f, () =>
        {
            List<string> paths = [.. change.Files.Select(x => x.Path)], failed = [];
            var before = Mark(f, paths);
            // what goes first, then what comes: a file can stand in the place of a folder
            foreach (var x in change.Files.OrderBy(x => x.Before == null ? 0 : 1))
            {
                bool there = before.TryGetValue(x.Path, out var now);
                if (there && now.Id != null ? now.Id == x.Before : !there && x.Before == null) continue;
                try { Put(f, x, there ? now : null); }
                catch (Exception e) when (IsExpected(e))
                {
                    AppLog.Info("Momentopnamen", $"{x.Path} niet teruggezet: {e.Message}");
                    failed.Add(x.Path);
                }
            }
            return (Difference(f, before, Mark(f, paths)) is { } made ? made with { Restore = true } : null, failed);
        }).ConfigureAwait(false);
    }

    private static void Put(Folder f, FileChange.Item x, Kept? now)
    {
        if (Path.IsPathRooted(x.Path) || x.Path.Split('\\', '/').Contains("..")) throw new Failure("outside the folder");
        var path = Path.Combine(f.Root, x.Path);
        // a folder on the way that became a link must not lead outside the work folder
        var parent = Path.GetDirectoryName(path)!;
        while (!Directory.Exists(parent)) parent = Path.GetDirectoryName(parent) ?? throw new Failure("no such drive");
        if (FolderWalk.FinalPath(parent) is not { } real || !FolderWalk.IsInside(real, f.Root)) throw new Failure("outside the folder");

        var stands = FolderWalk.Entry(path);
        // what stands there now must be in the snapshot just made, or it would be lost
        if (stands != null && now?.Id == null) throw new Failure("it is not in the snapshot (a folder, or too large)");
        var data = x.Before is { } id && !Links.IsLink(id) ? Read(f, id) : null;
        if (stands is { } s)
        {
            if (s.IsLink) Links.Remove(path);
            else
            {
                if ((s.Attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(FolderWalk.Long(path), s.Attributes & ~FileAttributes.ReadOnly);
                if (x.Before == null || data == null) File.Delete(FolderWalk.Long(path));
            }
        }
        if (x.Before == null) return;
        Directory.CreateDirectory(FolderWalk.Long(Path.GetDirectoryName(path)!));
        if (data == null) Links.Make(path, x.Before);
        else
        {
            AtomicFile.Write(FolderWalk.Long(path), data);
            if (stands is { IsLink: false } old && (old.Attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(FolderWalk.Long(path), old.Attributes);
        }
    }

    // MARK: - showing

    /// <summary>The change of one file as text (a unified diff), at most `limit` lines. Throws when the snapshot is gone.</summary>
    public async Task<string> DiffAsync(FileChange.Item x, string folder, int limit = 600)
    {
        var f = Open(folder);
        return await Locked(f, () =>
        {
            byte[] a = Content(f, x.Before), b = Content(f, x.After);
            if (TextDiff.Text(a) is not { } before || TextDiff.Text(b) is not { } after) return L("Binair bestand; de inhoud is veranderd.");
            var lines = TextDiff.Unified(before, after);
            if (lines.Count == 0) return L("Alleen de regeleinden of de codering zijn veranderd.");
            return string.Join("\n", lines.Take(limit)) + (lines.Count > limit ? "\n… " + L($"nog {lines.Count - limit} regels") : "");
        }).ConfigureAwait(false);
    }

    private static byte[] Content(Folder f, string? id) => id == null ? [] : Links.IsLink(id) ? Encoding.UTF8.GetBytes(id + "\n") : Read(f, id);

    // MARK: - keeping it small

    /// <summary>How long a change can be put back.</summary>
    public const int Days = 30;

    private static int Day(DateTime utc) => (int)(utc - DateTime.UnixEpoch).TotalDays;

    /// <summary>At the app's start: what is older than 30 days goes, and with it the store of a folder not used since then.</summary>
    public Task TidyAsync(DateTime? now = null) => Task.Run(async () =>
    {
        var today = Day(now ?? DateTime.UtcNow);
        IEnumerable<string> stores;
        try { stores = Directory.Exists(Store) ? Directory.GetDirectories(Store) : []; }
        catch (Exception e) when (IsExpected(e)) { return; }
        foreach (var dir in stores)
        {
            try
            {
                if (AtomicFile.ReadUtf8(Path.Combine(dir, "folder.txt")) is not { Length: > 0 } root) continue;
                var f = Open(root);
                await Locked(f, () => { Tidy(f, today); return true; }).ConfigureAwait(false);
            }
            catch (Exception e) when (IsExpected(e)) { AppLog.Info("Momentopnamen", $"opruimen van {dir}: {e.Message}"); }
        }
    });

    private static void Tidy(Folder f, int today)
    {
        var wanted = f.Known.Values.Select(k => k.Id).ToHashSet();
        int left = 0;
        foreach (var file in Directory.Exists(DaysOf(f)) ? Directory.GetFiles(DaysOf(f)) : [])
        {
            if (int.TryParse(Path.GetFileNameWithoutExtension(file), CultureInfo.InvariantCulture, out var day) && today - day > Days) { File.Delete(file); continue; }
            wanted.UnionWith(File.ReadAllLines(file));
            left++;
        }
        if (left == 0 && today - Day(File.GetLastWriteTimeUtc(Path.Combine(f.Store, "folder.txt"))) > Days)
        {
            Directory.Delete(f.Store, true);
            f.Known = new(StringComparer.OrdinalIgnoreCase);
            return;
        }
        // the folder as it was at the last step is no change, but keeping it for a while saves writing it all again
        foreach (var o in Directory.Exists(Path.Combine(f.Store, "objects")) ? new DirectoryInfo(Path.Combine(f.Store, "objects")).EnumerateFiles("*", SearchOption.AllDirectories) : [])
            if (!wanted.Contains(o.Directory!.Name + o.Name) && today - Day(o.LastWriteTimeUtc) > (o.Name.EndsWith(".tmp", StringComparison.Ordinal) ? 1 : Days)) o.Delete();
    }

    /// <summary>Every snapshot goes (Instellingen → Werkmap).</summary>
    public void Clear()
    {
        foreach (var f in folders.Values)
        {
            f.Gate.Wait();
            f.Known = new(StringComparer.OrdinalIgnoreCase);
            f.Gate.Release();
        }
        try { if (Directory.Exists(Store)) Directory.Delete(Store, true); }
        catch (Exception e) when (IsExpected(e)) { AppLog.Info("Momentopnamen", $"wissen: {e.Message}"); }
    }

    public long SizeOnDisk()
    {
        try { return Directory.Exists(Store) ? new DirectoryInfo(Store).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; }
        catch (Exception e) when (IsExpected(e)) { return 0; }
    }

    // MARK: - the store

    /// <summary>The store of a folder: its name and a hash of its path.</summary>
    internal string StoreOf(string root) => Path.Combine(Store,
        string.Concat(Path.GetFileName(root).Where(char.IsLetterOrDigit).Take(24)) + "-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant())))[..16]);

    private Folder Open(string folder)
    {
        var root = FolderWalk.Root(folder);
        return folders.GetOrAdd(root, r => new Folder(r, StoreOf(r)));
    }

    private static async Task<T> Locked<T>(Folder f, Func<T> work)
    {
        await f.Gate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(work).ConfigureAwait(false); }
        finally { f.Gate.Release(); }
    }

    private static string DaysOf(Folder f) => Path.Combine(f.Store, "days");
    private static string ObjectOf(Folder f, string id) => Path.Combine(f.Store, "objects", id[..2], id[2..]);
    // the first byte of an object. A crash of the PC can leave a file of zeros: that is no object, and it is written again
    private const byte Raw = (byte)'r', Packed = (byte)'z';

    /// <summary>Puts a content in the store and gives its id.</summary>
    private static string Write(Folder f, byte[] data)
    {
        var id = Convert.ToHexStringLower(SHA256.HashData(data));
        var file = ObjectOf(f, id);
        try
        {
            using var there = File.OpenRead(file);
            if (there.ReadByte() is Raw or Packed) return id;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var packed = new MemoryStream(data.Length / 2 + 16);
        packed.WriteByte(Packed);
        using (var z = new DeflateStream(packed, CompressionLevel.Fastest, true)) z.Write(data);
        var temporary = file + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        using (var o = File.Create(temporary))
        {
            if (packed.Length < data.Length) o.Write(packed.GetBuffer(), 0, (int)packed.Length);
            else
            {
                o.WriteByte(Raw);
                o.Write(data);
            }
        }
        File.Move(temporary, file, true);
        return id;
    }

    private static byte[] Read(Folder f, string id)
    {
        if (id.Length != 64 || !id.All(char.IsAsciiHexDigitLower)) throw new Failure("an unknown entry");
        var stored = File.ReadAllBytes(ObjectOf(f, id));
        byte[] data;
        if (stored.Length > 0 && stored[0] == Raw) data = stored[1..];
        else
        {
            var o = new MemoryStream();
            using (var z = new DeflateStream(new MemoryStream(stored, Math.Min(1, stored.Length), Math.Max(0, stored.Length - 1)), CompressionMode.Decompress)) z.CopyTo(o);
            data = o.ToArray();
        }
        return Convert.ToHexStringLower(SHA256.HashData(data)) == id ? data : throw new Failure("the snapshot is damaged");
    }

    // MARK: - reading the folder

    /// <summary>The folder (or only `paths`) as it is now, with every content in the store.</summary>
    private Dictionary<string, Kept> Mark(Folder f, IReadOnlyList<string>? paths)
    {
        var started = DateTime.UtcNow.ToFileTimeUtc();
        var found = new Dictionary<string, FolderEntry>(StringComparer.OrdinalIgnoreCase);
        if (paths == null) Walk(f.Root, found);
        else
            foreach (var p in paths)
                if (FolderWalk.Entry(Path.Combine(f.Root, p)) is { IsFolder: false } e) found[p] = e;
        if (!File.Exists(Path.Combine(f.Store, "folder.txt")))
        {
            Directory.CreateDirectory(f.Store);
            AtomicFile.Write(Path.Combine(f.Store, "folder.txt"), f.Root);
        }

        var mark = new Dictionary<string, Kept>(found.Count, StringComparer.OrdinalIgnoreCase);
        var fresh = new List<(string Path, FolderEntry Entry)>();
        foreach (var (path, e) in found)
        {
            if (e.IsLink) { if (Links.Id(Path.Combine(f.Root, path)) is { } link) mark[path] = new Kept(link, 0, 0); }
            else if (e.Size > maxFile || e.IsOnlineOnly) mark[path] = new Kept(null, e.Size, e.Written);
            else if (f.Known.TryGetValue(path, out var k) && k.Size == e.Size && k.Written == e.Written && k.Changed == e.Changed) mark[path] = new Kept(k.Id, e.Size, e.Written);
            else fresh.Add((path, e));
        }
        var read = new (string? Id, bool Gone)[fresh.Count];
        Parallel.For(0, fresh.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) }, i =>
        {
            try { read[i] = (Write(f, Content(Path.Combine(f.Root, fresh[i].Path))), false); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { read[i] = (null, !Directory.Exists(f.Store) ? throw new Failure(e.Message) : true); }
            // held by another program without sharing, or not ours to read: named when it changes, not kept
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && !IsFull(e)) { read[i] = (null, false); }
        });
        for (int i = 0; i < fresh.Count; i++)
        {
            var (path, e) = fresh[i];
            if (read[i].Gone) continue;
            mark[path] = new Kept(read[i].Id, e.Size, e.Written);
            // A file whose size and dates stay the same is not read again. Written twice within one tick of the file system's clock it
            // could keep them with another content, so a file changed just now is read again the next time. NTFS keeps the date of
            // change itself; on a disk without one (FAT, where dates go by two seconds) a program that sets the date back after a
            // write of the same size would be missed.
            if (read[i].Id is { } id && started - Math.Max(e.Written, e.Changed) > (e.Changed == 0 ? 40_000_000 : 1_000_000)) f.Known[path] = new Known(e.Size, e.Written, e.Changed, id);
            else f.Known.Remove(path);
        }
        if (paths == null && f.Known.Count > mark.Count)
            foreach (var gone in f.Known.Keys.Where(p => !mark.ContainsKey(p)).ToList()) f.Known.Remove(gone);
        return mark;
    }

    private static bool IsFull(Exception e) => (e.HResult & 0xFFFF) is 112 or 39;

    private static byte[] Content(string path)
    {
        using var s = new FileStream(FolderWalk.Long(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        var data = new byte[s.Length];
        int n = s.ReadAtLeast(data, data.Length, false);
        return n == data.Length ? data : data[..n];
    }

    /// <summary>Every file and link in the folder, without the folders a build makes again. It does not follow links. Throws when the
    /// folder is too large to do this around every command.</summary>
    private void Walk(string root, Dictionary<string, FolderEntry> found)
    {
        if (TooWide(root) is { } why) throw new Failure(why);
        long total = 0;
        var todo = new Stack<string>([""]);
        while (todo.TryPop(out var inside))
        {
            var entries = FolderWalk.List(Path.Combine(root, inside));
            if (entries == null) { if (inside.Length == 0) throw new Failure(L("de map is niet te lezen")); continue; }
            foreach (var e in entries)
            {
                var path = Path.Combine(inside, e.Name);
                if (e.IsFolder)
                {
                    // (the recordings are in no copy either)
                    if (!IsRegenerated(e, entries) && !(e.Name.Equals("Meetings", StringComparison.OrdinalIgnoreCase) && Paths.IsMeeting(Path.Combine(root, path)))) todo.Push(path);
                    continue;
                }
                // the .git file of a worktree is git's own
                if (e.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)) continue;
                found[path] = e;
                if (e.IsFile && e.Size <= maxFile && !e.IsOnlineOnly) total += e.Size;
                if (found.Count > maxFiles || total > maxTotal)
                    throw new Failure(L($"de werkmap is te groot (meer dan {maxFiles:N0} bestanden of {Math.Round(maxTotal / 1073741824.0, 1):0.#} GB)"));
            }
        }
    }

    /// <summary>Why a folder is too much to look through around every command: a whole drive, or the user's own folder.</summary>
    internal static string? TooWide(string root)
    {
        if (Path.GetPathRoot(root) is { } drive && drive.TrimEnd('\\').Equals(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return L("de werkmap is een hele schijf");
        return FolderWalk.IsInside(FolderWalk.Root(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), root) ? L("de werkmap is je hele gebruikersmap") : null;
    }

    // MARK: - comparing

    private static FileChange? Difference(Folder f, Dictionary<string, Kept> a, Dictionary<string, Kept> b)
    {
        var files = new List<FileChange.Item>();
        var skipped = new List<string>();
        foreach (var path in a.Keys.Concat(b.Keys.Where(p => !a.ContainsKey(p))).Order(StringComparer.OrdinalIgnoreCase))
        {
            Kept? before = a.TryGetValue(path, out var x) ? x : null, after = b.TryGetValue(path, out var y) ? y : null;
            if (before == after || before is { Id: { } same } && same == after?.Id) continue;
            if (before is { Id: null } || after is { Id: null })
            {
                // read once and not the other time (a program let it go), with the same size and date: no change
                if (before?.Size != after?.Size || before?.Written != after?.Written) skipped.Add(path);
                continue;
            }
            files.Add(new FileChange.Item(path, before?.Id, after?.Id));
        }
        if (files.Count == 0 && skipped.Count == 0) return null;
        // counting lines reads both contents again: enough for the files a person looks at
        for (int i = 0; i < Math.Min(files.Count, 500); i++)
        {
            var x = files[i];
            if ((x.Before is { } p && Links.IsLink(p)) || (x.After is { } q && Links.IsLink(q))) continue;
            if (TextDiff.Text(Content(f, x.Before)) is { } old && TextDiff.Text(Content(f, x.After)) is { } now)
            {
                var (added, removed) = TextDiff.Count(old, now);
                files[i] = x with { Added = added, Removed = removed };
            }
        }
        // what a change names stays for 30 days
        Directory.CreateDirectory(DaysOf(f));
        File.AppendAllLines(Path.Combine(DaysOf(f), Day(DateTime.UtcNow).ToString(CultureInfo.InvariantCulture) + ".txt"),
            files.SelectMany(x => new[] { x.Before, x.After }).OfType<string>().Where(id => !Links.IsLink(id)).Distinct());
        return new FileChange { Folder = f.Root, Files = files, Skipped = skipped.Count == 0 ? null : skipped };
    }

    /// <summary>Links and junctions in a snapshot: where they point, never what is behind them.</summary>
    private static class Links
    {
        private const string Junction = "junction ", Symbolic = "link ";
        public static bool IsLink(string id) => id.StartsWith(Junction, StringComparison.Ordinal) || id.StartsWith(Symbolic, StringComparison.Ordinal);

        public static string? Id(string path)
        {
            try
            {
                FileSystemInfo info = Directory.Exists(FolderWalk.Long(path)) || (File.GetAttributes(FolderWalk.Long(path)) & FileAttributes.Directory) != 0 ? new DirectoryInfo(path) : new FileInfo(path);
                return info.LinkTarget is not { } to ? null : (FolderWalk.Entry(path) is { Tag: MountPoint } ? Junction : Symbolic) + to;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }

        /// <summary>The link itself goes, not what it points to.</summary>
        public static void Remove(string path)
        {
            if ((File.GetAttributes(FolderWalk.Long(path)) & FileAttributes.Directory) != 0) Directory.Delete(FolderWalk.Long(path), false);
            else File.Delete(FolderWalk.Long(path));
        }

        public static void Make(string path, string id)
        {
            if (id.StartsWith(Symbolic, StringComparison.Ordinal))
            {
                // Windows asks administrator rights or developer mode for this one: then it is named as not put back
                var to = id[Symbolic.Length..];
                if (Directory.Exists(Path.Combine(Path.GetDirectoryName(path)!, to))) Directory.CreateSymbolicLink(path, to); else File.CreateSymbolicLink(path, to);
                return;
            }
            var target = id[Junction.Length..];
            Directory.CreateDirectory(path);
            byte[] name = Encoding.Unicode.GetBytes(@"\??\" + target), shown = Encoding.Unicode.GetBytes(target);
            var data = new byte[16 + name.Length + 2 + shown.Length + 2];
            BitConverter.TryWriteBytes(data.AsSpan(0), MountPoint);
            BitConverter.TryWriteBytes(data.AsSpan(4), (ushort)(data.Length - 8));
            BitConverter.TryWriteBytes(data.AsSpan(10), (ushort)name.Length);
            BitConverter.TryWriteBytes(data.AsSpan(12), (ushort)(name.Length + 2));
            BitConverter.TryWriteBytes(data.AsSpan(14), (ushort)shown.Length);
            name.CopyTo(data, 16);
            shown.CopyTo(data, 16 + name.Length + 2);
            using var handle = CreateFile(FolderWalk.Long(path), 0x40000000, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            if (handle.IsInvalid || !DeviceIoControl(handle, SetReparsePoint, data, data.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                Directory.Delete(path);
                throw new IOException($"the junction could not be made (error {error})");
            }
        }

        private const uint MountPoint = 0xA0000003, SetReparsePoint = 0x000900A4;
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
    }
}
