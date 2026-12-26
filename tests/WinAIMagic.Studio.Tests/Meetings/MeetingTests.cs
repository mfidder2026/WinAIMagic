using WinAIMagic.Core.Support;
using WinAIMagic.Studio.Meetings;
using Xunit;

namespace WinAIMagic.Studio.Tests;

/// <summary>A folder of its own, Dutch, and made-up sound and words: no microphone, no model, no recording of the user.</summary>
public abstract class MeetingTestBase : IDisposable
{
    protected string Root { get; } = Path.Combine(Path.GetTempPath(), "wam-meetings-" + Guid.NewGuid().ToString("N")[..12]);
    private readonly List<MeetingStore> stores = [];

    protected MeetingTestBase()
    {
        Directory.CreateDirectory(Root);
        Paths.AppData = Path.Combine(Root, "app");
        Settings.Shared = Settings.Load();
        Settings.Shared.Language = "nl";
    }

    protected MeetingStore Store()
    {
        var s = new MeetingStore();
        stores.Add(s);
        return s;
    }

    public virtual void Dispose()
    {
        GC.SuppressFinalize(this);
        foreach (var s in stores) s.Dispose();
        Settings.Shared = Settings.Load();
        try { Directory.Delete(Root, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    protected static short[] Tone(double seconds, int rate = MeetingAudio.Rate, double volume = 0.5) =>
        [.. Enumerable.Range(0, (int)(seconds * rate)).Select(i => (short)(volume * 32_767 * Math.Sin(i * 440.0 * 2 * Math.PI / rate)))];

    protected static double? Length(string file) { using var w = MeetingAudio.Wav.Open(file); return w?.Seconds; }

    /// <summary>A finished recording of a tone.</summary>
    protected static Meeting Recording(MeetingStore store, string title, double seconds = 6)
    {
        var m = new Meeting { Title = title, Duration = seconds, Language = "nl" };
        store.Save(m);
        var w = new MeetingAudioWriter(store.FileOf(m.Id, MeetingStore.RecordingName));
        w.Append(Tone(seconds));
        w.Finish();
        return m;
    }
}

/// <summary>The page Opnames, with made-up sound: the microphone is never used here.</summary>
public sealed class MeetingTests : MeetingTestBase
{
    /// <summary>A microphone that gives what the test gives it.</summary>
    private sealed class FakeInput : IMeetingInput
    {
        public string Name => "Testmicrofoon";
        public Action<short[]>? OnSound;
        public int Starts;
        public bool Broken;
        public void Start(Action<short[]> onSound)
        {
            if (Broken) throw new MeetingException("Er is geen microfoon aangesloten.");
            Starts++;
            OnSound = onSound;
        }
        public void Stop() => OnSound = null;
    }

    // MARK: - the file

    [Fact]
    public async Task ARecordingCutOffAtAnyMomentCanBeRead()
    {
        var file = Path.Combine(Root, "recording.wav");
        var w = new MeetingAudioWriter(file);
        for (int i = 0; i < 20; i++) w.Append(Tone(0.5));
        w.Pause();   // (waits until it is written)
        // never closed, as after a crash: the whole of it, and cut in the middle of a sample
        Assert.Equal(10, Length(file)!.Value, 2);
        var cut = Path.Combine(Root, "cut.wav");
        using (var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var part = new byte[MeetingAudio.HeaderBytes + 96_000 * 3 + 1];
            from.ReadExactly(part);
            File.WriteAllBytes(cut, part);
        }
        Assert.Equal(3, Length(cut)!.Value, 2);
        Assert.True(MeetingAudio.Close(cut));
        Assert.Equal(3, Length(cut)!.Value, 2);
        Assert.Equal(MeetingAudio.HeaderBytes + 96_000 * 3, new FileInfo(cut).Length);
        // closed as it should be, it is the same sound
        Assert.Equal(10, w.Finish(), 2);
        Assert.Equal(10, Length(file)!.Value, 2);
        var peaks = (await MeetingAudio.LengthAndPeaks(file)).Peaks;
        Assert.Equal(240, peaks.Count);
        Assert.True(peaks.Min() > 0.7);
        Assert.False(MeetingAudio.Close(Path.Combine(Root, "no.wav")));
        Assert.False(MeetingAudio.Close(file), "it has its length already");
    }

    [Fact]
    public void TimeWithoutSoundIsNoted()
    {
        using var w = new MeetingAudioWriter(Path.Combine(Root, "recording.wav"));
        var t = DateTime.UtcNow;
        w.Append(Tone(1), t);
        w.Append(Tone(1), t.AddSeconds(1));
        w.Append(Tone(1), t.AddSeconds(62));     // the lid was closed for a minute
        w.Pause();                               // wanted: no gap
        w.Append(Tone(1), t.AddSeconds(200));
        w.Pause();
        var gap = Assert.Single(w.Gaps);
        Assert.Equal(2, gap.At, 2);
        Assert.Equal(60, gap.Seconds, 2);
        Assert.Equal(4, w.Seconds, 2);
    }

    /// <summary>Windows makes the small file and reads it back.</summary>
    [Fact]
    public async Task TheSmallFileIsWhole()
    {
        string file = Path.Combine(Root, "a.wav"), small = Path.Combine(Root, "a.m4a"), plain = Path.Combine(Root, "plain.wav");
        var w = new MeetingAudioWriter(file);
        w.Append(Tone(30));
        w.Finish();
        await MeetingAudio.Compress(file, small);
        Assert.True(new FileInfo(small).Length < new FileInfo(file).Length / 5, $"{new FileInfo(small).Length}");
        await MeetingAudio.ToPlain(small, plain);
        using var made = MeetingAudio.Wav.Open(plain)!;
        Assert.Equal(MeetingAudio.HearRate, made.SampleRate);
        Assert.Equal(30, made.Seconds, 0.2);
        Assert.Equal(3, Directory.GetFiles(Root).Length);
        // cut off halfway it is not whole, and nothing takes the recording's place
        File.WriteAllText(file, "geen geluid");
        await Assert.ThrowsAsync<MeetingException>(() => MeetingAudio.Compress(file, small));
    }

    // MARK: - recording

    private static MeetingRecorder Recorder(MeetingStore s, FakeInput input, Func<string?>? busy = null, Func<long>? free = null) =>
        new(s, () => input, busy, free ?? (() => 100_000_000_000));

    [Fact]
    public void RecordingPauseMarkAndStop()
    {
        var s = Store();
        var input = new FakeInput();
        var r = Recorder(s, input);
        r.Start();
        Assert.Equal(MeetingRecorder.Phase.Recording, r.State);
        Assert.Same(r, MeetingRecorder.Active);
        Assert.Empty(s.Interrupted);     // the one being made is no leftover
        input.OnSound!(Tone(2));
        r.Pause();
        Assert.Null(input.OnSound);      // the microphone is off in a pause
        r.Mark();
        r.Resume();
        input.OnSound!(Tone(1));
        r.Rename("Overleg nieuwbouw");
        r.SetInformed(true);
        var m = r.Stop()!;
        Assert.Equal(3, m.Duration, 2);
        Assert.Equal(2, Assert.Single(m.Marks), 2);
        Assert.Empty(m.Gaps);
        Assert.Null(MeetingRecorder.Active);
        // and it is there after a restart
        var back = Store().Meetings[0];
        Assert.Equal("Overleg nieuwbouw", back.Title);
        Assert.Equal(MeetingStage.Recorded, back.Stage);
        Assert.True(back.Informed);
        Assert.Equal("Testmicrofoon", back.Microphone);
    }

    [Fact]
    public async Task ARecordingAfterACrashComesBack()
    {
        var s = Store();
        var input = new FakeInput();
        var r = Recorder(s, input);
        r.Start();
        var id = r.Meeting!.Id;
        input.OnSound!(Tone(4));
        r.Mark();
        for (int i = 0; i < 100 && r.Seconds < 4; i++) { r.Tick(); await Task.Delay(20); }
        // the app is gone (its file is not held any more); a new start finds it
        r.Stop(quitting: true);
        var file = s.FileOf(id, MeetingStore.RecordingName);
        var bytes = File.ReadAllBytes(file);
        MeetingAudio.Header().CopyTo(bytes, 0);
        File.WriteAllBytes(file, bytes);
        s.Update(id, m => { m.Stage = MeetingStage.Recording; m.Duration = 0; });
        var again = Store();
        Assert.Equal([id], again.Interrupted.Select(m => m.Id));
        await again.Recover(id);
        Assert.Empty(again.Interrupted);
        Assert.Equal(4, again[id]!.Duration, 2);
        Assert.Single(again[id]!.Marks);
        Assert.Equal(MeetingStage.Recorded, again[id]!.Stage);
    }

    [Fact]
    public void AMicrophoneThatGoesAway()
    {
        var input = new FakeInput();
        var r = Recorder(Store(), input);
        r.Start();
        input.OnSound!(Tone(1));
        input.Broken = true;
        r.Restart();
        Assert.NotNull(r.Warning);
        Assert.Equal(MeetingRecorder.Phase.Recording, r.State);     // it waits for a microphone
        input.Broken = false;
        r.Tick(DateTime.UtcNow.AddSeconds(10));
        Assert.Equal(2, input.Starts);
        input.OnSound!(Tone(1));
        Assert.Equal(2, r.Stop()!.Duration, 2);
    }

    [Fact]
    public void AFullDiskStopsAndKeeps()
    {
        var s = Store();
        var input = new FakeInput();
        long free = 100_000_000_000;
        var r = Recorder(s, input, free: () => free);
        r.Start();
        input.OnSound!(Tone(1));
        free = 4_000_000_000;
        for (int i = 0; i < 101; i++) r.Tick();
        Assert.NotNull(r.Warning);      // said before it stops
        free = 1_000_000_000;
        for (int i = 0; i < 101; i++) r.Tick();
        Assert.Equal(MeetingRecorder.Phase.Idle, r.State);
        Assert.NotNull(r.Problem);
        Assert.Equal(1, s.Meetings[0].Duration, 2);
        r.Start();
        Assert.False(r.IsActive);       // no room, no start
        Assert.Single(s.Meetings);
    }

    [Fact]
    public void NoMicrophoneNoRecording()
    {
        var s = Store();
        var r = Recorder(s, new FakeInput { Broken = true });
        r.Start();
        Assert.False(r.IsActive);
        Assert.Equal("Er is geen microfoon aangesloten.", r.Problem);
        Assert.Empty(s.Meetings);
        Assert.Empty(Directory.GetDirectories(s.Root));
        Assert.Null(MeetingRecorder.Active);
    }

    [Fact]
    public void SpeakingAQuestionWaitsForTheRecording()
    {
        var r = Recorder(Store(), new FakeInput(), busy: () => "Je spreekt nu een vraag in.");
        r.Start();
        Assert.False(r.IsActive);
        Assert.Equal("Je spreekt nu een vraag in.", r.Problem);
    }

    // MARK: - the library

    [Fact]
    public async Task BringingAFileIn()
    {
        string wav = Path.Combine(Root, "Interview bakker.wav"), m4a = Path.Combine(Root, "Overleg.m4a");
        var w = new MeetingAudioWriter(wav);
        w.Append(Tone(3));
        w.Finish();
        await MeetingAudio.Compress(wav, m4a);
        var s = Store();
        var m = await s.BringIn(wav);
        Assert.Equal("Interview bakker", m.Title);
        Assert.Equal(3, m.Duration, 2);
        Assert.Equal("audio.wav", Path.GetFileName(s.Audio(m.Id)));
        Assert.True(File.Exists(wav), "the user's file stays");
        // a kind Windows has to read
        var other = await s.BringIn(m4a);
        Assert.Equal(3, other.Duration, 0.2);
        Assert.Equal(240, other.Peaks!.Count);
        Assert.Equal(["audio.m4a", "meeting.json"], Directory.GetFiles(s.Folder(other.Id)).Select(Path.GetFileName).Order());
        // not sound: nothing stays behind
        var fake = Path.Combine(Root, "tekst.mp3");
        File.WriteAllText(fake, "geen geluid");
        foreach (var bad in new[] { fake, Path.Combine(Root, "film.mov") }) await Assert.ThrowsAsync<MeetingException>(() => s.BringIn(bad));
        Assert.Equal(2, Directory.GetDirectories(s.Root).Length);
    }

    [Fact]
    public void RenameSearchAndDelete()
    {
        var s = Store();
        Meeting a = new() { Title = "Overleg met Ève over de vloer" }, b = new() { Title = "Interview" };
        s.Save(a);
        s.Save(b);
        s.Rename(b.Id, "  Interview bakker ");
        s.Rename(a.Id, "   ");
        Assert.Equal("Interview bakker", s[b.Id]!.Title);
        Assert.Equal([a.Id], MeetingStore.Matching("eve VLOER", s.Meetings).Select(m => m.Id));
        Assert.Equal(2, MeetingStore.Matching(" ", s.Meetings).Count);
        s.Delete(a.Id);
        Assert.False(Directory.Exists(s.Folder(a.Id)));
        Assert.Equal([b.Id], Store().Meetings.Select(m => m.Id));
    }

    [Fact]
    public async Task APageThatCannotBeReadDoesNotLoseTheSound()
    {
        var s = Store();
        var id = Recording(s, "A", 2).Id;
        File.WriteAllText(s.FileOf(id, MeetingStore.MeetingName), "{kapot");
        var again = Store();
        Assert.Equal([id], again.Interrupted.Select(m => m.Id));
        await again.Recover(id);
        Assert.Equal(2, again[id]!.Duration, 2);
    }

    [Fact]
    public void AnUnknownRecordingIsNotWritten()
    {
        var s = Store();
        Assert.Throws<OperationCanceledException>(() => s.Write(new MeetingTranscript(), Guid.NewGuid(), MeetingStore.TranscriptName));
        Assert.Equal("Gesprek van 9 maart 2027 10:00", MeetingStore.TitleOf(new DateTime(2027, 3, 9, 10, 0, 0)));
    }
}
