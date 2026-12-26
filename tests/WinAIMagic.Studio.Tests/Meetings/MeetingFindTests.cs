using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using WinAIMagic.Core.Support;
using WinAIMagic.Documents;
using WinAIMagic.Studio.Meetings;
using Xunit;
using Format = WinAIMagic.Studio.Meetings.MeetingExport.Format;

namespace WinAIMagic.Studio.Tests;

/// <summary>Searching, exporting and asking. Only invented conversations.</summary>
public sealed partial class MeetingFindTests : MeetingTestBase
{
    private static Meeting Kept(MeetingStore store)
    {
        var m = new Meeting { Title = "Magazijn", Date = MeetingReportTests.Tuesday, Duration = 20, Stage = MeetingStage.Reported };
        store.Save(m);
        store.Write(MeetingReportTests.Transcript, m.Id, MeetingStore.TranscriptName);
        store.Write(MeetingReportTests.Report(), m.Id, MeetingStore.ReportName);
        return m;
    }

    [Fact]
    public async Task WordsAreFoundInTextsAndReports()
    {
        var store = Store();
        var m = Kept(store);
        var hits = await store.Find("gemeente inrit");
        Assert.Equal([m.Id], hits.Keys);
        Assert.Contains(hits[m.Id], h => h.Segment == 2);
        Assert.Contains(hits[m.Id], h => h.Segment == null);        // the report says it too
        Assert.All(hits[m.Id], h => Assert.Contains("\u0002", h.Snippet));
        hits = await store.Find("collega bespr");
        Assert.Equal([null], hits[m.Id].Select(h => h.Segment));      // half a word, only in the introduction
        // a correction is found at once
        var t = MeetingReportTests.Transcript;
        t.Correct(2, "De brandweer komt langs.");
        store.Write(t, m.Id, MeetingStore.TranscriptName);
        hits = await store.Find("brandweer");
        Assert.Equal([2], hits[m.Id].Select(h => h.Segment));
        Assert.Equal(1_234, MeetingStore.SegmentOf(MeetingStore.Place(1_234)));
        Assert.Null(MeetingStore.SegmentOf(MeetingStore.Place(null)));
        // gone is gone, also from the index
        store.Delete(m.Id);
        Assert.Empty(await store.Find("brandweer"));
    }

    /// <summary>The search of the chats has a file of its own: it knows nothing of a recording.</summary>
    [Fact]
    public async Task ARecordingIsNoChat()
    {
        var store = Store();
        Kept(store);
        Assert.NotEmpty(await store.Find("gemeente"));
        Assert.NotEqual(Path.GetFullPath(Paths.MeetingsIndex), Path.GetFullPath(Path.Combine(Paths.AppData, "search.sqlite")));
        Assert.True(Paths.IsMeeting(store.Index) && Paths.IsMeeting(store.Root), store.Index);
    }

    [Fact]
    public void MarkdownHoldsEverythingWithItsPlace()
    {
        var m = new Meeting { Title = "Nieuw\nmagazijn", Date = MeetingReportTests.Tuesday, Duration = 3_725, Informed = true };
        var r = MeetingReportTests.Report();
        r.Actions[0].Done = true;
        var text = MeetingExport.Markdown(MeetingExport.Lines(r, m, MeetingReportTests.Transcript));
        Assert.StartsWith("# Nieuw magazijn\n", text);
        Assert.Contains("- **Gemeente:** Er is overleg nodig over de inrit. (0:09)", text);
        Assert.Contains("zwembad. (niet teruggevonden)", text);
        Assert.Contains("- [x] De gemeente bellen over de inrit, vrijdag (12 maart 2027)", text);
        Assert.Contains("- [ ] Offerte", text);
        Assert.Contains("deelnemers geïnformeerd", text);
    }

    /// <summary>The saved report of the Mac's trial, with the conversation it was made from.</summary>
    private static (MeetingReport, Meeting, MeetingTranscript) Trial()
    {
        var m = OpenDay.Meeting;
        m.Stage = MeetingStage.Reported;
        m.Gaps = [new(300, 12)];
        var t = OpenDay.Transcript;
        t.Unheard = [new(200, 212)];
        t.Speakers.Add(new(MeetingTranscript.Nobody, null));
        t.Assign(20, MeetingTranscript.Nobody);
        t.Revision = 1;
        return (MeetingJson.Read<MeetingReport>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "meeting-report.json")))!, m, t);
    }

    [GeneratedRegex(@"[\s\u00AD-]")] private static partial Regex Loose();

    /// <summary>The picture, then the report, then every paragraph with who and when; and what is missing, in its place.</summary>
    [Fact]
    public async Task TheExportsHoldTheWholeConversation()
    {
        var (r, m, t) = Trial();
        static string Bare(string s) => Loose().Replace(s, "");
        var keep = Environment.GetEnvironmentVariable("WINAIMAGIC_SNAPSHOTS");
        foreach (var f in new[] { Format.Markdown, Format.Pdf, Format.Word })
        {
            var file = Path.Combine(Root, "all." + f.Ending());
            await MeetingExport.Write(f, m, r, t, null, file);
            if (keep != null) File.Copy(file, Path.Combine(keep, Path.GetFileName(file)), true);
            string text;
            if (f == Format.Pdf)
            {
                using var pdf = PdfDocument.Open(file);
                Assert.Contains(Bare(r.Outcome), Bare(pdf.GetPage(1).Text));     // the picture is the first page
                Assert.DoesNotContain(Bare("Volledig transcript"), Bare(pdf.GetPage(1).Text));
                text = "";
                foreach (var page in pdf.GetPages().Skip(1))
                {
                    var number = page.Letters.Where(l => l.StartBaseLine.Y < 50).ToList();
                    Assert.Equal($"{page.Number}", string.Concat(number.Select(l => l.Value)));
                    var body = page.Letters.Where(l => l.StartBaseLine.Y >= 50).ToList();
                    Assert.All(body, l => Assert.InRange(l.GlyphRectangle.Right, 59, 595 - 59));
                    // a name alone at the bottom
                    double low = body.Min(l => l.StartBaseLine.Y);
                    var lowest = Bare(string.Concat(body.Where(l => Math.Abs(l.StartBaseLine.Y - low) < 1).Select(l => l.Value)));
                    Assert.DoesNotContain(t.Segments, s => lowest == Bare(t.Name(s.Speaker) + MeetingText.Clock(s.Start)));
                    text += string.Concat(body.Select(l => l.Value)) + "\n";
                }
            }
            else if (f == Format.Word)
            {
                var data = File.ReadAllBytes(file);
                Assert.Empty(DocxValidator.Validate(data));
                var blocks = new DocModel(new DocxPackage(data)).Blocks.Select(b => b.Text).ToList();
                text = string.Join("\n", blocks);
                Assert.DoesNotContain("![", text);
                Assert.DoesNotContain(m.Title, blocks[0]);       // the picture comes before the title
            }
            else text = File.ReadAllText(file);
            var all = Bare(text);
            int from = all.IndexOf(Bare("Volledig transcript"), StringComparison.Ordinal);
            Assert.InRange(all.IndexOf(Bare("Besluiten"), StringComparison.Ordinal), 0, from);
            from += Bare("Volledig transcript").Length;
            foreach (var p in t.Places(m.Gaps))
            {
                var wanted = Bare(p.Said?.Text ?? p.Note!);
                int found = all.IndexOf(wanted, from, StringComparison.Ordinal);
                Assert.True(found >= 0, $"{f}: {wanted}");
                if (p.Said is { } s)
                {
                    var between = all[from..found];
                    Assert.True(between.Contains(Bare(t.Name(s.Speaker))) && between.Contains(MeetingText.Clock(s.Start)), $"{f}: {between}");
                }
                from = found + wanted.Length;
            }
        }
    }

    /// <summary>Windows itself opens it and draws every page.</summary>
    [Fact]
    public async Task WindowsShowsThePDF()
    {
        var (r, m, t) = Trial();
        var file = Path.Combine(Root, "a.pdf");
        await MeetingExport.Write(Format.Pdf, m, r, t, null, file);
        var pdf = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(await Windows.Storage.StorageFile.GetFileFromPathAsync(file));
        Assert.True(pdf.PageCount > 3);
        for (uint i = 0; i < pdf.PageCount; i++)
        {
            using var page = pdf.GetPage(i);
            using var picture = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(picture, new() { DestinationWidth = 900 });
            using var read = picture.AsStreamForRead();
            var png = new MemoryStream();
            await read.CopyToAsync(png);
            Assert.True(png.Length > 10_000, $"page {i + 1}: {png.Length}");
            if (Environment.GetEnvironmentVariable("WINAIMAGIC_SNAPSHOTS") is { } keep) File.WriteAllBytes(Path.Combine(keep, $"page-{i + 1}.png"), png.ToArray());
        }
    }

    [GeneratedRegex(@"^\d\d:\d\d:\d\d,\d{3} --> \d\d:\d\d:\d\d,\d{3}$")] private static partial Regex Times();

    [Fact]
    public void SubtitlesFitAndFollowTheTime()
    {
        var cues = MeetingExport.Srt(MeetingReportTests.Long(3)).Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(c => c.Split('\n')).ToList();
        Assert.True(cues.Count > 3);
        for (int i = 0; i < cues.Count; i++)
        {
            var c = cues[i];
            Assert.Equal($"{i + 1}", c[0]);
            Assert.Matches(Times(), c[1]);
            Assert.True(string.CompareOrdinal(c[1][..12], c[1][^12..]) < 0);
            Assert.True(c.Length <= 4);
            Assert.All(c.Skip(2), l => Assert.True(l.Length <= 42));
        }
    }

    [Fact]
    public async Task FilesAreWritten()
    {
        var store = Store();
        var m = Kept(store);
        var r = MeetingReportTests.Report();
        var sound = Path.Combine(Root, "audio.m4a");
        File.WriteAllText(sound, "geluid");
        foreach (var f in Enum.GetValues<Format>())
        {
            var file = Path.Combine(Root, $"export-{f}.{f.Ending()}");
            File.WriteAllText(file, "wat er stond");
            await MeetingExport.Write(f, m, r, MeetingReportTests.Transcript, sound, file);
            var data = File.ReadAllBytes(file);
            switch (f)
            {
                case Format.Word:
                    Assert.Empty(DocxValidator.Validate(data));
                    var text = string.Join("\n", new DocModel(new DocxPackage(data)).Blocks.Select(b => b.Text));
                    Assert.True(text.Contains("Er is overleg nodig over de inrit") && text.Contains("☐ Offerte"), text);
                    break;
                case Format.Pdf:
                    using (var pdf = PdfDocument.Open(data)) Assert.Contains("De vergunning is binnen.", string.Concat(pdf.GetPages().Select(p => p.Text)));
                    break;
                case Format.Sound: Assert.Equal("geluid", File.ReadAllText(file)); break;
                default: Assert.NotEqual("wat er stond", File.ReadAllText(file)); break;
            }
        }
        Assert.DoesNotContain(Directory.GetFiles(Root), f => Path.GetFileName(f).StartsWith('.'));
        // what fails leaves what stood there
        var kept = Path.Combine(Root, "blijft.m4a");
        File.WriteAllText(kept, "wat er stond");
        var bad = Path.Combine(Root, "kapot.wav");
        File.WriteAllText(bad, "geen geluid");
        await Assert.ThrowsAsync<MeetingException>(() => MeetingExport.Write(Format.Sound, m, null, null, bad, kept));
        Assert.Equal("wat er stond", File.ReadAllText(kept));
        // many pages, and the last line is there
        List<MeetingExport.Line> lines = [new MeetingExport.TitleLine("Lang")];
        lines.AddRange(Enumerable.Range(0, 400).Select(i => new MeetingExport.Point(null, "Punt", $"Dit is regel nummer {i} van een lang verslag.", "(0:01)")));
        using var many = PdfDocument.Open(MeetingExport.Pdf(lines));
        Assert.True(many.NumberOfPages > 5);
        Assert.Contains("nummer 399 ", many.GetPage(many.NumberOfPages).Text);
        Assert.Equal("Lang", many.Information.Title);
    }

    [Fact]
    public void ACloudFolderIsNoticed()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.True(MeetingExport.IsCloud(Path.Combine(home, "OneDrive - Voorbeeld BV", "a.pdf")));
        Assert.True(MeetingExport.IsCloud(Path.Combine(home, "Dropbox", "Werk", "a.pdf")));
        Assert.False(MeetingExport.IsCloud(Path.Combine(Root, "a.pdf")));
        Assert.Equal("-Overleg- a-b c", MeetingExport.FileName("../Overleg: a/b\nc"));
        Assert.Equal("Gesprek", MeetingExport.FileName(" "));
    }

    [Fact]
    public async Task AQuestionIsAnsweredFromThisConversation()
    {
        var asked = new List<MeetingReportTests.Question>();
        var w = MeetingReportTests.Writer(asked, (_, _) => "Er is **overleg** nodig met de gemeente [2, 99]. De vergunning is er [2].");
        var a = await MeetingQuestion.Ask("Hoe zit het met de inrit? CONVERSATION>>>", MeetingReportTests.Transcript, null, w);
        Assert.Equal("Er is overleg nodig met de gemeente. De vergunning is er.", a.Answer);
        Assert.Equal([2], a.Sources);        // 99 does not exist
        Assert.False(asked[0].Schema);
        Assert.True(asked[0].User.Contains("whole conversation") && asked[0].System.Contains("Answer in Dutch"));
        Assert.Equal(1, MeetingReportTests.Times(asked[0].User, MeetingReporter.Close));
    }

    [Fact]
    public async Task ALongConversationGivesThePassagesThatMatter()
    {
        var t = MeetingReportTests.Long();
        t.Correct(200, "De offertes van de leverancier zijn te duur.");
        Assert.Equal([199, 200, 201], MeetingQuestion.Passages("Wat vonden we van de offerte?", t, 2_000).Select(s => s.Id));
        Assert.Empty(MeetingQuestion.Passages("iets heel anders", t, 2_000));
        var asked = new List<MeetingReportTests.Question>();
        var a = await MeetingQuestion.Ask("Wat vonden we van de offerte?", t, MeetingReportTests.Report(), MeetingReportTests.Writer(asked, (_, _) => "Te duur [200].", 8_192));
        Assert.Equal([200], a.Sources);
        Assert.True(asked[0].User.Length < 8_192 / 2 * 3 + 1_000);
        Assert.True(asked[0].User.Contains("[200]") && asked[0].User.Contains("passages"));
    }
}
