using System.Text.Json;
using WinAIMagic.Core.Support;
using WinAIMagic.Studio.Meetings;
using Xunit;
using static WinAIMagic.Studio.Tests.MeetingTranscriptTests;

namespace WinAIMagic.Studio.Tests;

/// <summary>Online conversations: two tracks, with made-up sound. No microphone and no sound of the PC is used here.</summary>
public sealed class MeetingOnlineTests : MeetingTestBase
{
    /// <summary>The other apps, as a test plays them.</summary>
    private sealed class FakeOthers : IMeetingInput
    {
        public string Name { get; set; } = "Teams";
        public bool Playing { get; set; } = true;
        public bool Lost { get; set; }
        public bool Slow { get; set; }
        public bool Broken;
        public int Starts;
        public MeetingSound? OnSound;
        /// <summary>A slow start waits for this.</summary>
        public ManualResetEventSlim Ready = new(true);
        public void Start(MeetingSound onSound)
        {
            if (Broken) throw new MeetingException("kapot");
            Starts++;
            Ready.Wait(TimeSpan.FromSeconds(20));
            Lost = false;
            OnSound = onSound;
        }
        public void Stop() => OnSound = null;
    }

    /// <summary>The PC's clock, in the hands of the test.</summary>
    private double now = 1_000;
    private static readonly CallApp Teams = CallApp.All[0], Chrome = CallApp.All.First(a => a.Name == "Chrome"), Zoom = CallApp.All.First(a => a.Name == "Zoom");

    private static short[] Sound(string file)
    {
        using var w = MeetingAudio.Wav.Open(file)!;
        var s = new short[w.Samples];
        w.Read(0, s);
        return s;
    }
    private static double? FirstLoud(short[] s, double from = 0, double? to = null, int rate = MeetingAudio.Rate)
    {
        for (int i = (int)(from * rate); i < Math.Min((to ?? double.MaxValue) * rate, s.Length); i++) if (Math.Abs((int)s[i]) > 9_800) return (double)i / rate;
        return null;
    }

    // MARK: - one clock

    /// <summary>A device that runs 100 parts in a million fast or slow is 0.7 s off after two hours; here it stays within a few ms.</summary>
    [Fact]
    public void TwoHoursOfDriftStaySmall()
    {
        foreach (double ppm in new[] { -300.0, -100, 100, 300 })
        {
            double samples = 0, worst = 0, real = 4_096 / (48_000 * (1 + ppm / 1e6));
            for (int i = 0; i < (int)(7_200 / real); i++)
            {
                double behind = i * real * 48_000 - samples;
                worst = Math.Max(worst, Math.Abs(behind));
                samples += 4_096 + MeetingClock.Correction(behind, 4_096);
            }
            Assert.True(worst / 48_000 < 0.007, $"{ppm}: {worst / 48_000}");
        }
    }

    /// <summary>Clicks at known moments, recorded by a device that is off: they stay at their moments, and no sound falls away.</summary>
    [Fact]
    public void ClicksStayInPlaceOnBothTracks()
    {
        var clock = new MeetingClock(() => now);
        clock.Run(0);
        foreach (double ppm in new[] { 2_000.0, -2_000 })
        {
            var file = Path.Combine(Root, $"{ppm}.wav");
            var w = new MeetingAudioWriter(file, clock);
            double rate = 48_000 * (1 + ppm / 1e6);
            for (int at = 0; at / rate < 60; at += 4_800)
            {
                // a click of 5 ms every 10 s of real time
                var piece = Enumerable.Range(0, 4_800).Select(i => (at + i) / rate % 10 is >= 5 and < 5.005 ? (short)26_000 : (short)0).ToArray();
                now = 1_000 + (at + 4_800) / rate;
                w.Append(piece, host: 1_000 + at / rate);
            }
            w.Finish();
            var s = Sound(file);
            for (int k = 0; k < 6; k++) Assert.Equal(k * 10 + 5, FirstLoud(s, k * 10 + 4, k * 10 + 6)!.Value, 0.012);
        }
    }

    [Fact]
    public void MissingSoundBecomesSilenceAndTakesNoWrite()
    {
        var clock = new MeetingClock(() => now);
        clock.Run(0);
        var file = Path.Combine(Root, "a.wav");
        var w = new MeetingAudioWriter(file, clock);
        now = 1_003;
        w.Append(Tone(1), host: 1_002);         // the device came after two seconds
        now = 1_014;
        w.Append(Tone(1), host: 1_013);         // and was gone for ten
        w.Append(Tone(1), host: 77);            // a stamp that cannot be right: it just came
        w.Fill(20);
        Assert.Equal(20, w.Finish(), 0.001);
        var s = Sound(file);
        Assert.Equal(20 * 48_000, s.Length);
        Assert.Equal(2, FirstLoud(s)!.Value, 0.01);
        Assert.Equal(13, FirstLoud(s, 4)!.Value, 0.01);
        Assert.DoesNotContain(s[(5 * 48_000)..(12 * 48_000)], v => v != 0);
        Assert.InRange(w.Peaks.Count, 79, 83);
    }

    /// <summary>Windows' wave input gives no times, and a busy PC hands a piece over late: that is no missing sound.</summary>
    [Fact]
    public void ALatePieceIsNoMissingSound()
    {
        var clock = new MeetingClock(() => now);
        clock.Run(0);
        var file = Path.Combine(Root, "late.wav");
        var w = new MeetingAudioWriter(file, clock);
        var chance = new Random(4);
        for (int i = 1; i <= 600; i++)
        {
            // up to 15 ms late, and now and then half a second
            now = 1_000 + i * 0.1 + chance.NextDouble() * 0.015 + (i % 97 == 0 ? 0.5 : 0);
            w.Append(Enumerable.Repeat((short)5_000, 4_800).ToArray());
        }
        Assert.Equal(60, w.Finish(), 0.03);
        Assert.DoesNotContain((short)0, Sound(file)[2_400..]);
        // gone for five seconds: that is
        var m = new SteadyMoments();
        Assert.Equal(1, m.Next(1, 0.1), 6);
        Assert.Equal(1.1, m.Next(1.1, 0.1), 6);
        Assert.Equal(6.2, m.Next(6.2, 0.1), 6);
    }

    // MARK: - recording

    private MeetingRecorder Recorder(MeetingStore s, MeetingTests.FakeInput mic, FakeOthers? others, Func<IReadOnlyList<CallApp>>? listening = null) =>
        new(s, () => mic, null, () => 100_000_000_000, a => { if (others != null && a != null) others.Name = a.Name; return others; }, listening ?? (() => []), new MeetingClock(() => now));

    /// <summary>A second of sound on each track (or on one).</summary>
    private void Second(MeetingTests.FakeInput? mic, FakeOthers? others, double volume = 0.5)
    {
        double at = now;
        now += 1;
        mic?.OnSound?.Invoke(Tone(1), at);
        others?.OnSound?.Invoke(Tone(1, volume: volume), at);
    }
    private static void Ticks(MeetingRecorder r, DateTime at) { for (int i = 0; i < 21; i++) r.Tick(at); }

    [Fact]
    public void TwoTracksWithAPauseEndTogether()
    {
        MeetingStore s = Store();
        MeetingTests.FakeInput mic = new();
        FakeOthers others = new();
        var r = Recorder(s, mic, others);
        r.Start(online: true, Teams);
        Assert.Equal(MeetingRecorder.Phase.Recording, r.State);
        Assert.Equal("Teams", r.OthersFrom);
        for (int i = 0; i < 3; i++) Second(mic, others);
        Second(mic, null);
        r.Pause();
        Assert.Null(others.OnSound);     // nothing is heard in a pause
        r.Mark();
        now += 100;
        r.Resume();
        Second(null, others);
        var m = r.Stop()!;
        Assert.Equal(5, m.Duration, 0.02);
        Assert.Equal(4, Assert.Single(m.Marks), 0.02);
        Assert.True(m.Online);
        Assert.Equal("Teams", m.App);
        short[] a = Sound(s.Audio(m.Id)!), b = Sound(s.Others(m.Id)!);
        Assert.Equal(a.Length, b.Length);
        Assert.Null(FirstLoud(a, 4.05));                 // the microphone was silent after the pause
        Assert.Null(FirstLoud(b, 3.05, 3.95));
        Assert.Equal(4, FirstLoud(b, 3.05)!.Value, 0.02);
    }

    [Fact]
    public void TheMicrophoneGoesOnWithoutTheOthers()
    {
        MeetingStore s = Store();
        MeetingTests.FakeInput mic = new();
        FakeOthers others = new() { Broken = true };
        var r = Recorder(s, mic, others);
        r.Start(online: true);
        Assert.Equal(MeetingRecorder.Phase.Recording, r.State);
        Assert.Equal("kapot", r.Trouble?.Failed);
        Second(mic, null); Second(mic, null);
        others.Broken = false;
        Ticks(r, DateTime.UtcNow.AddSeconds(30));
        Assert.Null(r.Trouble);          // tried again by itself
        Assert.Equal(1, others.Starts);
        Second(mic, others);
        var m = r.Stop()!;
        Assert.Equal(3, m.Duration, 0.02);
        Assert.Contains("0:3", Assert.Single(m.Gaps, g => g.Others == true).Words);
        Assert.Equal(2, FirstLoud(Sound(s.Others(m.Id)!))!.Value, 0.02);
        // a PC that cannot do it at all
        var old = Recorder(s, mic, null);
        old.Start(online: true);
        Assert.Equal(MeetingRecorder.Phase.Recording, old.State);
        Assert.NotNull(old.Trouble?.Failed);
        Second(mic, null);
        Assert.Null(s.Others(old.Stop()!.Id));
    }

    /// <summary>Windows takes a moment to hand over the sound of an app. The recording goes on meanwhile, and pause, another app and stop do
    /// not wait for it.</summary>
    [Fact]
    public async Task TheRecordingGoesOnWhileTheOthersStart()
    {
        MeetingStore s = Store();
        MeetingTests.FakeInput mic = new();
        FakeOthers others = new() { Slow = true, Ready = new(false) };
        var r = Recorder(s, mic, others);
        async Task Settled(int starts)
        {
            for (int i = 0; i < 500 && (others.OnSound == null || others.Starts < starts); i++) await Task.Delay(10);
            await Task.Delay(50);
            r.Tick();
        }
        r.Start(online: true, Teams);
        Assert.Equal(MeetingRecorder.Phase.Recording, r.State);
        Assert.Null(r.Trouble);
        Second(mic, null);
        Ticks(r, DateTime.UtcNow.AddSeconds(2));
        // another app chosen meanwhile: that one is taken when the first is done
        r.Take(Zoom);
        others.Ready.Set();
        await Settled(1);
        await Settled(2);
        Assert.Equal("Zoom", r.OthersFrom);
        Assert.Equal(2, others.Starts);
        Second(mic, others);
        // the app closed: started again
        others.Lost = true;
        Ticks(r, DateTime.UtcNow);
        await Settled(3);
        Assert.Equal(3, others.Starts);
        others.Ready.Reset();
        r.Pause();
        r.Resume();
        r.Pause();
        Assert.Equal(MeetingRecorder.Phase.Paused, r.State);
        var m = r.Stop()!;
        others.Ready.Set();
        Assert.Equal(2, m.Duration, 0.02);
        Assert.NotNull(s.Others(m.Id));
    }

    [Fact]
    public async Task OnlyZerosAreSaidAndNotKept()
    {
        MeetingStore s = Store();
        MeetingTests.FakeInput mic = new();
        FakeOthers others = new();
        var r = Recorder(s, mic, others);
        r.Start(online: true);
        Second(mic, others, volume: 0);
        var t = DateTime.UtcNow;
        others.Playing = false;
        for (int i = 0; i < 61; i++) r.Tick(t.AddSeconds(i / 2.0));
        Assert.Null(r.Trouble);          // nothing plays, so nothing is wrong
        others.Playing = true;
        for (int i = 0; i < 61; i++) r.Tick(t.AddSeconds(40 + i / 2.0));
        Assert.NotNull(r.Trouble);
        Assert.Null(r.Trouble.Failed);
        Second(mic, others);
        for (int i = 0; i < 300 && r.OthersLevel == 0; i++) { r.Tick(t.AddSeconds(80)); await Task.Delay(10); }
        Ticks(r, t.AddSeconds(81));
        Assert.Null(r.Trouble);
        Assert.NotNull(s.Others(r.Stop()!.Id));
        r.Start(online: true);
        Second(mic, others, volume: 0);
        var m = r.Stop()!;
        Assert.Null(s.Others(m.Id));
        Assert.NotNull(s.Audio(m.Id));
    }

    [Fact]
    public void TheCallIsFoundWhenItBeginsLater()
    {
        IReadOnlyList<CallApp> apps = [];
        var r = Recorder(Store(), new(), new(), () => apps);
        r.Start(online: true);
        Assert.Null(r.App);
        apps = [Zoom];
        Ticks(r, DateTime.UtcNow);
        Assert.Equal(Zoom, r.App);
        Assert.Equal("Zoom", r.Meeting!.App);
        r.Take(null);
        Ticks(r, DateTime.UtcNow);
        Assert.Null(r.App);              // what the user chose stays
        r.Stop();
    }

    [Fact]
    public async Task ACrashKeepsBothTracks()
    {
        MeetingStore s = Store();
        MeetingTests.FakeInput mic = new();
        FakeOthers others = new();
        var r = Recorder(s, mic, others);
        r.Start(online: true);
        for (int i = 0; i < 4; i++) Second(mic, others);
        Second(null, others);
        var id = r.Meeting!.Id;
        for (int i = 0; i < 300 && r.Seconds < 4.9; i++) { r.Tick(); await Task.Delay(10); }
        // what a crash leaves: the folder as it is now
        var dir = Path.Combine(Root, "after");
        Directory.CreateDirectory(Path.Combine(dir, id.ToString()));
        foreach (var f in Directory.GetFiles(s.Folder(id)))
        {
            using var from = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var to = File.Create(Path.Combine(dir, id.ToString(), Path.GetFileName(f)));
            from.CopyTo(to);
        }
        r.Stop();
        using var again = new MeetingStore(dir);
        Assert.Equal(id, Assert.Single(again.Interrupted).Id);
        await again.Recover(id);
        Assert.Equal(5, again[id]!.Duration, 0.02);
        Assert.True(again[id]!.Online);
        Assert.NotNull(again.Others(id));
    }

    [Fact]
    public void OldRecordingsAndOldVersions()
    {
        // made by 1.14.60
        var m = MeetingJson.Read<Meeting>("""{"date":"2026-12-20T10:00:00Z","duration":12,"gaps":[{"at":3,"seconds":4}],"id":"6F1B2B0E-7C36-4B0B-9F0A-3B1B4A2C5D6E","marks":[],"stage":"recorded","title":"Oud"}""")!;
        Assert.Null(m.Online);
        Assert.Null(m.Gaps[0].Others);
        Assert.Null(MeetingJson.Read<MeetingWork.Heard>("""{"language":"nl","words":[]}""")!.Others);
        // what an older version knows is still there under the same names
        var keys = JsonDocument.Parse(MeetingJson.Text(m with { Online = true, App = "Teams", Crowd = true })).RootElement;
        foreach (var k in new[] { "title", "date", "duration", "stage", "marks", "gaps", "id", "online", "app", "crowd" }) Assert.True(keys.TryGetProperty(k, out _), k);
        Assert.False(keys.GetProperty("gaps")[0].TryGetProperty("words", out _));
        Assert.Equal("recording.wav", MeetingStore.RecordingName);     // the microphone, which an older version plays and writes out
    }

    // MARK: - small files, passing on

    [Fact]
    public async Task KeptSmallBothTracksStayAlignedAndPlayTogether()
    {
        MeetingStore s = Store();
        MeetingTests.FakeInput mic = new();
        FakeOthers others = new();
        var r = Recorder(s, mic, others);
        r.Start(online: true);
        Second(mic, null); Second(null, others); Second(mic, null); Second(null, others);
        var m = r.Stop()!;
        async Task<short[]> Plain(string file)
        {
            var to = Path.Combine(Root, Guid.NewGuid() + ".wav");
            await MeetingAudio.ToPlain(file, to);
            return Sound(to);
        }
        async Task OneFileHoldsBoth()
        {
            var mix = Path.Combine(Root, Guid.NewGuid() + ".m4a");
            await MeetingExport.Write(MeetingExport.Format.Sound, m, null, null, s.Audio(m.Id), mix, others: s.Others(m.Id));
            var both = await Plain(mix);
            for (int k = 0; k < 4; k++) Assert.NotNull(FirstLoud(both, k + 0.4, k + 0.6, 16_000));
        }
        await OneFileHoldsBoth();
        await s.KeepSmall(m.Id);
        Assert.Equal("audio.m4a", Path.GetFileName(s.Audio(m.Id)));
        Assert.Equal("others.m4a", Path.GetFileName(s.Others(m.Id)));
        await OneFileHoldsBoth();
        Assert.Equal(["audio.m4a", "meeting.json", "others.m4a"], Directory.GetFiles(s.Folder(m.Id)).Select(Path.GetFileName).Order());
        short[] a = await Plain(s.Audio(m.Id)!), b = await Plain(s.Others(m.Id)!);
        Assert.Equal(0, (a.Length - b.Length) / 16_000.0, 0.03);
        Assert.Equal(1, FirstLoud(b, rate: 16_000)!.Value, 0.03);
        Assert.Equal(2, FirstLoud(a, 1.5, rate: 16_000)!.Value, 0.03);
    }

    // MARK: - who says what

    [Fact]
    public void MeAndTheOthersByTime()
    {
        List<HeardWord> theirs = [.. Say("Goedemorgen, zullen we beginnen? Ik heb de offerte bekeken en die is te hoog.", 0), .. Say("Dat lijkt mij ook.", 12)],
            mine = [.. Say("Ja graag.", 1.3), .. Say("Dan vraag ik een nieuwe.", 8)];
        var t = new MeetingTranscript(mine, null, theirs, [new("x", 0, 7), new("y", 11, 15)], "nl", alone: false);
        Assert.Equal(["Spreker 1", "Ik", "Spreker 1", "Ik", "Spreker 2"], t.Segments.Select(s => t.Name(s.Speaker)));
        Assert.Equal("Goedemorgen, zullen we beginnen?", t.Segments[0].Text);
        Assert.Equal([1, 2, 3, 4, 5], t.Segments.Select(s => s.Id));
        t.Rename(MeetingTranscript.Me, "Fremen");
        Assert.Equal("Fremen", t.Name(MeetingTranscript.Me));
        Assert.Equal("S3", t.NewSpeaker());
        // more people at this side: told apart, and nobody is "Ik"
        var crowd = new MeetingTranscript(mine, [new("x", 2, 3), new("z", 8, 10)], theirs, [], "nl", alone: true);
        Assert.Equal(["S1", "S2", "S3"], crowd.Speakers.Select(s => s.Id).Order());
        Assert.Equal([MeetingTranscript.Me], new MeetingTranscript(mine, null, [], [], "nl", alone: false).Speakers.Select(s => s.Id));
    }

    [Fact]
    public void EveryWordOfBothTracksOnce()
    {
        var chance = new Random(1);
        for (int round = 0; round < 60; round++)
        {
            List<HeardWord> Track(string n)
            {
                double at = chance.NextDouble() * 20;
                var o = new List<HeardWord>();
                for (int i = chance.Next(81); i > 0; i--)
                {
                    o.Add(new($"{n}{i}" + (chance.Next(6) == 0 ? "." : ""), at, at + 0.3));
                    at += new[] { 0.3, 0.4, 0.5, 2, 9 }[chance.Next(5)];
                }
                return o;
            }
            List<HeardWord> mine = Track("m"), theirs = Track("t");
            var turns = Enumerable.Range(0, 7).Select(i => new SpeakerTurn(chance.Next(1, 4).ToString(), i * 17, i * 17 + 12)).ToList();
            var t = new MeetingTranscript(mine, chance.Next(2) == 0 ? turns : null, theirs, turns, "nl", alone: false);
            var all = t.Segments.SelectMany(s => s.Text.Split(' ')).ToList();
            Assert.Equal(mine.Select(w => w.Text), all.Where(w => w[0] == 'm'));
            Assert.Equal(theirs.Select(w => w.Text), all.Where(w => w[0] == 't'));
            Assert.Equal(t.Segments.Select(s => s.Start).Order(), t.Segments.Select(s => s.Start));
        }
    }

    [Fact]
    public void EchoIsNotMine()
    {
        List<HeardWord> theirs = [.. Say("De aannemer wil in maart beginnen met de fundering van het magazijn in Zwolle en vraagt een voorschot.", 0), .. Say("Ja.", 20), .. Say("Morgen bel ik hem terug.", 30)];
        List<HeardWord> Late(double by) => [.. theirs.Select(w => new HeardWord(w.Text, w.Start + by, w.End + by))];
        // loudspeakers: everything of the others a little later, one word misheard, and the user in between
        var heard = Late(0.18);
        heard[8] = heard[8] with { Text = "funderink" };
        var own = Say("Nee, dat vind ik te veel.", 10);
        List<HeardWord> mine = [.. heard.Concat(own).OrderBy(w => w.Start)];
        Assert.Equal(own, MeetingEcho.Own(mine, theirs));
        // a headset: nothing is taken away
        Assert.Equal(own, MeetingEcho.Own(own, theirs));
        // the user repeats it later, or says a word at the same time: kept
        Assert.Equal(theirs.Count, MeetingEcho.Own(Late(3), theirs).Count);
        Assert.Single(MeetingEcho.Own(Say("Ja.", 20.1), theirs));      // one word without loudspeakers is not certain
        // words the others did not say are always kept, also in the middle of an echo
        heard.Insert(5, new("wacht", heard[4].Start + 0.1, heard[4].End + 0.1));
        Assert.Equal(["wacht"], MeetingEcho.Own(heard, theirs).Select(w => w.Text));
        Assert.Empty(MeetingEcho.Own([], theirs));
        Assert.Equal(mine, MeetingEcho.Own(mine, []));
    }

    /// <summary>Whatever is taken away was said by the others at that moment.</summary>
    [Fact]
    public void OnlyRepeatedWordsAreTakenAway()
    {
        var chance = new Random(2);
        string[] few = ["ja", "nee", "de", "offerte", "vloer", "morgen", "zwolle", "het"];
        for (int round = 0; round < 100; round++)
        {
            List<HeardWord> Track()
            {
                double at = 0;
                return [.. Enumerable.Range(0, 80).Select(_ => { at += new[] { 0.3, 0.4, 1.2 }[chance.Next(3)]; return new HeardWord(few[chance.Next(few.Length)], at, at + 0.25); })];
            }
            List<HeardWord> mine = Track(), theirs = Track();
            foreach (int i in MeetingEcho.Repeated(mine, theirs))
                Assert.Contains(theirs, w => w.Text == mine[i].Text && mine[i].Start - w.Start is >= MeetingEcho.Earliest and <= MeetingEcho.Latest);
        }
    }

    private sealed class TwoEars : IMeetingEars
    {
        public List<string> Asked = [];
        private static string Track(string sound) => Path.GetFileName(sound).Contains("others", StringComparison.Ordinal) ? "others" : "recording";
        public Task<IReadOnlyList<HeardWord>> Words(string sound, string language, Action<double> progress, CancellationToken ct)
        {
            Asked.Add("words " + Track(sound));
            return Task.FromResult<IReadOnlyList<HeardWord>>(Track(sound) == "others" ? Say("Hoe staat het met de vloer?", 0) : Say("Die ligt er morgen in.", 3));
        }
        public Task<IReadOnlyList<SpeakerTurn>> Turns(string sound, int? speakers, Action<double> progress, CancellationToken ct)
        {
            Asked.Add("turns " + Track(sound));
            return Task.FromResult<IReadOnlyList<SpeakerTurn>>([new("a", 0, 6)]);
        }
        public Task Rest() => Task.CompletedTask;
    }

    [Fact]
    public async Task TheWorkHearsBothTracks()
    {
        MeetingStore s = Store();
        MeetingTests.FakeInput mic = new();
        FakeOthers others = new();
        var r = Recorder(s, mic, others);
        r.Start(online: true);
        for (int i = 0; i < 6; i++) Second(mic, others);
        var id = r.Stop()!.Id;
        var ears = new TwoEars();
        var w = new MeetingWork(s, ears);
        w.Transcribe(id);
        await w.Settle();
        var t = s.Transcript(id)!;
        Assert.Equal(["Spreker 1", "Ik"], t.Segments.Select(x => t.Name(x.Speaker)));
        Assert.Equal(["words recording", "words others", "turns others"], ears.Asked);
        Assert.EndsWith(".m4a", s.Others(id));
        // again, with more people at this side: the words are there already
        s.Update(id, m => m.Crowd = true);
        w.Transcribe(id);
        await w.Settle();
        Assert.Equal(["turns others", "turns recording"], ears.Asked.Skip(3));
        Assert.Equal(["S1", "S2"], s.Transcript(id)!.Speakers.Select(x => x.Id));
        // "ik" in a sentence is no name
        var report = MeetingReportTests.Report();
        report.Outcome = "Ik bel en ik schrijf.";
        report.Rename("Ik", "Fremen");
        Assert.Equal("Ik bel en ik schrijf.", report.Outcome);
    }

    // MARK: - the offer

    private static readonly DateTime Start = new(2026, 12, 29, 9, 0, 0);

    [Fact]
    public void AnOfferComesAfterAMomentAndOnce()
    {
        var w = new CallWatch();
        var t = Start;
        void See(double at, params CallApp[] apps) => w.See(apps, t.AddSeconds(at));
        See(0, Teams); See(3, Teams);
        Assert.Null(w.Now);              // a test of the microphone is no call
        See(6, Teams);
        Assert.Equal(new(true, Teams), w.Now);
        w.Answered();
        See(60, Teams); See(63); See(66, Teams); See(90, Teams);
        Assert.Null(w.Now);              // the same call, also after another headset
        See(100); See(110); See(200, Teams); See(206, Teams);
        Assert.Equal(new(true, Teams), w.Now);
        See(210); See(220);
        Assert.Null(w.Now);              // over before an answer
        t = t.AddSeconds(1_000);
        See(0, Chrome); See(6, Chrome);
        Assert.Null(w.Now);
        w.See([Chrome], t.AddSeconds(13), never: new HashSet<string> { Chrome.Id });
        Assert.Null(w.Now);
        See(14, Chrome);
        Assert.Equal(new(true, Chrome), w.Now);
        // an app people mostly chat in is never offered
        var slack = CallApp.All.First(a => a.Name == "Slack");
        t = t.AddSeconds(1_000);
        w = new();
        See(0, slack); See(60, slack);
        Assert.Null(w.Now);
    }

    [Fact]
    public void StoppingIsSuggestedWhenTheCallEnds()
    {
        var w = new CallWatch();
        void See(double at, bool recording, params CallApp[] apps) => w.See(apps, Start.AddSeconds(at), recording);
        for (int s = 0; s < 12; s += 3) See(s, s > 5, Teams);
        Assert.Null(w.Now);              // it is being recorded
        See(12, true); See(24, true);
        Assert.Null(w.Now);
        See(33, true);
        Assert.Equal(new(false, Teams), w.Now);
        See(36, true, Teams);
        Assert.Null(w.Now);              // it was not over
        See(40, true); See(61, true);
        Assert.Equal(new(false, Teams), w.Now);
        w.Answered();
        See(90, true);
        Assert.Null(w.Now);              // said once
        See(93, false);
        // a call that went on after the recording is not offered again; a recording in the room gets no question
        w.See([Chrome], Start.AddSeconds(200), room: true); w.See([Chrome], Start.AddSeconds(230), room: true); w.See([Chrome], Start.AddSeconds(260));
        Assert.Null(w.Now);
    }

    [Fact]
    public void AnswersDoWhatTheySay()
    {
        var r = Recorder(Store(), new(), new());
        CallOffers Offered()
        {
            var o = new CallOffers(r, () => [Teams]);
            o.Look(Start); o.Look(Start.AddSeconds(6));
            Assert.Equal(new(true, Teams), o.Offer);
            Assert.False(r.IsActive);    // it never starts by itself
            return o;
        }
        Offered().Reply(CallOffers.Answer.No);
        Assert.False(r.IsActive);
        Offered().Reply(CallOffers.Answer.Yes);
        Assert.True(r.Meeting!.Online);
        Assert.Equal(Teams, r.App);
        r.Stop();
        Offered().Reply(CallOffers.Answer.Never);
        Assert.Contains(Teams.Id, Settings.Shared.MeetingsNever);
        Assert.False(r.IsActive);
        var never = new CallOffers(r, () => [Teams]);
        never.Look(Start); never.Look(Start.AddSeconds(6));
        Assert.Null(never.Offer);
    }

    [Fact]
    public void WhichProcessBelongsToWhichApp()
    {
        // Teams plays through a web view that it started; Chrome through a helper of its own; Outlook has a web view too
        var running = new Dictionary<int, RunningProgram>
        {
            [4] = new("explorer", 0), [10] = new("ms-teams", 4), [11] = new("msedgewebview2", 10), [12] = new("msedgewebview2", 11),
            [20] = new("chrome", 10), [21] = new("chrome", 20), [30] = new("olk", 4), [31] = new("msedgewebview2", 30), [40] = new("spotify", 4), [50] = new("a", 51), [51] = new("b", 50),
        };
        Assert.Equal((Teams, 10), CallApp.Of(12, running));
        Assert.Equal((Chrome, 20), CallApp.Of(21, running));     // also when a link in Teams opened it
        foreach (int pid in new[] { 31, 40, 50, 99 }) Assert.Null(CallApp.Of(pid, running));
        Assert.Equal([Teams, Chrome], CallApp.Listening([new(21, true, false), new(12, true, true), new(40, true, true)], running));
        Assert.Empty(CallApp.Listening([new(12, false, true)], running));
        Assert.Equal(["Teams", "Chrome"], CallApp.Open(running).Select(a => a.Name));
    }
}
