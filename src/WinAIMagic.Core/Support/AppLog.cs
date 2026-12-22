using System.IO.Compression;
using System.Text;

namespace WinAIMagic.Core.Support;

/// <summary>The app's own log (app.log): what went wrong, with the time, so a failure can be traced afterwards. The engines write
/// their own logs (engine*.log, image.log); the Log page shows them all.</summary>
public static class AppLog
{
    /// <summary>Past this size the oldest half is dropped.</summary>
    public const int MaxBytes = 1_000_000;

    private static readonly object Gate = new();
    /// <summary>The tests make engines fail on purpose: nothing goes to a log unless a test names the file.</summary>
    public static bool UnderTests { get; } = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name is { } n && (n.StartsWith("xunit", StringComparison.OrdinalIgnoreCase) || n == "testhost"));

    public static void Error(string area, string text) => Write("FOUT", area, text);
    public static void Info(string area, string text) => Write("info", area, text);

    public static void Write(string level, string area, string text, string? to = null)
    {
        if (to == null && UnderTests) return;
        var file = to ?? Paths.AppLog;
        var line = $"{DateTimeOffset.Now:yyyy-MM-dd'T'HH:mm:sszzz} [{level}] {area}: {text.Replace("\r\n", "\n").Replace("\n", "\n    ")}\n";
        lock (Gate)
        {
            try { Append(line, file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void Append(string line, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        var bytes = Encoding.UTF8.GetBytes(line);
        if (f.Length + bytes.Length > MaxBytes)
        {
            // keep the newest half, from the start of a line
            var rest = new byte[Math.Min(MaxBytes / 2, f.Length)];
            f.Seek(-rest.Length, SeekOrigin.End);
            f.ReadExactly(rest);
            int from = Array.IndexOf(rest, (byte)'\n') + 1;
            f.SetLength(0);
            f.Write(rest, from, rest.Length - from);
        }
        f.Seek(0, SeekOrigin.End);
        f.Write(bytes);
    }

    /// <summary>The log of the run before, as name.previous.log, so a failure is still there after a new start.</summary>
    public static void KeepPrevious(string log)
    {
        try
        {
            if (new FileInfo(log) is { Exists: true, Length: > 0 }) File.Move(log, Path.ChangeExtension(log, ".previous.log"), true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Every log of the app, the app's own first, then the newest.</summary>
    public static IReadOnlyList<string> Files(string? folder = null)
    {
        try
        {
            return [.. new DirectoryInfo(folder ?? Paths.AppData).EnumerateFiles("*.log")
                .OrderByDescending(f => f.Name == "app.log").ThenByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Every log in one zip, to send along with a problem; `texts` are what has no file (name, text). A log an engine writes
    /// to at this moment goes in as far as it is. Null when it worked, else why not.</summary>
    public static string? SaveAll(string zip, IEnumerable<(string Name, string Text)> texts, string? folder = null)
    {
        try
        {
            using var o = new ZipArchive(new FileStream(zip, FileMode.Create), ZipArchiveMode.Create);
            foreach (var (name, text) in texts)
            {
                using var w = new StreamWriter(o.CreateEntry(string.Join("-", name.Split(Path.GetInvalidFileNameChars()))).Open());
                w.Write(text);
            }
            foreach (var log in Files(folder))
            {
                FileStream f;
                try { f = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                using (f)
                using (var into = o.CreateEntry(Path.GetFileName(log)).Open()) f.CopyTo(into);
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
    }

    /// <summary>The end of a log, at most `bytes` long, starting on a whole line.</summary>
    public static string Tail(string file, int bytes = 300_000)
    {
        try
        {
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long start = Math.Max(0, f.Length - bytes);
            f.Seek(start, SeekOrigin.Begin);
            var data = new byte[(int)(f.Length - start)];
            int n = f.ReadAtLeast(data, data.Length, false);
            int from = start > 0 ? Array.IndexOf(data, (byte)'\n', 0, n) + 1 : 0;
            return Encoding.UTF8.GetString(data, from, n - from);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }
}
