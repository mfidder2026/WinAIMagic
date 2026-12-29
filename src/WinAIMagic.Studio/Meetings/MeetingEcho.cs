namespace WinAIMagic.Studio.Meetings;

/// <summary>Loudspeakers: the microphone hears the others too, so their words stand on both tracks. Kleoth's idea (its
/// ChannelAttribution.swift, https://github.com/ofcRS/kleoth) that such words are not the user's; found here in the words themselves, without
/// its code.</summary>
internal static class MeetingEcho
{
    /// <summary>The echo comes a little later than the sound itself; the times of words are not exact either.</summary>
    internal const double Earliest = -0.6, Latest = 1.0;
    /// <summary>So many words in a row, with so many letters, are no accident.</summary>
    private const int Row = 3, Letters = 9;
    /// <summary>After so many repeated words it is certain that loudspeakers are on: then a single word at the same delay is one too.</summary>
    private const int Certain = 12;
    private const double SameDelay = 0.3;

    private static string Plain(string s) => string.Concat(MeetingText.Bare(s).Where(char.IsLetterOrDigit));

    /// <summary>The same word, or misheard by a letter or so.</summary>
    private static bool Alike(string a, string b)
    {
        if (a == b) return a.Length > 0;
        int most = Math.Max(a.Length, b.Length) / 4;
        if (most == 0 || Math.Abs(a.Length - b.Length) > most) return false;
        int[] last = [.. Enumerable.Range(0, b.Length + 1)];
        for (int i = 1; i <= a.Length; i++)
        {
            var now = new int[b.Length + 1];
            now[0] = i;
            for (int j = 0; j < b.Length; j++) now[j + 1] = Math.Min(Math.Min(last[j + 1], now[j]) + 1, last[j] + (a[i - 1] == b[j] ? 0 : 1));
            last = now;
        }
        return last[b.Length] <= most;
    }

    /// <summary>A word of the microphone that is alike one of the others: how long the row is that ends here, and what came before it.</summary>
    private sealed record Pair(int I, int J, int Length, int Letters, int Before, double Delay);

    /// <summary>The places in <paramref name="mine"/> that only repeat what <paramref name="theirs"/> says at that moment. Words the others did
    /// not say are never in it.</summary>
    internal static HashSet<int> Repeated(IReadOnlyList<HeardWord> mine, IReadOnlyList<HeardWord> theirs)
    {
        string[] a = [.. mine.Select(w => Plain(w.Text))], b = [.. theirs.Select(w => Plain(w.Text))];
        var pairs = new List<Pair>();
        // where the pairs of each word begin, to go on from
        var starts = new int[mine.Count + 1];
        for (int i = 0, from = 0; i < mine.Count; i++)
        {
            while (from < theirs.Count && theirs[from].Start < mine[i].Start - Latest - 0.5) from++;
            starts[i] = pairs.Count;
            for (int j = from; j < theirs.Count && theirs[j].Start <= mine[i].Start - Earliest; j++)
            {
                double delay = mine[i].Start - theirs[j].Start;
                if (delay is < Earliest or > Latest || !Alike(a[i], b[j])) continue;
                var p = new Pair(i, j, 1, a[i].Length, -1, delay);
                // the word before, or one further when a word between was not understood
                for (int back = 1; back <= Math.Min(3, i); back++)
                    for (int k = starts[i - back]; k < starts[i - back + 1]; k++)
                        if (j - pairs[k].J is >= 1 and <= 3 && pairs[k].Length + 1 > p.Length)
                            p = p with { Length = pairs[k].Length + 1, Letters = pairs[k].Letters + a[i].Length, Before = k };
                pairs.Add(p);
            }
            starts[i + 1] = pairs.Count;
        }
        var o = new HashSet<int>();
        var delays = new List<double>();
        foreach (var end in pairs.Where(p => p.Length >= Row && p.Letters >= Letters).OrderByDescending(p => p.Length))
            for (var p = end; p != null; p = p.Before < 0 ? null : pairs[p.Before])
                if (o.Add(p.I)) delays.Add(p.Delay);
        if (o.Count < Certain) return o;
        delays.Sort();
        double usual = delays[delays.Count / 2];
        foreach (var p in pairs) if (Math.Abs(p.Delay - usual) <= SameDelay) o.Add(p.I);
        return o;
    }

    /// <summary>What the user said, without the echo of the others.</summary>
    internal static IReadOnlyList<HeardWord> Own(IReadOnlyList<HeardWord> mine, IReadOnlyList<HeardWord> theirs)
    {
        var echo = Repeated(mine, theirs);
        return echo.Count == 0 ? mine : [.. mine.Where((_, i) => !echo.Contains(i))];
    }
}
