using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

/// <summary>A word with its place in the sound, in seconds.</summary>
public sealed record HeardWord(string Text, double Start, double End);

/// <summary>Somebody speaks from here to there. Who that is, the model does not know: a number.</summary>
public sealed record SpeakerTurn(string Speaker, double Start, double End);

/// <summary>What was said, in paragraphs with a speaker and a time. The user's corrections stay beside what the model heard.</summary>
public sealed class MeetingTranscript
{
    /// <param name="Id">"S1": what the segments, the report and the search refer to; it does not change with the name.</param>
    public sealed record Voice(string Id, string? Name = null);

    /// <param name="Id">A number that stays with this paragraph: the report points to it.</param>
    /// <param name="Heard">What the model heard, once the user changed the text.</param>
    public sealed record Segment(int Id, string Speaker, double Start, double End, string Text, string? Heard = null);

    /// <summary>Sound without words between these times: clearly something was heard, but not what.</summary>
    public sealed record Missed(double Start, double End);

    /// <summary>A place in the conversation: a paragraph, or what stands there instead of words.</summary>
    public sealed record Place(double Start, Segment? Said, string? Note);

    public string Language { get; set; } = "nl";
    public List<Missed>? Unheard { get; set; }
    public List<Voice> Speakers { get; set; } = [];
    public List<Segment> Segments { get; set; } = [];
    /// <summary>Goes up with every change: a report or picture made from an earlier one is out of date.</summary>
    public int Revision { get; set; } = 1;

    /// <summary>A pause that begins a new paragraph, and how long a paragraph runs before the next end of a sentence closes it.</summary>
    internal const double Pause = 1.5, Long = 60;
    /// <summary>The speaker of words for whom no voice was found.</summary>
    public const string Nobody = "S0";
    /// <summary>So far from everybody's turns a word belongs to nobody known.</summary>
    internal const double Far = 3;
    /// <summary>So many words from the end of a sentence a change of speaker is taken to be at that end.</summary>
    private const int Near = 2;

    [JsonConstructor] public MeetingTranscript() { }

    /// <param name="alone">There is one speaker, so nobody had to be told apart.</param>
    public MeetingTranscript(IReadOnlyList<HeardWord> words, IReadOnlyList<SpeakerTurn> turns, string language = "nl", bool alone = true)
    {
        Language = language;
        var names = new Dictionary<string, string>();
        HeardWord? last = null;
        var said = words.Where(w => w.Text.Trim().Length > 0).ToList();
        var voices = said.Select(w =>
        {
            double middle = (w.Start + w.End) / 2;
            return (turns.Count == 0 ? alone : turns.Any(t => middle > t.Start - Far && middle < t.End + Far)) ? SpeakerAt(middle, turns) ?? "" : null;
        }).ToList();
        AtTheSentence(said, voices);
        for (int i = 0; i < said.Count; i++)
        {
            var w = said[i];
            var text = w.Text.Trim();
            // numbered in the order they first speak
            var who = voices[i] is { } found ? names.TryGetValue(found, out var had) ? had : names[found] = $"S{names.Count + 1}" : Nobody;
            if (!Speakers.Exists(s => s.Id == who)) Speakers.Add(new Voice(who));
            if (Segments.Count > 0 && last != null && Segments[^1] is var s1 && s1.Speaker == who && w.Start - last.End <= Pause
                && !(last.End - s1.Start >= Long && EndsSentence(last.Text)))
                Segments[^1] = s1 with { Text = s1.Text + " " + text, End = Math.Max(w.End, s1.End) };
            else
                Segments.Add(new Segment(Segments.Count + 1, who, w.Start, Math.Max(w.End, w.Start), text));
            last = w;
        }
    }

    /// <summary>The speech model lets a word run on into the silence beside it, so the last word of one speaker or the first of the next can
    /// fall in the other's turn. A change of speaker one or two words away from the end of a sentence moves to that end.</summary>
    private static void AtTheSentence(List<HeardWord> words, List<string?> voices)
    {
        for (int i = 1; i < words.Count; i++)
        {
            if (voices[i] is not { } next || voices[i - 1] is not { } before || next == before || EndsSentence(words[i - 1].Text.Trim())) continue;
            for (int n = 1; n <= Near; n++)
            {
                // the sentence ended n words back: those words are the next speaker's; or it ends n words on: they are still the one before's
                if (i - n >= 1 && voices[i - n - 1] == before && voices[i - n] == before && EndsSentence(words[i - n - 1].Text.Trim()))
                {
                    for (int k = i - n; k < i; k++) voices[k] = next;
                    break;
                }
                if (i + n < words.Count && voices[i + n - 1] == next && voices[i + n] == next && EndsSentence(words[i + n - 1].Text.Trim()))
                {
                    for (int k = i; k < i + n; k++) voices[k] = before;
                    break;
                }
            }
        }
    }

    /// <summary>Who says a word: whoever talks at its middle, else the nearest.</summary>
    internal static string? SpeakerAt(double x, IReadOnlyList<SpeakerTurn> turns) =>
        turns.MinBy(t => Math.Max(Math.Max(t.Start - x, x - t.End), 0))?.Speaker;

    internal static bool EndsSentence(string word)
    {
        var bare = word.TrimEnd('"', '\'', '”', '’', ')', '»');
        return bare.Length > 0 && ".?!…".Contains(bare[^1]);
    }

    // MARK: - reading it

    /// <summary>Every paragraph once and in its order; what is missing goes before the first paragraph that begins after it.</summary>
    public List<Place> Places(IReadOnlyList<MeetingGap>? gaps = null)
    {
        var notes = new Queue<Place>((Unheard ?? []).Select(u => new Place(u.Start, null, L($"Niet verstaan, {MeetingText.Clock(u.Start)} tot {MeetingText.Clock(u.End)}")))
            .Concat((gaps ?? []).Select(g => new Place(g.At, null, GapNote(g)))).OrderBy(i => i.Start));
        var o = new List<Place>();
        foreach (var s in Segments)
        {
            while (notes.TryPeek(out var n) && n.Start < s.Start) o.Add(notes.Dequeue());
            o.Add(new Place(s.Start, s, null));
        }
        o.AddRange(notes);
        return o;
    }

    public static string GapNote(MeetingGap g) => L($"Op {MeetingText.Clock(g.At)} ontbreekt {MeetingText.Clock(g.Seconds)}: de pc sliep of de microfoon was weg.");

    public string Name(string speaker)
    {
        if (Speakers.Find(s => s.Id == speaker)?.Name is { Length: > 0 } n) return n;
        return speaker == Nobody ? L("Onbekende spreker") : L($"Spreker {speaker.TrimStart('S')}");
    }

    public Segment? this[int id] => id >= 1 && id <= Segments.Count && Segments[id - 1].Id == id ? Segments[id - 1] : Segments.Find(s => s.Id == id);

    /// <summary>The paragraph that sounds at this moment: the last that has begun.</summary>
    public Segment? SegmentAt(double time) => Segments.FindLast(s => s.Start <= time + 0.05);

    /// <summary>How long each speaker talks.</summary>
    [JsonIgnore]
    public IReadOnlyList<(Voice Speaker, double Seconds)> Talking => [.. Speakers.Select(s => (s, Segments.Where(x => x.Speaker == s.Id).Sum(x => x.End - x.Start)))];

    // MARK: - correcting it

    public void Rename(string speaker, string name)
    {
        var n = name.Trim();
        int i = Speakers.FindIndex(s => s.Id == speaker);
        if (i < 0 || (Speakers[i].Name ?? "") == n) return;
        Speakers[i] = Speakers[i] with { Name = n.Length == 0 ? null : n };
        Revision++;
    }

    /// <summary>Everything of <paramref name="one"/> was said by <paramref name="other"/> after all.</summary>
    public void Merge(string one, string other)
    {
        if (one == other || !Speakers.Exists(s => s.Id == other) || !Speakers.Exists(s => s.Id == one)) return;
        for (int i = 0; i < Segments.Count; i++) if (Segments[i].Speaker == one) Segments[i] = Segments[i] with { Speaker = other };
        Speakers.RemoveAll(s => s.Id == one);
        Revision++;
    }

    public void Assign(int segment, string speaker)
    {
        int i = Segments.FindIndex(s => s.Id == segment);
        if (i < 0 || Segments[i].Speaker == speaker || !Speakers.Exists(s => s.Id == speaker)) return;
        Segments[i] = Segments[i] with { Speaker = speaker };
        Revision++;
    }

    /// <summary>A speaker the model did not tell apart.</summary>
    public string NewSpeaker()
    {
        int n = Speakers.Select(s => int.TryParse(s.Id.AsSpan(1), out int x) ? x : 0).DefaultIfEmpty(0).Max() + 1;
        Speakers.Add(new Voice($"S{n}"));
        return $"S{n}";
    }

    public void Correct(int segment, string text)
    {
        var t = text.Trim();
        int i = Segments.FindIndex(s => s.Id == segment);
        if (t.Length == 0 || i < 0 || Segments[i].Text == t) return;
        var first = Segments[i].Heard ?? Segments[i].Text;
        Segments[i] = Segments[i] with { Text = t, Heard = first == t ? null : first };
        Revision++;
    }

    public void Restore(int segment)
    {
        if (this[segment]?.Heard is { } heard) Correct(segment, heard);
    }

    /// <summary>Whole words, whatever their capitals: "Jansen" does not touch "Jansens".</summary>
    public static Regex? Pattern(string find)
    {
        var f = find.Trim();
        return f.Length == 0 ? null : new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(f) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public int Count(string find) => Pattern(find) is { } p ? Segments.Sum(s => p.Count(s.Text)) : 0;

    public int Replace(string find, string with)
    {
        if (Pattern(find) is not { } p) return 0;
        int n = Count(find), before = Revision;
        foreach (var s in Segments.ToList()) Correct(s.Id, p.Replace(s.Text, _ => with));
        if (Revision > before) Revision = before + 1;
        return n;
    }
}
