using System.Text;
using System.Windows;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

/// <summary>What the picture of a report shows. It is made from the report itself, so what the user corrected is in it, and names, dates and
/// actions are the report's own words. No model draws or writes it.</summary>
public sealed class Infographic
{
    public enum Tone { Blue, Mint, Peach, Lilac, Rose, Sand }
    public abstract record Block;
    public sealed record Words(string Text) : Block;
    public sealed record Bullets(IReadOnlyList<Bullet> All) : Block;
    public sealed record Quoted(string Text, string? By) : Block;
    public sealed record Todo(string Text, string? Who, string? Due, DateTime? Day, bool Done) : Block;
    public sealed record Bullet(string Lead, string Text);
    public sealed record Tile(string Value, string Label);

    public sealed record Card(string Title, MeetingIcon Icon, Tone Tone, string? Status, IReadOnlyList<Block> Blocks)
    {
        /// <summary>Roughly how high it gets with this many letters on a line, to divide the cards over the two columns.</summary>
        internal int Height(int letters)
        {
            int Lines(string s) => s.Length / letters + 1;
            return 150 + (Lines(Title) - 1) * 42 + Blocks.Sum(b => b switch
            {
                Words w => 20 + Lines(w.Text) * 27,
                Bullets all => 20 + all.All.Sum(p => Lines(p.Lead + p.Text) * 36 + 14),
                Quoted q => 50 + Lines(q.Text) * 37,
                Todo t => 20 + (t.Who == null && t.Due == null ? 0 : 33) + (t.Text.Length / (letters - (t.Day == null ? 5 : 13)) + 1) * 36,
                _ => 0,
            });
        }
    }

    public const int MostCards = 7, MostPoints = 3, MostActions = 8;

    public string Badge { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public string Outcome { get; }
    public IReadOnlyList<Tile> Tiles { get; }
    /// <summary>The wide column and the narrow one.</summary>
    public IReadOnlyList<Card> Left { get; }
    public IReadOnlyList<Card> Right { get; }
    /// <summary>The titles of the chapters there was no room for.</summary>
    public IReadOnlyList<string> Also { get; }
    public IReadOnlyList<Card> Cards => [.. Left, .. Right];
    /// <summary>All that is shown: another text, another picture.</summary>
    internal string All => MeetingJson.Text(new
    {
        Badge, Title, Subtitle, Outcome, Tiles, Also,
        Cards = Cards.Select(c => new { c.Title, c.Icon, c.Tone, c.Status, Blocks = c.Blocks.Select(b => (object)b).ToList() }),
    });

    public Infographic(MeetingReport r, Meeting m, MeetingTranscript? t)
    {
        Badge = r.Kind.Name();
        Title = m.Title;
        Subtitle = string.Join("  ·  ", new[]
        {
            MeetingText.LongDay(m.Date), m.Duration >= 60 ? L($"{(int)(m.Duration / 60)} minuten") : "",
            t == null ? "" : string.Join(", ", t.Speakers.Select(s => t.Name(s.Id))),
        }.Where(s => s.Length > 0));
        Outcome = r.Outcome;
        Tiles = [.. r.Facts.Take(4).Select(f => new Tile(f.Value, f.Label))];

        // what the app could not find back in the conversation stays out of a picture that gets passed on
        static List<Block> Points(IEnumerable<MeetingReport.Point> all, int most)
        {
            var good = all.Where(p => !p.IsUnfounded).ToList();
            if (good.Count == 0) return [];
            List<Block> o = [new Bullets([.. good.Take(most).Select(p => new Bullet(p.Lead, Short(p.Text)))])];
            if (good.Count > most) o.Add(new Words(L($"En nog {good.Count - most} in het verslag")));
            return o;
        }
        var side = new List<Card>();
        if (Points(r.Decisions, 5) is { Count: > 0 } decided) side.Add(new(L("Besluiten"), MeetingIcon.Check, Tone.Mint, null, decided));
        var todo = r.Actions.Where(a => !a.IsUnfounded).ToList();
        if (todo.Count > 0)
        {
            List<Block> blocks = [.. todo.Take(MostActions).Select(a => new Todo(a.Text, MeetingReport.OwnerOf(a, t) ?? L("Nog niemand"), a.Due, a.Day, a.Done))];
            if (todo.Count > MostActions) blocks.Add(new Words(L($"En nog {todo.Count - MostActions} in het verslag")));
            int done = todo.Count(a => a.Done);
            side.Add(new(L("Acties"), MeetingIcon.List, Tone.Peach, done > 0 ? L($"{done} van {todo.Count} klaar") : null, blocks));
        }
        if (Points(r.OpenQuestions, 4) is { Count: > 0 } open) side.Add(new(L("Open vragen"), MeetingIcon.Question, Tone.Sand, null, open));

        // the chapters with most to say, in the order of the conversation
        static int Weight(MeetingReport.Chapter c) => c.Points.Count(p => !p.IsUnfounded);
        var full = r.Chapters.Where(c => Weight(c) > 0).ToList();
        var most = full.OrderByDescending(Weight).Take(MostCards - side.Count).ToHashSet(ReferenceEqualityComparer.Instance);
        var chosen = full.Where(most.Contains).ToList();
        Also = [.. full.Where(c => !most.Contains(c)).Select(c => c.Title)];
        Tone[] tones = [Tone.Blue, Tone.Lilac, Tone.Rose];
        var main = chosen.Select((c, i) => new Card(c.Title, c.Icon ?? MeetingIcon.Dot, tones[i % tones.Length], null, Points(c.Points, MostPoints))).ToList();
        // with the chapter it belongs to: the one that points at it, or else the one that had begun. Not in the picture, then the quote is not either
        if (r.Said is { } q)
        {
            var home = r.Chapters.Find(c => c.Points.Exists(p => p.Sources.Contains(q.Source))) ?? r.Chapters.FindLast(c => c.Start <= (t?[q.Source]?.Start ?? 0) + 0.01);
            int i = home == null ? -1 : chosen.FindIndex(c => ReferenceEquals(c, home));
            if (i >= 0) main[i] = main[i] with { Blocks = [.. main[i].Blocks, new Quoted(q.Text, t?[q.Source] is { } s ? t.Name(s.Speaker) : null)] };
        }
        // the chapters first, then what follows from them; cut where the two columns come out most alike
        List<Card> cards = [.. main, .. side];
        int Difference(int cut) => Math.Abs(cards.Take(cut).Sum(c => c.Height(58) + 28) - cards.Skip(cut).Sum(c => c.Height(46) + 28));
        int at = Enumerable.Range(1, Math.Max(cards.Count - 1, 1)).MinBy(Difference);
        Left = [.. cards.Take(at)];
        Right = [.. cards.Skip(at)];
    }

    /// <summary>A point of more than 140 characters: its first sentences. One long sentence stays whole; nothing is cut in the middle.</summary>
    internal static string Short(string s)
    {
        if (s.Length <= 140) return s;
        var o = new StringBuilder();
        int from = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (i < s.Length - 1 && !(s[i] is '.' or '!' or '?' && char.IsWhiteSpace(s[i + 1]) && i + 2 < s.Length && (char.IsUpper(s[i + 2]) || char.IsPunctuation(s[i + 2])))) continue;
            var part = s[from..(i + 1)];
            if (o.Length > 0 && o.Length + part.Length > 140) break;
            o.Append(part);
            from = i + 1;
        }
        return o.ToString().Trim();
    }

    private const string Vowels = "aeiouyäëïöüáéíóúàèìòùâêîôûœæ";
    private static readonly string[] Together = ["sch", "str", "spr", "st", "sp", "ch", "th", "ph", "qu", "br", "bl", "dr", "tr", "kr", "kl", "pr", "pl", "gr", "gl", "fr", "fl", "kn", "zw"];

    /// <summary>Long words get places where they may break: a Dutch word of forty letters does not fit a column. Before the consonant that
    /// begins a syllable; Windows has no list of syllables to ask.</summary>
    internal static string Breakable(string s) => string.Join(' ', s.Split(' ').Select(word =>
    {
        if (word.Length <= 16 || word.Contains('/') || word.Contains('@')) return word;
        var low = word.ToLowerInvariant();
        bool Vowel(int i) => Vowels.Contains(low[i]);
        var o = new StringBuilder();
        int last = 0;
        for (int i = 0; i < word.Length; i++)
        {
            bool at = false;
            if (i >= 3 && word.Length - i >= 3 && i - last >= 2 && char.IsLetter(low[i]) && !Vowel(i) && char.IsLetter(low[i - 1]))
            {
                int n = Array.Find(Together, x => low.AsSpan(i).StartsWith(x, StringComparison.Ordinal))?.Length ?? 1;
                // not in the middle of letters that belong together
                bool inside = Array.Exists(Together, x => Enumerable.Range(1, x.Length - 1).Any(k => i >= k && low.AsSpan(i - k).StartsWith(x, StringComparison.Ordinal)));
                at = !inside && i + n < word.Length && Vowel(i + n) && low.AsSpan(last, i - last).IndexOfAny(Vowels) >= 0;
            }
            if (at) { o.Append('\u00AD'); last = i; }
            o.Append(word[i]);
        }
        return o.ToString();
    }));

    // MARK: - the drawing: 1600 points wide, as high as it needs, always light

    private const double Wide = 1600, Edge = 60;
    private static readonly Paper.Ink Dark = Paper.Ink.Of(0.13, 0.15, 0.27), Soft = Paper.Ink.Of(0.38, 0.41, 0.53), Accent = Paper.Ink.Of(0.36, 0.38, 0.83), Sheet = Paper.Ink.Of(0.98, 0.97, 0.985);

    private static Paper.Ink Light(Tone t) => t switch
    {
        Tone.Blue => Paper.Ink.Of(0.87, 0.92, 1), Tone.Mint => Paper.Ink.Of(0.85, 0.95, 0.90), Tone.Peach => Paper.Ink.Of(1, 0.90, 0.84),
        Tone.Lilac => Paper.Ink.Of(0.92, 0.88, 0.99), Tone.Rose => Paper.Ink.Of(0.99, 0.88, 0.92), _ => Paper.Ink.Of(0.99, 0.94, 0.81),
    };

    /// <summary>Readable on the light tone and on white.</summary>
    private static Paper.Ink Strong(Tone t) => t switch
    {
        Tone.Blue => Paper.Ink.Of(0.13, 0.36, 0.72), Tone.Mint => Paper.Ink.Of(0.05, 0.42, 0.30), Tone.Peach => Paper.Ink.Of(0.67, 0.27, 0.10),
        Tone.Lilac => Paper.Ink.Of(0.40, 0.25, 0.70), Tone.Rose => Paper.Ink.Of(0.66, 0.16, 0.36), _ => Paper.Ink.Of(0.50, 0.35, 0.03),
    };

    private static Paper.Run Say(string s, double size, Paper.Face face, Paper.Ink colour) => new(Breakable(s), face, size, colour);

    internal Paper Draw()
    {
        var p = new Paper(Wide);
        const double room = Wide - 2 * Edge;
        double y = Edge;
        double Put(string s, double size, Paper.Face face, Paper.Ink colour, double extra = 0) => p.Text([Say(s, size, face, colour)], Edge, y, room, extra);

        var badge = Badge.ToUpper(MeetingText.Culture);
        double wide = Paper.Measure(badge, Paper.Face.Bold, 19);
        p.Marks.Add(new Paper.Box(new Rect(Edge, y, wide + 40, 42), 21, Accent));
        p.Text([new(badge, Paper.Face.Bold, 19, Paper.Ink.White)], Edge + 20, y + 8, wide + 10);
        y += 42 + 10;
        y += Put(Title, 58, Paper.Face.Bold, Dark) + 10;
        y += Put(Subtitle, 23, Paper.Face.Regular, Soft);
        if (Outcome.Length > 0) { y += 20; y += Put(Outcome, 30, Paper.Face.Regular, Dark, 5); }

        if (Tiles.Count > 0)
        {
            y += 34;
            double each = (room - 24 * (Tiles.Count - 1)) / Tiles.Count, highest = 0;
            int behind = p.Marks.Count;
            for (int i = 0; i < Tiles.Count; i++)
            {
                double x = Edge + i * (each + 24) + 26, h = p.Text([Say(Tiles[i].Value, 42, Paper.Face.Bold, Accent)], x, y + 22, each - 52);
                h += 4 + p.Text([Say(Tiles[i].Label, 21, Paper.Face.Regular, Soft)], x, y + 26 + h, each - 52);
                highest = Math.Max(highest, h + 48);
            }
            p.Marks.InsertRange(behind, Enumerable.Range(0, Tiles.Count).Select(i => new Paper.Box(new Rect(Edge + i * (each + 24), y, each, highest), 26, Sheet.Lighter(0.85))));
            y += highest;
        }
        if (Left.Count > 0)
        {
            y += 34;
            double Column(IReadOnlyList<Card> cards, double x, double width)
            {
                double at = y;
                foreach (var c in cards) at += DrawCard(p, c, x, at, width) + 28;
                return at - 28;
            }
            y = Right.Count == 0 ? Column(Left, Edge, room) : Math.Max(Column(Left, Edge, 800), Column(Right, Edge + 828, 652));
        }
        if (Also.Count > 0) { y += 34; y += Put(L($"Ook in het verslag: {string.Join(", ", Also)}"), 21, Paper.Face.Regular, Soft); }
        y += 34;
        y += Put(MeetingExport.Made, 18, Paper.Face.Regular, Soft) + Edge;
        p.Height = Math.Ceiling(y);
        p.Marks.Insert(0, new Paper.Box(new Rect(0, 0, Wide, p.Height), 0, Paper.Ink.Of(0.95, 0.96, 1), Paper.Ink.Of(1, 0.96, 0.95)));
        return p;
    }

    private static double DrawCard(Paper p, Card c, double x, double top, double width)
    {
        var strong = Strong(c.Tone);
        var white = Light(c.Tone).Lighter(0.9);
        int behind = p.Marks.Count;
        double left = x + 30, room = width - 60, y = top + 30;
        p.Marks.Add(new Paper.Box(new Rect(left, y, 60, 60), 18, white));
        foreach (var line in c.Icon.Lines()) p.Marks.Add(new Paper.Stroke([.. line.Select(q => new Point(left + 12 + q.X * 1.5, y + 12 + q.Y * 1.5))], 3, strong));
        double status = 0;
        if (c.Status is { } s)
        {
            double w = Paper.Measure(s, Paper.Face.Semibold, 18);
            status = w + 28 + 18;
            p.Marks.Add(new Paper.Box(new Rect(left + room - w - 28, y + 12, w + 28, 38), 19, white));
            p.Text([new(s, Paper.Face.Semibold, 18, strong)], left + room - w - 14, y + 19, w + 10);
        }
        y += Math.Max(60, 9 + p.Text([Say(c.Title, 31, Paper.Face.Bold, Dark)], left + 78, y + 9, room - 78 - status));
        foreach (var b in c.Blocks)
        {
            y += 20;
            switch (b)
            {
                case Words w: y += p.Text([Say(w.Text, 20, Paper.Face.Regular, Soft)], left, y, room); break;
                case Bullets all:
                    foreach (var q in all.All)
                    {
                        p.Marks.Add(new Paper.Box(new Rect(left, y + 12, 10, 10), 5, strong));
                        List<Paper.Run> runs = [Say(q.Text, 24, Paper.Face.Regular, Dark)];
                        if (q.Lead.Length > 0) runs.Insert(0, Say(q.Lead + ": ", 24, Paper.Face.Bold, Dark));
                        y += p.Text(runs, left + 24, y, room - 24, 3) + 14;
                    }
                    y -= 14;
                    break;
                case Quoted q:
                    double h = p.Text([Say("“" + q.Text + "”", 25, Paper.Face.Italic, Dark)], left + 24, y, room - 24, 3);
                    if (q.By != null) h += 6 + p.Text([Say(q.By, 20, Paper.Face.Semibold, strong)], left + 24, y + h + 6, room - 24);
                    p.Marks.Add(new Paper.Box(new Rect(left, y, 6, h), 3, strong));
                    y += h;
                    break;
                case Todo t:
                    // the box: a filled one with a hole
                    p.Marks.Add(new Paper.Box(new Rect(left, y + 2, 28, 28), 7, strong));
                    p.Marks.Add(new Paper.Box(new Rect(left + 2.5, y + 4.5, 23, 23), 5, Light(c.Tone)));
                    if (t.Done) p.Marks.Add(new Paper.Stroke([new(left + 7, y + 16), new(left + 12, y + 22), new(left + 21, y + 10)], 3, strong));
                    double text = room - 44 - (t.Day == null ? 0 : 90), high = p.Text([Say(t.Text, 24, Paper.Face.Regular, Dark)], left + 44, y, text, 3);
                    var who = string.Join("  ·  ", new[] { t.Who, t.Due }.Where(v => !string.IsNullOrEmpty(v)));
                    if (who.Length > 0) high += 6 + p.Text([Say(who, 20, Paper.Face.Semibold, strong)], left + 44, y + high + 6, text);
                    if (t.Day is { } day)
                    {
                        double box = left + room - 74;
                        string number = day.Day.ToString(MeetingText.Culture), month = day.ToString("MMM", MeetingText.Culture);
                        p.Marks.Add(new Paper.Box(new Rect(box, y, 74, 72), 16, white));
                        p.Text([new(number, Paper.Face.Bold, 28, Dark)], box + (74 - Paper.Measure(number, Paper.Face.Bold, 28)) / 2, y + 5, 74);
                        p.Text([new(month, Paper.Face.Semibold, 17, strong)], box + (74 - Paper.Measure(month, Paper.Face.Semibold, 17)) / 2, y + 39, 74);
                        high = Math.Max(high, 72);
                    }
                    y += high;
                    break;
            }
        }
        double height = y + 30 - top;
        p.Marks.Insert(behind, new Paper.Box(new Rect(x, top, width, height), 32, Light(c.Tone)));
        return height;
    }

    /// <summary>The picture as a file, 3200 pixels wide. Nothing is written until the user asks for it.</summary>
    public byte[] Png(double scale = 2) => Draw().Png(scale);

    /// <summary>One page of the picture's own size; the text stays text.</summary>
    public byte[] Pdf() => Paper.Pdf([(Draw(), null)], Title);
}
