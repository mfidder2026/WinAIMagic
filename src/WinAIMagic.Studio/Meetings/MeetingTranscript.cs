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
    /// <summary>The user, on the microphone of an online conversation.</summary>
    public const string Me = "ME";
    /// <summary>So far from everybody's turns a word belongs to nobody known.</summary>
    internal const double Far = 3;
    /// <summary>So many words from the end of a sentence a change of speaker is taken to be at that end.</summary>
    private const int Near = 2;

    [JsonConstructor] public MeetingTranscript() { }

    /// <param name="alone">There is one speaker, so nobody had to be told apart.</param>
    public MeetingTranscript(IReadOnlyList<HeardWord> words, IReadOnlyList<SpeakerTurn> turns, string language = "nl", bool alone = true)
    {
        Language = language;
        Number(Paragraphs(words, WhoSays(turns, alone)));
    }

    /// <summary>Two tracks, of an online conversation.</summary>
    /// <param name="mine">What the microphone heard, without echo.</param>
    /// <param name="near">Who talks at the microphone, when that is more than the user.</param>
    /// <param name="alone">There is one other.</param>
    public MeetingTranscript(IReadOnlyList<HeardWord> mine, IReadOnlyList<SpeakerTurn>? near, IReadOnlyList<HeardWord> theirs, IReadOnlyList<SpeakerTurn> turns, string language, bool alone)
    {
        Language = language;
        Func<double, string?> there = WhoSays(turns, alone), here = _ => Me;
        if (near != null) { var v = WhoSays(near, alone: false); here = x => v(x) is { } who ? "n" + who : null; }
        List<Segment> a = Paragraphs(mine, here, [.. Paragraphs(theirs, there).Select(s => s.Start)]), b = Paragraphs(theirs, there, [.. Paragraphs(mine, here).Select(s => s.Start)]);
        var all = new List<(bool Own, Segment S)>();
        foreach (var (own, s) in a.Select(s => (true, s)).Concat(b.Select(s => (false, s))).OrderBy(x => x.s.Start))
        {
            // cut for a word that went to another place after all
            if (all.Count > 0 && all[^1] is var last && last.Own == own && last.S.Speaker == s.Speaker && s.Start - last.S.End <= Pause && last.S.End - last.S.Start < Long)
                all[^1] = (own, last.S with { Text = last.S.Text + " " + s.Text, End = Math.Max(last.S.End, s.End) });
            else all.Add((own, s));
        }
        Number([.. all.Select(x => x.S)]);
    }

    /// <summary>Whoever talks then; null when nobody was found near.</summary>
    private static Func<double, string?> WhoSays(IReadOnlyList<SpeakerTurn> turns, bool alone) => x =>
        (turns.Count == 0 ? alone : turns.Any(t => x > t.Start - Far && x < t.End + Far)) ? "v" + SpeakerAt(x, turns) : null;

    /// <summary>One track in paragraphs; a speaker is still the name <paramref name="who"/> gives, "" for nobody.</summary>
    /// <param name="others">Moments somebody on the other track begins: a paragraph ends at the first end of a sentence after one, so what
    /// is said between stands between.</param>
    private static List<Segment> Paragraphs(IReadOnlyList<HeardWord> words, Func<double, string?> who, IReadOnlyList<double>? others = null)
    {
        var o = new List<Segment>();
        var said = words.Where(w => w.Text.Trim().Length > 0).ToList();
        var voices = said.Select(w => who((w.Start + w.End) / 2)).ToList();
        AtTheSentence(said, voices);
        HeardWord? last = null;
        int next = 0;
        bool Waiting(double at) => others != null && next < others.Count && others[next] <= at;
        for (int i = 0; i < said.Count; i++)
        {
            var w = said[i];
            var text = w.Text.Trim();
            if (last != null && o[^1] is var s && s.Speaker == (voices[i] ?? "") && w.Start - last.End <= Pause
                && !(EndsSentence(last.Text) && (last.End - s.Start >= Long || Waiting(w.Start))))
                o[^1] = s with { Text = s.Text + " " + text, End = Math.Max(w.End, s.End) };
            else
            {
                o.Add(new Segment(o.Count + 1, voices[i] ?? "", w.Start, Math.Max(w.End, w.Start), text));
                while (Waiting(w.Start)) next++;
            }
            last = w;
        }
        return o;
    }

    /// <summary>The speakers are numbered in the order they first speak.</summary>
    private void Number(List<Segment> all)
    {
        var names = new Dictionary<string, string> { [""] = Nobody, [Me] = Me };
        foreach (var s in all)
        {
            if (!names.TryGetValue(s.Speaker, out var id)) names[s.Speaker] = id = $"S{names.Count - 1}";
            if (!Speakers.Exists(x => x.Id == id)) Speakers.Add(new Voice(id));
            Segments.Add(s with { Id = Segments.Count + 1, Speaker = id });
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
            .Concat((gaps ?? []).Select(g => new Place(g.At, null, g.Words))).OrderBy(i => i.Start));
        var o = new List<Place>();
        foreach (var s in Segments)
        {
            while (notes.TryPeek(out var n) && n.Start < s.Start) o.Add(notes.Dequeue());
            o.Add(new Place(s.Start, s, null));
        }
        o.AddRange(notes);
        return o;
    }

    public string Name(string speaker)
    {
        if (Speakers.Find(s => s.Id == speaker)?.Name is { Length: > 0 } n) return n;
        return speaker == Me ? L("Ik") : speaker == Nobody ? L("Onbekende spreker") : L($"Spreker {speaker.TrimStart('S')}");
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
