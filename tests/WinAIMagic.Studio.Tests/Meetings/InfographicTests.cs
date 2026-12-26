using System.Windows.Media;
using UglyToad.PdfPig;
using WinAIMagic.Studio.Meetings;
using Xunit;

namespace WinAIMagic.Studio.Tests;

/// <summary>The picture of a report. All reports here are invented.</summary>
public sealed class InfographicTests : MeetingTestBase
{
    private static readonly string[] LongWords = ["arbeidsongeschiktheidsverzekeringsadviseur", "meervoudigepersoonlijkheidsstoornis", "vrachtwagencombinatieverhuurbedrijf",
        "gemeentelijkebestemmingsplanwijziging", "aansprakelijkheidswaardevaststellingsveranderingen", "magazijnstellingeninspectie"];
    private static readonly string[] Sentences = ["De offerte ligt klaar en gaat morgen de deur uit.", "Er is overleg nodig met de gemeente over de inrit aan de noordzijde van het terrein, omdat vrachtwagens daar nu niet kunnen draaien.",
        "Akkoord.", "De levertijd is twaalf weken. Dat is langer dan gehoopt. Daarom zoeken we een tweede leverancier, die ook in het weekend kan leveren en die ervaring heeft met koelruimtes van deze omvang."];

    /// <summary>Report number `n` of twenty: each with other amounts of everything.</summary>
    private static (MeetingReport, Meeting, MeetingTranscript) Example(int n)
    {
        string Text(int i) => i % 3 == 0 ? $"De {LongWords[(n + i) % LongWords.Length]} controleert dit nog een keer." : Sentences[(n + i) % Sentences.Length];
        string Big(int i) { var w = LongWords[(n + i) % LongWords.Length]; return char.ToUpperInvariant(w[0]) + w[1..]; }
        List<MeetingReport.Point> Points(int count, int seed) => [.. Enumerable.Range(0, count).Select(i => new MeetingReport.Point
        {
            Lead = i % 2 != 0 ? "" : n % 4 == 0 ? Big(i + seed) : "Planning", Text = Text(i + seed), Sources = [1 + i % 3],
        })];
        string[] values = ["€ 1.240.000", "12 weken", "3", "4.500 m²"];
        var r = new MeetingReport
        {
            Kind = (MeetingKind)(n % 4),
            Outcome = n % 5 == 4 ? "" : Text(n + 1),
            Chapters = [.. Enumerable.Range(0, n % 9).Select(i => new MeetingReport.Chapter
            {
                Title = i % 3 == 1 ? Big(i) : $"Onderwerp {i + 1}", Start = i, Points = Points(1 + (i + n) % 6, i), Icon = (MeetingIcon)((n + i) % 16),
            })],
            Decisions = Points(n % 4, 2),
            Actions = [.. Enumerable.Range(0, n * 3 % 11).Select(i => new MeetingReport.Action
            {
                Text = Text(i + 1), Sources = [2], Owner = i % 3 == 2 ? null : i % 2 == 0 ? "S1" : Big(i),
                Due = i % 2 == 0 ? "vóór vrijdag" : null, Day = i % 2 == 0 ? MeetingReportTests.Tuesday.AddDays(3) : null, Done = i % 4 == 1,
            })],
            OpenQuestions = Points((n + 1) % 3, 4),
            Facts = [.. Enumerable.Range(0, n % 5).Select(i => new MeetingReport.Fact(values[i], i == 1 ? Big(0) : "budget", [1]))],
            Said = n % 2 == 1 ? new("Er is overleg nodig over de inrit", 2) : null,
        };
        var title = n % 3 == 0 ? $"Overleg met de {LongWords[n % LongWords.Length]} over het nieuwe magazijn" : "Nieuw magazijn Zwolle";
        return (r, new Meeting { Title = title, Date = MeetingReportTests.Tuesday, Duration = 3_725 }, MeetingReportTests.Transcript);
    }

    private static string Bare(string s) => string.Concat(s.ToLowerInvariant().Where(char.IsLetterOrDigit));

    [Fact]
    public void TwentyReportsAreDrawnWhole()
    {
        var keep = Environment.GetEnvironmentVariable("WINAIMAGIC_SNAPSHOTS");
        Parallel.For(0, 20, new ParallelOptions { MaxDegreeOfParallelism = 4 }, n =>
        {
            var (r, m, t) = Example(n);
            var info = new Infographic(r, m, t);
            Assert.True(info.Cards.Count <= Infographic.MostCards, $"{n}");
            var png = info.Png();
            int width = (png[16] << 24) + (png[17] << 16) + (png[18] << 8) + png[19], height = (png[20] << 24) + (png[21] << 16) + (png[22] << 8) + png[23];
            Assert.Equal(3_200, width);
            Assert.True(height < 9_000, $"{n}: {height}");
            var bytes = info.Pdf();
            if (keep != null) { File.WriteAllBytes(Path.Combine(keep, $"info-{n}.png"), png); File.WriteAllBytes(Path.Combine(keep, $"info-{n}.pdf"), bytes); }
            // every word is in it: nothing was cut off, and nothing stands outside the sheet or over its own card's edge
            using var pdf = PdfDocument.Open(bytes);
            var page = pdf.GetPage(1);
            Assert.Equal(1_600, page.Width, 1.0);
            Assert.All(page.Letters, l => Assert.InRange(l.GlyphRectangle.Right, 0, 1_600 - 59));
            Assert.All(page.Letters, l => Assert.InRange(l.StartBaseLine.Y, 30, page.Height - 30));
            var there = Bare(page.Text);
            Assert.DoesNotContain("…", page.Text);
            List<string> wanted = [info.Title, info.Outcome, .. info.Also, .. info.Tiles.SelectMany(x => new[] { x.Value, x.Label }), .. info.Cards.Select(c => c.Title)];
            foreach (var b in info.Cards.SelectMany(c => c.Blocks))
                wanted.AddRange(b switch
                {
                    Infographic.Words w => [w.Text],
                    Infographic.Bullets all => all.All.Select(x => x.Text),
                    Infographic.Quoted q => [q.Text],
                    Infographic.Todo a => [a.Text, a.Who ?? "", a.Due ?? ""],
                    _ => [],
                });
            foreach (var w in wanted) Assert.True(there.Contains(Bare(w), StringComparison.Ordinal), $"{n}: {w}");
        });
    }

    [Fact]
    public void ItTakesTheReportsOwnWords()
    {
        var t = MeetingReportTests.Transcript;
        var r = MeetingReportTests.Report();
        var m = new Meeting { Title = "Mijn titel", Date = MeetingReportTests.Tuesday, Duration = 60 };
        var first = new Infographic(r, m, t).All;
        Assert.Contains("Mijn titel", first);
        Assert.DoesNotContain("zwembad", first);     // what was not found back does not go into a picture
        Assert.True(first.Contains("vrijdag") && first.Contains("Anna"));
        // a correction and a tick are in it at once
        r.EditPoint(r.Chapters[0].Points[0].Id, "De aannemer begint op 1 maart.");
        r.EditAction(r.Actions[0].Id, a => a.Done = true);
        var second = new Infographic(r, m, t).All;
        Assert.NotEqual(first, second);
        Assert.Contains("begint op 1 maart", second);
        Assert.Contains($"1 van {r.Actions.Count(a => !a.IsUnfounded)} klaar", second);
        // nothing but an intro: still a picture
        Assert.NotEmpty(new Infographic(new MeetingReport(), m, null).Png(1));
    }

    /// <summary>Found by the Mac in the trial with a real model: a quote about the date stood under the tent, two chapters were gone without a word, and an
    /// action nobody had taken did not say so.</summary>
    [Fact]
    public void NothingGoesMissingInSilence()
    {
        var t = new MeetingTranscript { Speakers = [new("S1", null)] };
        t.Segments.AddRange(Enumerable.Range(1, 12).Select(i => new MeetingTranscript.Segment(i, "S1", i * 10, i * 10 + 8, $"Zin nummer {i} van het gesprek.")));
        var r = new MeetingReport
        {
            Chapters = [.. Enumerable.Range(0, 9).Select(i => new MeetingReport.Chapter { Title = $"Hoofdstuk {i}", Start = (i + 1) * 10, Points = [.. Enumerable.Range(0, i == 0 ? 1 : 2).Select(_ => new MeetingReport.Point { Text = "Iets.", Sources = [i + 1] })] })],
            Actions = [new() { Text = "De koffer nakijken", Sources = [2] }],
            Said = new("Zin nummer 1 van het gesprek.", 1),
        };
        var m = new Meeting { Title = "Overleg", Date = MeetingReportTests.Tuesday, Duration = 60 };
        static IEnumerable<string> Quoted(Infographic i) => i.Cards.Where(c => c.Blocks.Any(b => b is Infographic.Quoted)).Select(c => c.Title);
        var info = new Infographic(r, m, t);
        Assert.Equal(["Hoofdstuk 0", "Hoofdstuk 7", "Hoofdstuk 8"], info.Also);
        Assert.Empty(Quoted(info));          // its chapter is not in the picture
        r.Said = new("Zin nummer 4 van het gesprek.", 4);
        info = new Infographic(r, m, t);
        Assert.Equal(["Hoofdstuk 3"], Quoted(info));
        Assert.Contains("Nog niemand", info.All);
    }

    [Fact]
    public void LongTextIsShortenedAtASentence()
    {
        Assert.Equal("De levertijd is twaalf weken. Dat is langer dan gehoopt.", Infographic.Short(Sentences[3]));
        var one = string.Concat(Enumerable.Repeat("woord ", 40)) + "einde.";
        Assert.Equal(one, Infographic.Short(one));       // one long sentence stays whole
        foreach (var w in LongWords)
        {
            var b = Infographic.Breakable("De " + w);
            Assert.True(b.Split('\u00AD').Length > 4, b);
            Assert.Equal("De " + w, b.Replace("\u00AD", ""));
        }
        Assert.Equal("maga-zijn-stel-lin-ge-nin-spec-tie", Infographic.Breakable("magazijnstellingeninspectie").Replace('\u00AD', '-'));
        Assert.Equal("korte woorden", Infographic.Breakable("korte woorden"));
    }

    /// <summary>Segoe UI allows that it is put into a document.</summary>
    [Fact]
    public void TheFontMayGoIntoAPDF()
    {
        foreach (var face in Enum.GetValues<Paper.Face>())
        {
            var f = Paper.Fonts.For(face);
            Assert.StartsWith("Segoe UI", f.FamilyNames.Values.First());
            Assert.True(f.EmbeddingRights is FontEmbeddingRight.Installable or FontEmbeddingRight.Editable or FontEmbeddingRight.PreviewAndPrint, $"{face}: {f.EmbeddingRights}");
        }
    }
}
