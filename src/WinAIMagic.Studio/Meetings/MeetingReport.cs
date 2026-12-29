using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

public enum MeetingKind { Meeting, Client, Interview, Talk }

public static class MeetingKinds
{
    public static string Name(this MeetingKind k) => k switch
    {
        MeetingKind.Meeting => L("Vergadering"),
        MeetingKind.Client => L("Klantgesprek"),
        MeetingKind.Interview => L("Interview"),
        _ => L("Vrij gesprek"),
    };
}

/// <summary>What a conversation came to: written by the model, checked by the app, corrected by the user. Every point names the paragraphs
/// it comes from; one without a source the app could find says so.</summary>
public sealed partial class MeetingReport
{
    public sealed record Point
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        /// <summary>One to four words that stand in bold before the text.</summary>
        public string Lead { get; set; } = "";
        public string Text { get; set; } = "";
        /// <summary>The numbers of the paragraphs in the transcript.</summary>
        public List<int> Sources { get; set; } = [];
        /// <summary>The user wrote or changed it: it stays when the report is made again.</summary>
        public bool Edited { get; set; }
        /// <summary>Neither the transcript nor the user vouches for it.</summary>
        [JsonIgnore] public bool IsUnfounded => Sources.Count == 0 && !Edited;
    }

    public sealed record Chapter
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Title { get; set; } = "";
        public double Start { get; set; }
        public List<Point> Points { get; set; } = [];
        public bool Edited { get; set; }
        /// <summary>The picture's icon, by the model from a fixed list.</summary>
        public MeetingIcon? Icon { get; set; }
    }

    /// <summary>A number that matters, for the picture: "€ 40.000", "budget voor de stellingen".</summary>
    public sealed record Fact(string Value, string Label, List<int> Sources);

    /// <summary>Something said, word for word, and the paragraph it stands in.</summary>
    public sealed record Quote(string Text, int Source);

    public sealed record Action
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Text { get; set; } = "";
        /// <summary>Who does it: "S1" when that is one of the speakers, so a new name shows here too, else the name as it was said.</summary>
        public string? Owner { get; set; }
        /// <summary>When, in the words that were said, and the day that is.</summary>
        public string? Due { get; set; }
        public DateTime? Day { get; set; }
        public bool Done { get; set; }
        public List<int> Sources { get; set; } = [];
        public bool Edited { get; set; }
        [JsonIgnore] public bool IsUnfounded => Sources.Count == 0 && !Edited;
    }

    /// <summary>The model's answer holds no report.</summary>
    public sealed class Unreadable(string message) : Exception(message);

    public string Title { get; set; } = "";
    public MeetingKind Kind { get; set; } = MeetingKind.Meeting;
    /// <summary>What came out of it, in one sentence.</summary>
    public string Outcome { get; set; } = "";
    public string Intro { get; set; } = "";
    public List<Chapter> Chapters { get; set; } = [];
    public List<Point> Decisions { get; set; } = [];
    public List<Action> Actions { get; set; } = [];
    public List<Point> OpenQuestions { get; set; } = [];
    public List<Fact> Facts { get; set; } = [];
    [JsonPropertyName("quote")] public Quote? Said { get; set; }
    /// <summary>Which of title, outcome and intro the user wrote.</summary>
    public SortedSet<string> EditedTexts { get; set; } = [];
    /// <summary>What the user threw away, as its place and its sources ("decision 2,3"): it does not come back.</summary>
    public SortedSet<string> Removed { get; set; } = [];
    /// <summary>The text this was made from. Another number there now: the text changed since.</summary>
    public int Transcript { get; set; }
    /// <summary>Goes up with every change.</summary>
    public int Revision { get; set; } = 1;

    [JsonConstructor] public MeetingReport() { }

    private static string Key(string place, IEnumerable<int> sources) => place + " " + string.Join(",", sources.Distinct().Order());

    [JsonIgnore]
    public bool IsEmpty => Chapters.Count == 0 && Decisions.Count == 0 && Actions.Count == 0 && Intro.Length == 0 && Outcome.Length == 0;

    public static string? OwnerOf(Action a, MeetingTranscript? t) =>
        string.IsNullOrEmpty(a.Owner) ? null : t?.Speakers.Exists(s => s.Id == a.Owner) == true ? t.Name(a.Owner) : a.Owner;

    /// <summary>The actions per person, in the order they first appear; what nobody took on comes last.</summary>
    public IReadOnlyList<(string? Name, IReadOnlyList<Action> Actions)> ActionsPerPerson(MeetingTranscript? t) =>
        [.. Actions.GroupBy(a => OwnerOf(a, t) ?? "").Select(g => (g.Key.Length == 0 ? null : g.Key, (IReadOnlyList<Action>)[.. g])).OrderBy(g => g.Item1 == null)];

    // MARK: - from the model's answer

    private static readonly JsonDocumentOptions Loose = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>The first JSON object in a text: without the fence or the words around it, and closed when it was cut off.</summary>
    public static JsonElement? ObjectIn(string text)
    {
        int from = text.IndexOf('{');
        if (from < 0) return null;
        var body = text[from..];
        var open = new Stack<char>();
        bool inText = false, escaped = false;
        int end = -1;
        // where the object can be closed after the last whole value
        (int At, string Close)? safe = null;
        for (int i = 0; i < body.Length && end < 0; i++)
        {
            char c = body[i];
            if (inText)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') inText = false;
                continue;
            }
            switch (c)
            {
                case '"': inText = true; break;
                case '{': open.Push('}'); break;
                case '[': open.Push(']'); break;
                case '}' or ']':
                    if (open.Count == 0 || open.Pop() != c) return null;
                    if (open.Count == 0) end = i;
                    safe = (i + 1, string.Concat(open));
                    break;
            }
        }
        if (end < 0 && safe == null) return null;
        try
        {
            using var doc = JsonDocument.Parse(end >= 0 ? body[..(end + 1)] : body[..safe!.Value.At] + safe.Value.Close, Loose);
            return doc.RootElement.Clone();
        }
        catch (JsonException) { return null; }
    }

    private static JsonElement? Field(JsonElement? d, string name) =>
        d is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) ? v : null;

    private static IEnumerable<JsonElement> List(JsonElement? d, string name) => Field(d, name) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];

    private static readonly HashSet<string> Nothing = ["null", "none", "-", "n/a", "onbekend", "unknown", "unbekannt", "inconnu"];

    private static string Words(JsonElement? v, int most = 1_200)
    {
        if (v is not { ValueKind: JsonValueKind.String } s) return "";
        string t;
        try { t = (s.GetString() ?? "").Replace("**", "").Trim(); }
        catch (InvalidOperationException) { return ""; }   // half a character
        // "null", "onbekend" and a dash mean that nothing was said
        return Nothing.Contains(t.ToLowerInvariant()) ? "" : t.First(most);
    }

    /// <summary>Numbers however the model writes them: 12, "12", "[12]", "12, 14". Only those of paragraphs that exist.</summary>
    public static List<int> SourcesIn(JsonElement? v, IReadOnlySet<int> known)
    {
        var found = new List<int>();
        void Take(JsonElement x)
        {
            if (x.ValueKind == JsonValueKind.Number && x.TryGetDouble(out double d) && Math.Abs(d) < int.MaxValue) found.Add((int)d);
            else if (x.ValueKind == JsonValueKind.String) found.AddRange(NumbersIn(Words(x)));
        }
        if (v is { ValueKind: JsonValueKind.Array } a) foreach (var x in a.EnumerateArray()) Take(x);
        else if (v is { } one) Take(one);
        return [.. found.Where(known.Contains).Distinct().Order()];
    }

    internal static IEnumerable<int> NumbersIn(string s) => Digits().Matches(s).Select(m => int.TryParse(m.Value, out int n) ? n : -1).Where(n => n >= 0);

    [GeneratedRegex(@"[0-9]+")] private static partial Regex Digits();
    [GeneratedRegex(@"(?<=[0-9])[.,](?=[0-9])")] private static partial Regex Separators();

    /// <summary>Reads what the model wrote and keeps only what the conversation bears out: sources that exist, an owner who takes part or is
    /// named, a day that was said.</summary>
    public MeetingReport(JsonElement json, MeetingTranscript t, DateTime recorded, MeetingKind? chosen = null)
    {
        var known = t.Segments.Select(s => s.Id).ToHashSet();
        Point? PointIn(JsonElement v)
        {
            if (v.ValueKind == JsonValueKind.String) return Words(v) is { Length: > 0 } x ? new Point { Text = x } : null;
            if (v.ValueKind != JsonValueKind.Object) return null;
            string body = Words(Field(v, "text")), lead = Words(Field(v, "lead"), 60);
            if (body.Length + lead.Length == 0) return null;
            // "Budget: het budget is …" beside the lead "Budget" says it twice
            var rest = body.Length == 0 ? lead : body;
            if (lead.Length > 0 && body.Length > 0 && rest.StartsWith(lead + ":", StringComparison.OrdinalIgnoreCase)) rest = rest[(lead.Length + 1)..].Trim();
            return new Point { Lead = body.Length == 0 ? "" : lead.Trim(':', ' ', '.'), Text = rest, Sources = SourcesIn(Field(v, "sources"), known) };
        }
        Title = Words(Field(json, "title"), 120);
        Kind = chosen ?? (Enum.TryParse<MeetingKind>(Words(Field(json, "kind")), ignoreCase: true, out var k) && Enum.IsDefined(k) ? k : MeetingKind.Meeting);
        Outcome = Words(Field(json, "outcome"), 400);
        Intro = Words(Field(json, "intro"), 3_000);
        var chapters = new List<Chapter>();
        foreach (var d in List(json, "chapters"))
        {
            var points = List(d, "points").Select(PointIn).OfType<Point>().ToList();
            if (points.Count == 0) continue;
            var name = Words(Field(d, "title"), 120);
            var all = points.SelectMany(p => p.Sources).ToList();
            chapters.Add(new Chapter
            {
                Title = name.Length == 0 ? L("Zonder titel") : name,
                // where it starts is where its first source is: the model does not tell the time
                Start = all.Count == 0 ? 0 : t[all.Min()]?.Start ?? 0,
                Points = points,
                Icon = Enum.TryParse<MeetingIcon>(Words(Field(d, "icon")), ignoreCase: true, out var icon) && Enum.IsDefined(icon) ? icon : null,
            });
        }
        // in the order of the conversation
        Chapters = [.. chapters.OrderBy(c => c.Start)];
        Decisions = [.. List(json, "decisions").Select(PointIn).OfType<Point>()];
        OpenQuestions = [.. List(json, "openQuestions").Concat(List(json, "open_questions")).Select(PointIn).OfType<Point>()];
        foreach (var v in List(json, "actions"))
        {
            if (PointIn(v) is not { } p) continue;
            // an action is a line in a list, and its day comes right after it: no full stop
            var a = new Action { Text = p.Text.EndsWith('.') && !p.Text.EndsWith("..", StringComparison.Ordinal) ? p.Text[..^1] : p.Text, Sources = p.Sources };
            a.Owner = OwnerIn(Words(Field(v, "owner"), 80), t);
            a.Due = DueIn(Words(Field(v, "due"), 80), a.Sources, t);
            a.Day = a.Due == null ? null : MeetingDates.Day(a.Due, recorded);
            Actions.Add(a);
        }
        foreach (var d in List(json, "facts"))
        {
            var value = Field(d, "value") is { ValueKind: JsonValueKind.Number } n ? n.GetRawText() : Words(Field(d, "value"), 24);
            var label = Words(Field(d, "label"), 80);
            var sources = SourcesIn(Field(d, "sources"), known);
            if (label.Length > 0 && WasSaid(value, sources, t)) Facts.Add(new Fact(value, label, sources));
        }
        Said = QuoteIn(Words(Field(json, "quote"), 240), t);
        Transcript = t.Revision;
        if (IsEmpty) throw new Unreadable(L("Het model gaf geen bruikbaar verslag. Probeer het nog eens, of kies een groter model."));
    }

    private static string Fold(string s) => " " + string.Join(" ", MeetingText.Words(MeetingText.Bare(s))) + " ";
    private static bool Holds(string text, string words) => Fold(text).Contains(words, StringComparison.Ordinal);

    /// <summary>A speaker, or a name that was said somewhere in the conversation. Anything else the model made up.</summary>
    internal static string? OwnerIn(string said, MeetingTranscript t)
    {
        var name = Fold(said);
        if (name.Length <= 2) return null;
        if (t.Speakers.Find(s => Fold(t.Name(s.Id)) == name || Fold(s.Id) == name) is { } s1) return s1.Id;
        return t.Segments.Exists(s => Holds(s.Text, name)) ? said : null;
    }

    /// <summary>The words must stand in the paragraphs the action comes from, or right beside them.</summary>
    internal static string? DueIn(string said, IReadOnlyList<int> sources, MeetingTranscript t)
    {
        var words = Fold(said);
        if (words.Length <= 2) return null;
        var near = sources.SelectMany(x => new[] { x - 1, x, x + 1 }).ToHashSet();
        return t.Segments.Exists(s => near.Contains(s.Id) && Holds(s.Text, words)) ? said : null;
    }

    /// <summary>Every number in the value stands in its paragraphs ("€ 40.000" in "40.000 euro"); without a number, the words do.</summary>
    internal static bool WasSaid(string value, IReadOnlyList<int> sources, MeetingTranscript t)
    {
        static IEnumerable<string> Numbers(string s) => Digits().Matches(Separators().Replace(s, "")).Select(m => m.Value);
        var texts = sources.Select(x => t[x]?.Text).OfType<string>().ToList();
        if (texts.Count == 0 || Fold(value).Trim().Length == 0) return false;
        var wanted = Numbers(value).ToList();
        if (wanted.Count == 0) return texts.Exists(x => Holds(x, Fold(value)));
        var there = texts.SelectMany(Numbers).ToHashSet();
        return wanted.TrueForAll(there.Contains);
    }

    /// <summary>Only word for word, at least four words, and no question: that says little on its own.</summary>
    internal static Quote? QuoteIn(string said, MeetingTranscript t)
    {
        var text = said.Trim('"', '\'', '“', '”', '„', '‘', '’', '«', '»', ' ');
        var words = Fold(text);
        if (words.Pieces().Length < 4 || text.EndsWith('?')) return null;
        return t.Segments.Find(s => Holds(s.Text, words)) is { } found ? new Quote(text, found.Id) : null;
    }

    // MARK: - changes by the user

    /// <summary>This newly made report with what the user changed in the one before.</summary>
    public MeetingReport Keeping(MeetingReport before)
    {
        MeetingReport o = MeetingJson.Copy(this), old = MeetingJson.Copy(before);
        o.Revision = old.Revision + 1;
        o.EditedTexts = old.EditedTexts;
        o.Removed = old.Removed;
        if (old.EditedTexts.Contains("title")) o.Title = old.Title;
        if (old.EditedTexts.Contains("outcome")) o.Outcome = old.Outcome;
        if (old.EditedTexts.Contains("intro")) o.Intro = old.Intro;
        // the same subject: the most sources in common, the first of them
        static int Match(IEnumerable<int> s, IEnumerable<IEnumerable<int>> others)
        {
            var mine = s.ToHashSet();
            int best = -1, most = 0, i = 0;
            foreach (var x in others)
            {
                int n = x.Distinct().Count(mine.Contains);
                if (n > most) { most = n; best = i; }
                i++;
            }
            return best;
        }
        List<Point> Merge(string place, List<Point> now, List<Point> then)
        {
            var points = now.Where(p => p.Sources.Count == 0 || !old.Removed.Contains(Key(place, p.Sources))).ToList();
            var taken = new HashSet<Guid>();
            foreach (var p in then.Where(p => p.Edited))
            {
                int i = Match(p.Sources, points.Select(x => taken.Contains(x.Id) ? Enumerable.Empty<int>() : x.Sources));
                if (i >= 0) points[i] = p; else points.Add(p);
                taken.Add(p.Id);
            }
            return points;
        }
        o.Decisions = Merge("decision", o.Decisions, old.Decisions);
        o.OpenQuestions = Merge("question", o.OpenQuestions, old.OpenQuestions);
        foreach (var c in o.Chapters) c.Points = Merge("point", c.Points, []);
        foreach (var c in old.Chapters.Where(c => c.Edited || c.Points.Exists(p => p.Edited)))
        {
            int i = Match(c.Points.SelectMany(p => p.Sources), o.Chapters.Select(x => x.Points.SelectMany(p => p.Sources)));
            if (i >= 0)
            {
                o.Chapters[i].Points = Merge("point", o.Chapters[i].Points, c.Points);
                if (c.Edited) { o.Chapters[i].Title = c.Title; o.Chapters[i].Edited = true; }
            }
            else o.Chapters.Add(new Chapter { Title = c.Title, Start = c.Start, Points = [.. c.Points.Where(p => p.Edited)], Edited = c.Edited });
        }
        o.Chapters.RemoveAll(c => c.Points.Count == 0);
        o.Actions.RemoveAll(a => a.Sources.Count > 0 && old.Removed.Contains(Key("action", a.Sources)));
        var had = new HashSet<Guid>();
        foreach (var a in old.Actions.Where(a => a.Edited || a.Done))
        {
            int i = Match(a.Sources, o.Actions.Select(x => had.Contains(x.Id) ? Enumerable.Empty<int>() : x.Sources));
            if (i < 0) o.Actions.Add(a);
            else if (a.Edited) o.Actions[i] = a;
            else { o.Actions[i].Done = true; o.Actions[i].Id = a.Id; }
            had.Add(a.Id);
        }
        return o;
    }

    /// <summary>Takes a point, action or chapter out, and remembers it so that it does not come back.</summary>
    public void Remove(Guid id)
    {
        void Gone(string place, List<int> sources) { if (sources.Count > 0) Removed.Add(Key(place, sources)); }
        foreach (var p in Decisions.Where(p => p.Id == id)) Gone("decision", p.Sources);
        foreach (var p in OpenQuestions.Where(p => p.Id == id)) Gone("question", p.Sources);
        foreach (var a in Actions.Where(a => a.Id == id)) Gone("action", a.Sources);
        foreach (var c in Chapters) foreach (var p in c.Points.Where(p => p.Id == id || c.Id == id)) Gone("point", p.Sources);
        Decisions.RemoveAll(p => p.Id == id);
        OpenQuestions.RemoveAll(p => p.Id == id);
        Actions.RemoveAll(a => a.Id == id);
        Chapters.RemoveAll(c => c.Id == id);
        foreach (var c in Chapters) c.Points.RemoveAll(p => p.Id == id);
        Chapters.RemoveAll(c => c.Points.Count == 0);
    }

    public void EditPoint(Guid id, string text)
    {
        foreach (var p in Decisions.Concat(OpenQuestions).Concat(Chapters.SelectMany(c => c.Points)))
            if (p.Id == id && p.Text != text) { p.Text = text; p.Edited = true; }
    }

    public void EditAction(Guid id, System.Action<Action> how)
    {
        if (Actions.Find(a => a.Id == id) is { } a1) how(a1);
    }

    /// <summary>A speaker has a name now: "Spreker 2" in the texts becomes that name.</summary>
    public void Rename(string old, string name)
    {
        // "Ik" (nobody typed a name yet) is also just a word: only what names somebody changes, not the sentences
        if (old == name || old == L("Ik") || MeetingTranscript.Pattern(old) is not { } p) return;
        string Fix(string s) => p.Replace(s, _ => name);
        Title = Fix(Title);
        Outcome = Fix(Outcome);
        Intro = Fix(Intro);
        foreach (var x in Decisions.Concat(OpenQuestions).Concat(Chapters.SelectMany(c => c.Points))) { x.Lead = Fix(x.Lead); x.Text = Fix(x.Text); }
        foreach (var a in Actions) a.Text = Fix(a.Text);
        Facts = [.. Facts.Select(f => f with { Label = Fix(f.Label) })];
        foreach (var c in Chapters) c.Title = Fix(c.Title);
    }
}
