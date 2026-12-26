using WinAIMagic.Core.Support;
using WinAIMagic.Studio.Meetings;
using Xunit;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Tests;

/// <summary>From sound to a text with speakers, with made-up words: no model runs here.</summary>
public sealed class MeetingTranscriptTests : MeetingTestBase
{
    /// <summary>One word every 0.4 s from `at`.</summary>
    internal static List<HeardWord> Say(string text, double at) =>
        [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((w, i) => new HeardWord(w, at + i * 0.4, at + i * 0.4 + 0.35))];

    internal static MeetingTranscript Example => new(
        [.. Say("Goedemorgen, we bespreken vandaag het nieuwe magazijn in Zwolle. De aannemer wil in maart beginnen.", 1),
         .. Say("Dat klopt, de vergunning is binnen. Ik bel vrijdag met de gemeente over de inrit.", 9),
         .. Say("Prima. Dan vraag ik de offerte voor de stellingen op.", 16)],
        [new("b", 0, 8.5), new("a", 8.6, 15.5), new("b", 15.6, 21)]);

    // MARK: - paragraphs

    [Fact]
    public void WordsBecomeParagraphsPerSpeaker()
    {
        var t = Example;
        Assert.Equal(["S1", "S2"], t.Speakers.Select(s => s.Id));    // numbered in the order they speak, whatever the model calls them
        Assert.Equal(["S1", "S2", "S1"], t.Segments.Select(s => s.Speaker));
        Assert.Equal([1, 2, 3], t.Segments.Select(s => s.Id));
        Assert.StartsWith("Dat klopt, de vergunning is binnen.", t.Segments[1].Text);
        Assert.Equal(9, t.Segments[1].Start, 3);
        Assert.Equal("Spreker 2", t.Name("S2"));
        Assert.Equal(2, t.SegmentAt(10)?.Id);
        Assert.Null(t.SegmentAt(0));
        Assert.Equal(3, t.SegmentAt(500)?.Id);
    }

    [Fact]
    public void APauseAndALongStretchBeginANewParagraph()
    {
        SpeakerTurn[] turns = [new("x", 0, 500)];
        Assert.Single(new MeetingTranscript([.. Say("een twee", 0), .. Say("drie", 2.2)], turns).Segments);
        Assert.Equal(2, new MeetingTranscript([.. Say("een twee", 0), .. Say("drie", 2.3)], turns).Segments.Count);
        // 200 words of one speaker without a pause, a sentence every ten: cut at the first end after a minute
        var t = new MeetingTranscript(Say(string.Join(" ", Enumerable.Range(1, 200).Select(i => i % 10 == 0 ? $"woord{i}." : $"woord{i}")), 0), turns);
        Assert.Equal(2, t.Segments.Count);
        Assert.EndsWith("woord160.", t.Segments[0].Text);
        Assert.Equal(200, t.Segments.Sum(s => s.Text.Split(' ').Length));
        // without an end of a sentence it is not cut in the middle of one
        Assert.Single(new MeetingTranscript(Say(string.Join(" ", Enumerable.Range(1, 200).Select(i => $"w{i}")), 0), turns).Segments);
    }

    [Fact]
    public void AWordBetweenTurnsGoesToTheNearest()
    {
        SpeakerTurn[] turns = [new("a", 0, 2), new("b", 5, 7)];
        Assert.Equal("a", MeetingTranscript.SpeakerAt(3, turns));
        Assert.Equal("b", MeetingTranscript.SpeakerAt(4.5, turns));
        Assert.Null(MeetingTranscript.SpeakerAt(1, []));
        Assert.Single(new MeetingTranscript(Say("alleen ik", 0), []).Speakers);
        Assert.Empty(new MeetingTranscript([], turns).Segments);
    }

    /// <summary>Seen with real speech: the last word of a sentence fell in the next speaker's turn, or the first in the one before.</summary>
    [Fact]
    public void AChangeOfSpeakerMovesToTheEndOfTheSentence()
    {
        // one word every 0.4 s; the change falls after `turn` words
        string[] Texts(string text, int turn) => [.. new MeetingTranscript(Say(text, 0), [new("a", 0, turn * 0.4 - 0.05), new("b", turn * 0.4, 100)]).Segments.Select(s => s.Text)];
        Assert.Equal(["That is cheaper in the long run.", "Do we need a permit?"], Texts("That is cheaper in the long run. Do we need a permit?", 6));
        Assert.Equal(["We talk about it today.", "Good morning. I have the numbers."], Texts("We talk about it today. Good morning. I have the numbers.", 6));
        Assert.Equal(["We talk today.", "Good morning."], Texts("We talk today. Good morning.", 3));
        Assert.Equal(["Do we need a permit?", "I do not know yet."], Texts("Do we need a permit? I do not know yet.", 7));
        Assert.Equal(["That is cheaper in the long run.", "Do we need a permit?"], Texts("That is cheaper in the long run. Do we need a permit?", 5));
        // somebody who breaks in is left where he is
        Assert.Equal(["I think that we should", "no wait a moment please."], Texts("I think that we should no wait a moment please.", 5));
    }

    // MARK: - nothing is lost

    /// <summary>Any mix of speakers, silences and words far from everybody's turns: every word once, in order.</summary>
    [Fact]
    public void EveryWordEndsUpInTheTextOnce()
    {
        var random = new Random();
        for (int round = 0; round < 60; round++)
        {
            double at = 0;
            var words = new List<HeardWord>();
            var turns = new List<SpeakerTurn>();
            int count = random.Next(1, 26);
            for (int part = 0; part < count; part++)
            {
                double from = at;
                for (int i = random.Next(1, 41); i > 0; i--)
                {
                    words.Add(new($"w{words.Count}" + (random.Next(2) == 0 ? "." : ""), at, at + 0.3));
                    at += new[] { 0.3, 0.4, 1.6, 9 }[random.Next(4)];
                }
                // now and then nobody was recognized
                if (part % 4 != 3) turns.Add(new($"{random.Next(1, 5)}", from, at));
                at += new[] { 0, 2, 40 }[random.Next(3)];
            }
            foreach (bool alone in new[] { true, false })
            {
                var t = new MeetingTranscript(words, alone ? [] : turns, alone: alone);
                Assert.Equal(words.Select(w => w.Text), t.Segments.SelectMany(s => s.Text.Split(' ')));
                Assert.Equal(Enumerable.Range(1, t.Segments.Count), t.Segments.Select(s => s.Id));
                Assert.All(t.Segments, s => Assert.Contains(t.Speakers, x => x.Id == s.Speaker));
                // what is missing comes between the paragraphs and takes none away
                var said = t.Places([new(0, 3), new(at / 2, 9), new(at + 5, 1)]);
                Assert.Equal(t.Segments, said.Select(p => p.Said).OfType<MeetingTranscript.Segment>());
                Assert.Equal(t.Segments.Count + 3, said.Count);
            }
        }
    }

    [Fact]
    public void WordsWithoutAVoiceAreOfAnUnknownSpeaker()
    {
        var t = new MeetingTranscript([.. Say("Goedemorgen allemaal.", 0), .. Say("Wie zei dit?", 60)], [new("7", 0, 3)], alone: false);
        Assert.Equal(["S1", "S0"], t.Segments.Select(s => s.Speaker));
        Assert.Equal("Onbekende spreker", t.Name("S0"));
        Assert.Equal("Wie zei dit?", t.Segments[1].Text);
        Assert.Equal("S2", t.NewSpeaker());
        t.Rename("S0", "Karel");
        Assert.Equal("Karel", t.Name("S0"));
        Assert.Equal("S0", new MeetingTranscript(Say("Hallo", 0), [], alone: false).Segments[0].Speaker);    // no voice found at all
        Assert.Equal("S1", new MeetingTranscript(Say("Hallo", 0), [], alone: true).Segments[0].Speaker);     // one person was chosen
    }

    [Fact]
    public void SoundWithoutWordsIsNamedAndSilenceIsNot()
    {
        // half a second each: 20 s of talking, 30 s that differ, 10 s of talking
        var talk = Enumerable.Repeat(0.6f, 40).ToList();
        List<HeardWord> words = [.. Say(string.Join(" ", Enumerable.Range(1, 49).Select(i => $"w{i}")), 0), .. Say(string.Join(" ", Enumerable.Range(1, 24).Select(i => $"x{i}")), 50)];
        List<MeetingTranscript.Missed> Found(float between) => MeetingAudio.Unheard([.. talk, .. Enumerable.Repeat(between, 60), .. talk.Take(20)], words);
        var one = Assert.Single(Found(0.55f));
        Assert.Equal(20, one.Start, 0.6);
        Assert.Equal(50, one.End, 0.6);
        Assert.Empty(Found(0.02f));      // silence
        Assert.Empty(Found(0.3f));       // a hum, much softer than the talking
        // a door that slams is no talking
        var bang = Enumerable.Repeat(0.02f, 60).ToList();
        bang[30] = 0.9f;
        Assert.Empty(MeetingAudio.Unheard([.. talk, .. bang, .. talk.Take(20)], words));
        Assert.Empty(MeetingAudio.Unheard([], words));
        Assert.Empty(MeetingAudio.Unheard(talk, []));
        // real sound in a file: a tone that goes on after the words
        var file = Path.Combine(Root, "a.wav");
        var w = new MeetingAudioWriter(file);
        w.Append(Tone(20));
        w.Finish();
        var levels = MeetingAudio.Levels(file);
        Assert.Equal(40, levels.Count);
        Assert.Equal(20, Assert.Single(MeetingAudio.Unheard(levels, Say("een twee drie", 0))).End, 0.1);
        var t = new MeetingTranscript(Say("een twee drie", 0), []) { Unheard = [new(724, 751)] };
        Assert.Equal("Niet verstaan, 12:04 tot 12:31", t.Places()[^1].Note);
    }

    // MARK: - corrections

    [Fact]
    public void CorrectingKeepsWhatWasHeard()
    {
        var t = Example;
        var heard = t.Segments[1].Text;
        int r = t.Revision;
        t.Correct(2, "Dat klopt.");
        t.Correct(2, "Dat klopt niet.");
        Assert.Equal(heard, t[2]!.Heard);
        Assert.Equal(r + 2, t.Revision);
        t.Restore(2);
        Assert.Equal(heard, t[2]!.Text);
        Assert.Null(t[2]!.Heard);
        t.Correct(2, "   ");
        Assert.Equal(heard, t[2]!.Text);     // an empty text is no correction
    }

    [Fact]
    public void SpeakersAreRenamedMergedAndCorrected()
    {
        var t = Example;
        t.Rename("S1", " Anna ");
        Assert.Equal("Anna", t.Name("S1"));
        t.Assign(3, "S2");
        Assert.Equal(["S1", "S2", "S2"], t.Segments.Select(s => s.Speaker));
        var added = t.NewSpeaker();
        Assert.Equal("S3", added);
        t.Assign(3, added);
        t.Merge("S2", "S1");
        Assert.Equal(["S1", "S3"], t.Speakers.Select(s => s.Id));
        Assert.Equal(["S1", "S1", "S3"], t.Segments.Select(s => s.Speaker));
        var before = MeetingJson.Text(t);
        t.Merge("S1", "S1");
        t.Merge("S1", "S9");
        t.Assign(1, "S9");
        Assert.Equal(before, MeetingJson.Text(t));   // what does not exist changes nothing
    }

    [Fact]
    public void ReplaceTakesWholeWordsAndKeepsTheOriginal()
    {
        var t = new MeetingTranscript(Say("Jansen belt Jansens over jansen. Kosten $1 per stuk", 0), []);
        Assert.Equal(2, t.Count("jansen"));
        Assert.Equal(2, t.Replace("jansen", "Janssen & $1"));
        Assert.Equal("Janssen & $1 belt Jansens over Janssen & $1. Kosten $1 per stuk", t.Segments[0].Text);
        Assert.Equal("Jansen belt Jansens over jansen. Kosten $1 per stuk", t.Segments[0].Heard);
        Assert.Equal(0, t.Replace("(", "x"));
        Assert.Equal(0, t.Replace("", "x"));
    }

    // MARK: - the queue

    internal sealed class FakeEars : IMeetingEars
    {
        public List<string> Log { get; } = [];
        public bool FailTurns, Silent, Slow;
        public async Task<IReadOnlyList<HeardWord>> Words(string sound, string language, Action<double> progress, CancellationToken ct)
        {
            Log.Add("words " + language);
            Assert.Equal(16_000, MeetingAudio.Wav.Open(sound)!.With(w => w.SampleRate));
            if (Slow) await Task.Delay(30_000, ct);
            progress(0.5);
            return Silent ? [] : Say("Hallo daar. Dag.", 0);
        }
        public Task<IReadOnlyList<SpeakerTurn>> Turns(string sound, int? speakers, Action<double> progress, CancellationToken ct)
        {
            Log.Add($"turns {(speakers is { } n ? n : "?")}");
            if (FailTurns) throw new MeetingException("kapot");
            return Task.FromResult<IReadOnlyList<SpeakerTurn>>([new("1", 0, 0.7), new("2", 0.7, 2)]);
        }
        public Task Rest() { Log.Add("rest"); return Task.CompletedTask; }
    }

    [Fact]
    public async Task TheQueueMakesATextAndASmallFile()
    {
        var store = Store();
        var ears = new FakeEars();
        var work = new MeetingWork(store, ears);
        Meeting a = Recording(store, "A"), b = Recording(store, "B");
        store.Update(b.Id, m => m.People = 2);
        work.Transcribe(a.Id);
        work.Transcribe(b.Id);
        work.Transcribe(a.Id);
        Assert.True(work.IsBusy(b.Id));
        await work.Settle();
        Assert.Equal(["words nl", "turns ?", "words nl", "turns 2", "rest"], ears.Log);     // one at a time, and the models leave the memory
        Assert.False(work.Busy);
        Assert.Equal(MeetingStage.Transcribed, store[a.Id]!.Stage);
        Assert.Equal(2, store.Transcript(a.Id)!.Segments.Count);
        // the small file took the place of the recording
        Assert.Equal(["audio.m4a", "meeting.json", "transcript.json", "words.json"], Directory.GetFiles(store.Folder(a.Id)).Select(Path.GetFileName).Order());
        Assert.Equal(6, (await MeetingAudio.LengthAndPeaks(store.Audio(a.Id)!)).Seconds!.Value, 0.2);
    }

    [Fact]
    public async Task AFailedStepIsDoneAgainAndNotTheOneBefore()
    {
        var store = Store();
        var ears = new FakeEars { FailTurns = true };
        var work = new MeetingWork(store, ears);
        var m = Recording(store, "A");
        work.Transcribe(m.Id);
        await work.Settle();
        Assert.Equal("kapot", store[m.Id]!.Problem);
        Assert.Equal(MeetingStage.Recorded, store[m.Id]!.Stage);
        Assert.Equal(MeetingStore.RecordingName, Path.GetFileName(store.Audio(m.Id)));      // the original stays until there is a text
        ears.FailTurns = false;
        work.Transcribe(m.Id);
        await work.Settle();
        Assert.Null(store[m.Id]!.Problem);
        Assert.Equal(["words nl", "turns ?", "rest", "turns ?", "rest"], ears.Log);
        // another language needs other words
        store.Update(m.Id, x => x.Language = "en");
        work.Transcribe(m.Id);
        await work.Settle();
        Assert.Equal(["words nl", "words en"], ears.Log.Where(l => l.StartsWith("words", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task SilenceAndStoppingAndDeleting()
    {
        var store = Store();
        var ears = new FakeEars { Silent = true };
        var work = new MeetingWork(store, ears);
        var m = Recording(store, "A", 1);
        work.Transcribe(m.Id);
        await work.Settle();
        Assert.Equal("Er is geen spraak gevonden in deze opname.", store[m.Id]!.Problem);
        File.Delete(store.FileOf(m.Id, MeetingStore.WordsName));
        ears.Slow = true;
        async Task Started(int words) { while (ears.Log.Count(l => l.StartsWith("words", StringComparison.Ordinal)) < words) await Task.Delay(10); }
        work.Transcribe(m.Id);
        await Started(2);
        work.Cancel(m.Id);
        await work.Settle();
        Assert.Null(store[m.Id]!.Problem);       // stopped by the user is no problem
        Assert.Null(store.Transcript(m.Id));
        Assert.Equal(["meeting.json", "recording.wav"], Directory.GetFiles(store.Folder(m.Id)).Select(Path.GetFileName).Order());
        // deleted while it is worked on: nothing comes back
        work.Transcribe(m.Id);
        await Started(3);
        work.Cancel(m.Id);
        await work.Settle();
        store.Delete(m.Id);
        Assert.False(Directory.Exists(store.Folder(m.Id)));
    }
}

internal static class TestTools
{
    public static R With<T, R>(this T it, Func<T, R> look) where T : IDisposable { using (it) return look(it); }
}
