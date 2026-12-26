using System.Text.RegularExpressions;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

/// <summary>A question about one conversation. The model gets that conversation and nothing else: no tools, no web, no other recordings.
/// Question and answer are not saved.</summary>
/// <param name="Sources">The paragraphs it rests on; none: the app could not find it back.</param>
public sealed partial record MeetingQuestion(string Question, string Answer, IReadOnlyList<int> Sources)
{
    /// <summary>The paragraphs that have most to do with the question, each with its neighbours, in order, up to <paramref name="size"/> letters.</summary>
    internal static List<MeetingTranscript.Segment> Passages(string question, MeetingTranscript t, int size)
    {
        static IEnumerable<string> Words(string s) => MeetingText.Words(MeetingText.Bare(s)).Where(w => w.Length > 2);
        var texts = t.Segments.Select(s => Words(s.Text + " " + t.Name(s.Speaker)).ToHashSet()).ToList();
        // "offertes" also finds "offerte"
        static bool Has(HashSet<string> text, string w) => text.Contains(w) || (w.Length > 5 && text.Any(x => x.StartsWith(w[..^2], StringComparison.Ordinal)));
        // a word that is said everywhere says little
        var weight = new Dictionary<string, double>();
        foreach (var w in Words(question).Distinct())
            if (texts.Count(x => Has(x, w)) is > 0 and var n) weight[w] = Math.Log(1 + (double)texts.Count / n);
        var score = texts.Select(x => weight.Where(w => Has(x, w.Key)).Sum(w => w.Value)).ToList();
        var chosen = new SortedSet<int>();
        int used = 0;
        foreach (int i in Enumerable.Range(0, score.Count).Where(i => score[i] > 0).OrderByDescending(i => score[i]).ThenBy(i => i))
            foreach (int j in new[] { i, i - 1, i + 1 })
            {
                if (j < 0 || j >= t.Segments.Count || chosen.Contains(j)) continue;
                int n = MeetingReporter.Line(t.Segments[j], t).Length + 1;
                if (used + n <= size) { chosen.Add(j); used += n; }
            }
        return [.. chosen.Select(i => t.Segments[i])];
    }

    [GeneratedRegex(@"\s*\[[0-9,;\s–-]+\]")] private static partial Regex Marks();

    /// <summary>Reads "[12, 14]" out of the answer; only paragraphs that exist count.</summary>
    internal static (string Answer, IReadOnlyList<int> Sources) Read(string text, MeetingTranscript t)
    {
        var known = t.Segments.Select(s => s.Id).ToHashSet();
        return (Marks().Replace(text, "").Replace("**", "").Trim(),
            [.. Marks().Matches(text).SelectMany(m => MeetingReport.NumbersIn(m.Value)).Where(known.Contains).Distinct().Order()]);
    }

    public static async Task<MeetingQuestion> Ask(string question, MeetingTranscript t, MeetingReport? r, MeetingWriter writer, CancellationToken ct = default)
    {
        int room = new MeetingReporter(writer).Room;
        var language = MeetingReporter.LanguageName(t.Language);
        string text = string.Join("\n", t.Segments.Select(s => MeetingReporter.Line(s, t))), about = "This is the whole conversation.";
        if (text.Length > room)
        {
            text = string.Join("\n", Passages(question, t, room * 3 / 4).Select(s => MeetingReporter.Line(s, t)));
            about = "The conversation is long: these are the passages that have most to do with the question. Say so when they do not hold the answer.";
            if (r != null)
            {
                var points = r.Chapters.SelectMany(c => c.Points).Concat(r.Decisions).Where(p => p.Sources.Count > 0);
                text += "\n\nPoints from its report:\n" + string.Join("\n", points.Select(p => MeetingReporter.Clean($"{p.Lead} {p.Text}") + $" [{string.Join(", ", p.Sources)}]")).First(room / 5);
            }
        }
        var system = $"""
            You answer a question about one recorded conversation. {MeetingReporter.Guard}
            Answer in {language}, briefly and factually, only from the conversation. End every sentence with the numbers in square brackets of the paragraphs it comes from, like [12]. When it was not said, say that it is not in the conversation, without a number. Never guess.
            """.ReplaceLineEndings("\n");
        var user = $"{about}\n{MeetingReporter.Open}\n{text}\n{MeetingReporter.Close}\n\nThe question of the user: {MeetingReporter.Clean(question.First(1_000))}";
        var (answer, sources) = Read((await writer.Ask(system, user, 1_200, null, ct).ConfigureAwait(false)).Text, t);
        if (answer.Length == 0) throw new MeetingReport.Unreadable(L("Het model gaf geen antwoord. Probeer het nog eens."));
        return new MeetingQuestion(question, answer, sources);
    }
}
