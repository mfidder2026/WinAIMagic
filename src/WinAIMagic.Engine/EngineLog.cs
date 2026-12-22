using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Engine;

/// <summary>Why an engine process ended, in words: a Windows crash code says nothing to whoever reads "code -1073741515".</summary>
public static class EngineFailure
{
    /// <summary>What a Windows exit code means, or null for a code of the engine's own.</summary>
    public static string? Meaning(int code) => unchecked((uint)code) switch
    {
        0xC0000135 => L("De engine kon een onderdeel (een DLL) niet vinden"),
        0xC000007B => L("Een onderdeel (een DLL) van de engine past niet bij deze pc"),
        0xC0000142 => L("Een onderdeel (een DLL) van de engine kon niet starten"),
        0xC000001D => L("De processor kent een instructie van de engine niet"),
        0xC0000005 or 0xC00000FD => L("De engine liep vast"),
        0xC0000409 => L("De engine brak zichzelf af"),
        0xC0000017 or 0xC000012D => L("Er was niet genoeg geheugen"),
        _ => null,
    };

    /// <summary>The code as Windows writes it: hex for a crash, a plain number for the engine's own.</summary>
    public static string CodeText(int code) =>
        code is < 0 or > 0xFFFF ? "0x" + unchecked((uint)code).ToString("X8", CultureInfo.InvariantCulture) : code.ToString(CultureInfo.InvariantCulture);

    /// <summary>The state after an exit nobody asked for: what the code means, and the last thing the engine said that tells why.</summary>
    public static string Stopped(int code, IReadOnlyList<string> tail)
    {
        string head = Meaning(code) is { } m ? $"{m} (code {CodeText(code)})" : L($"De engine stopte onverwacht (code {CodeText(code)})");
        return Why(tail) is { } last ? head + ": " + last : head + ".";
    }

    /// <summary>The line that explains: the last error, else the last line; never the command it was started with.</summary>
    public static string? Why(IReadOnlyList<string> tail)
    {
        var said = tail.Where(l => !l.StartsWith("$ ", StringComparison.Ordinal) && l.Trim().Length > 0).ToList();
        var line = said.LastOrDefault(l => LogLine.Kind(l) == LogKind.Error) ?? said.LastOrDefault();
        if (line == null) return null;
        line = line.Trim();
        return line.Length > 300 ? line[..297] + "…" : line;
    }
}

/// <summary>What a line of a log is, for its icon and colour on the Logboek page.</summary>
public enum LogKind { Info, Command, App, Error, Warning, Detail }

/// <summary>Sorts the lines of the engines' and the app's logs.</summary>
public static partial class LogLine
{
    [GeneratedRegex(@"\b(error|errors|failed|failure|fatal|abort|aborted|panic|cannot|could not|unable to|denied|mislukt|fout|kon niet)\b|exception\b|out of memory|not found|ErrorOutOf|traceback|startte niet|stopte onverwacht",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ErrorWords();

    [GeneratedRegex(@"\b(warn|warning|warnings|deprecated|waarschuwing)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WarningWords();

    // the engine's own word for a card that is nearly full (brief 7), in capitals
    [GeneratedRegex(@"\bLOW\b", RegexOptions.CultureInvariant)]
    private static partial Regex Low();

    [GeneratedRegex(@"^\s+(at |File "")|^\s*\.+\s*$|^\s*\^+\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex DetailLine();

    public static LogKind Kind(string line)
    {
        if (line.StartsWith("$ ", StringComparison.Ordinal)) return LogKind.Command;
        if (DetailLine().IsMatch(line)) return LogKind.Detail;
        // "warning: failed to mlock …": the engine itself calls it a warning
        if (line.TrimStart().StartsWith("warn", StringComparison.OrdinalIgnoreCase)) return LogKind.Warning;
        if (ErrorWords().IsMatch(line)) return LogKind.Error;
        if (WarningWords().IsMatch(line) || Low().IsMatch(line)) return LogKind.Warning;
        if (line.StartsWith("WinAIMagic:", StringComparison.Ordinal)) return LogKind.App;
        return LogKind.Info;
    }

    [GeneratedRegex(@"^\d{4}-\d\d-\d\dT\S+ \[(\w+)\] ", RegexOptions.CultureInvariant)]
    private static partial Regex AppLine();

    /// <summary>A line of the app's own log says itself what it is; the lines below it belong to it.</summary>
    public static LogKind KindOfApp(string line) => AppLine().Match(line) is { Success: true } m ? (m.Groups[1].Value == "FOUT" ? LogKind.Error : LogKind.App) : LogKind.Detail;

    /// <summary>The model's metadata dump: noise, and it carries the file's original names. Not in the tail, not on the Logboek page.</summary>
    public static bool IsNoise(string line) =>
        line.Contains("llama_model_loader:", StringComparison.Ordinal) || line.Contains("print_info: general.", StringComparison.Ordinal)
        || line.Contains("quantize.", StringComparison.Ordinal);
}

/// <summary>Follows a log another process writes: its end at first, then only what is new. A file that starts again (the engine
/// writes engine.log anew at every start) starts again here too.</summary>
public sealed class LogFollower(string path, int firstLines = 2000)
{
    /// <summary>The most read at first: the end of a large log is enough.</summary>
    private const long MaxBytes = 2_000_000;
    private long offset = -1;
    private string partial = "";
    private Decoder decoder = Encoding.UTF8.GetDecoder();

    public string Path { get; } = path;

    /// <summary>The next time reads the end again (Vernieuwen, a new start of the engine).</summary>
    public void Restart() => offset = -1;

    /// <summary>Reset: these lines take the place of what was shown; otherwise they come after it.</summary>
    public (bool Reset, List<string> Lines) Poll()
    {
        FileStream fs;
        try { fs = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            bool had = offset >= 0;
            offset = -1;
            partial = "";
            return (had, []);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (false, []); }
        using (fs)
        {
            long length = fs.Length;
            bool reset = offset < 0 || length < offset;
            if (!reset && length == offset) return (false, []);
            long from = reset ? Math.Max(0, length - MaxBytes) : offset;
            if (reset)
            {
                partial = "";
                decoder = Encoding.UTF8.GetDecoder();
            }
            var bytes = new byte[length - from];
            try
            {
                fs.Seek(from, SeekOrigin.Begin);
                fs.ReadExactly(bytes);
            }
            catch (Exception e) when (e is IOException or EndOfStreamException) { return (false, []); }
            offset = length;
            var chars = new char[decoder.GetCharCount(bytes, 0, bytes.Length)];
            decoder.GetChars(bytes, 0, bytes.Length, chars, 0);
            var pieces = (partial + new string(chars)).Split('\n');
            // the last piece has no line end yet: it waits for the rest
            partial = pieces[^1];
            var lines = pieces.Take(pieces.Length - 1).Skip(reset && from > 0 ? 1 : 0)
                .Select(l => LogFilter.Clean(l.TrimEnd('\r'))).Where(l => !LogLine.IsNoise(l)).ToList();
            if (lines.Count > firstLines) lines.RemoveRange(0, lines.Count - firstLines);
            return (reset, lines);
        }
    }
}
