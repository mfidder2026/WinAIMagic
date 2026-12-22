using System.Text;

namespace WinAIMagic.Chat;

/// <summary>The difference between two texts by line, as git shows it: for the changes under an answer.</summary>
internal static class TextDiff
{
    /// <summary>More edits than this are not worked out: what lies between then counts as replaced.</summary>
    private const int MaxEdits = 3000;
    private const int MaxLines = 100_000;

    /// <summary>The bytes as text (UTF-8, or UTF-16 with its mark, which Windows PowerShell writes); null for a binary file.</summary>
    public static string? Text(byte[] d)
    {
        if (d.Length >= 2 && d[0] == 0xFF && d[1] == 0xFE) return Encoding.Unicode.GetString(d, 2, d.Length - 2);
        if (d.Length >= 2 && d[0] == 0xFE && d[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(d, 2, d.Length - 2);
        if (Array.IndexOf(d, (byte)0, 0, Math.Min(d.Length, 8000)) >= 0) return null;
        int bom = d.Length >= 3 && d[0] == 0xEF && d[1] == 0xBB && d[2] == 0xBF ? 3 : 0;
        return Encoding.UTF8.GetString(d, bom, d.Length - bom);
    }

    private static string[] Lines(string text)
    {
        if (text.Length == 0) return [];
        var lines = text.Split('\n');
        // a line end at the end of the file starts no new line
        if (lines[^1].Length == 0) lines = lines[..^1];
        for (int i = 0; i < lines.Length; i++) lines[i] = lines[i].TrimEnd('\r');
        return lines;
    }

    public static (int Added, int Removed) Count(string before, string after)
    {
        var (a, b) = (Lines(before), Lines(after));
        var edits = Edits(a, b);
        return (edits.Sum(e => e.Added), edits.Sum(e => e.Removed));
    }

    /// <summary>Lines with "+", "-" or " " in front, in blocks with three lines around each change. Empty when no line differs.</summary>
    public static List<string> Unified(string before, string after, int context = 3)
    {
        var (a, b) = (Lines(before), Lines(after));
        var edits = Edits(a, b);
        var output = new List<string>();
        for (int i = 0; i < edits.Count;)
        {
            // edits with no more than the lines around them between them share a block
            int last = i;
            while (last + 1 < edits.Count && edits[last + 1].A - (edits[last].A + edits[last].Removed) <= 2 * context) last++;
            int from = Math.Max(0, edits[i].A - context), to = Math.Min(a.Length, edits[last].A + edits[last].Removed + context);
            int fromB = edits[i].B - (edits[i].A - from), toB = edits[last].B + edits[last].Added + (to - (edits[last].A + edits[last].Removed));
            output.Add($"@@ -{(to > from ? from + 1 : from)},{to - from} +{(toB > fromB ? fromB + 1 : fromB)},{toB - fromB} @@");
            int at = from;
            for (; i <= last; i++)
            {
                for (; at < edits[i].A; at++) output.Add(" " + a[at]);
                for (; at < edits[i].A + edits[i].Removed; at++) output.Add("-" + a[at]);
                for (int n = 0; n < edits[i].Added; n++) output.Add("+" + b[edits[i].B + n]);
            }
            for (; at < to; at++) output.Add(" " + a[at]);
        }
        return output;
    }

    /// <summary>Where the texts differ: from line A `Removed` lines go, and `Added` lines come from line B.</summary>
    private readonly record struct Edit(int A, int Removed, int B, int Added);

    /// <summary>The shortest list of edits (Myers), after the lines both start and end with.</summary>
    private static List<Edit> Edits(string[] a, string[] b)
    {
        int start = 0;
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        int end = 0;
        while (end < a.Length - start && end < b.Length - start && a[^(end + 1)] == b[^(end + 1)]) end++;
        int n = a.Length - start - end, m = b.Length - start - end;
        if (n == 0 && m == 0) return [];
        if (n == 0 || m == 0 || n > MaxLines || m > MaxLines) return [new Edit(start, n, start, m)];

        // per number of edits, how far each diagonal (x - y) came
        int max = Math.Min(n + m, MaxEdits);
        var v = new int[2 * max + 3];
        var trace = new List<int[]>();
        int found = -1;
        for (int d = 0; d <= max && found < 0; d++)
        {
            trace.Add(v[(max + 1 - d)..(max + 2 + d)]);
            for (int k = -d; k <= d; k += 2)
            {
                int x = k == -d || (k != d && v[max + 1 + k - 1] < v[max + 1 + k + 1]) ? v[max + 1 + k + 1] : v[max + 1 + k - 1] + 1;
                int y = x - k;
                while (x < n && y < m && a[start + x] == b[start + y]) { x++; y++; }
                v[max + 1 + k] = x;
                if (x >= n && y >= m) { found = d; break; }
            }
        }
        if (found < 0) return [new Edit(start, n, start, m)];

        // back from the end: every step off a diagonal is a line that went or came
        var gone = new bool[n];
        var came = new bool[m];
        for (int d = found, x = n, y = m; d > 0; d--)
        {
            var before = trace[d];
            int k = x - y;
            // trace[d] holds v before round d, for the diagonals -d ... d
            int Far(int diagonal) => before[diagonal + d];
            bool down = k == -d || (k != d && Far(k - 1) < Far(k + 1));
            int previous = down ? k + 1 : k - 1, px = Far(previous), py = px - previous;
            if (down) came[py] = true; else gone[px] = true;
            (x, y) = (px, py);
        }
        var edits = new List<Edit>();
        for (int i = 0, j = 0; i < n || j < m;)
        {
            int i0 = i, j0 = j;
            while (i < n && gone[i]) i++;
            while (j < m && came[j]) j++;
            if (i > i0 || j > j0) edits.Add(new Edit(start + i0, i - i0, start + j0, j - j0));
            else { i++; j++; }
        }
        return edits;
    }
}
