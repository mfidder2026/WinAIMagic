using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

/// <summary>Where the sound comes from: the microphone, or a test's own sound (one channel at 48 kHz).</summary>
public interface IMeetingInput
{
    string Name { get; }
    /// <summary>Throws when there is no microphone.</summary>
    void Start(Action<short[]> onSound);
    void Stop();
}

/// <summary>Records a conversation in the room to disk (Nieuwe opname), until the user stops it. Used on the UI thread, which calls
/// <see cref="Tick"/> ten times a second while it records.</summary>
/// <param name="busy">Why it cannot start now (a question is being dictated), or null.</param>
public sealed class MeetingRecorder(MeetingStore store, Func<IMeetingInput> input, Func<string?>? busy = null, Func<long>? freeDisk = null)
{
    public enum Phase { Idle, Recording, Paused }

    internal const long LeastDisk = 2_000_000_000, LittleDisk = 5_000_000_000;

    private readonly Func<long> free = freeDisk ?? (() => FreeAt(store.Root));
    private IMeetingInput? source;
    private MeetingAudioWriter? writer;
    private int ticks;
    private DateTime? quietSince;
    private DateTime lastRestart, listeningSince;
    private bool diskLow;

    public Phase State { get; private set; }
    public Meeting? Meeting { get; private set; }
    public string Microphone { get; private set; } = "";
    /// <summary>Why there is no recording, or why it stopped by itself.</summary>
    public string? Problem { get; set; }
    /// <summary>Something to do about while it goes on: no sound, very quiet, little disk left.</summary>
    public string? Warning { get; private set; }
    public float Level { get; private set; }
    public double Seconds { get; private set; }
    public bool IsActive => State != Phase.Idle;

    /// <summary>It started, paused, stopped, or has something to say.</summary>
    public event Action? Changed;
    /// <summary>A recording is ready. Not when the app quits.</summary>
    public Action<Meeting>? Finished { get; set; }

    /// <summary>The recorder at work: speaking a question and recording do not go together.</summary>
    public static MeetingRecorder? Active { get; private set; }

    internal static long FreeAt(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return long.MaxValue; }
    }

    // MARK: - start and stop

    public void Start()
    {
        if (IsActive) return;
        Problem = null;
        Warning = null;
        diskLow = false;
        if (busy?.Invoke() is { } why) { Fail(why); return; }
        if (free() <= LeastDisk) { Fail(L("Er is minder dan 2 GB vrij op de schijf. Maak eerst ruimte.")); return; }
        source = input();
        var m = new Meeting { Title = MeetingStore.TitleOf(DateTime.Now), Stage = MeetingStage.Recording, Microphone = source.Name };
        try
        {
            store.Live = m.Id;
            store.Save(m);
            writer = new MeetingAudioWriter(store.FileOf(m.Id, MeetingStore.RecordingName));
            Meeting = m;
            Microphone = source.Name;
            Listen();
        }
        catch (Exception e)
        {
            source.Stop();
            writer?.Dispose();
            store.Live = null;
            try { store.Delete(m.Id); } catch (Exception d) when (d is IOException or UnauthorizedAccessException) { AppLog.Error("Opnames", d.Message); }
            Fail(e is MeetingException ? e.Message : L($"De microfoon start niet: {e.Message}"));
            return;
        }
        ticks = 0;
        quietSince = null;
        Seconds = 0;
        State = Phase.Recording;
        Active = this;
        AppLog.Info("Opnames", $"{m.Id} recording started");
        Changed?.Invoke();
    }

    private void Fail(string why)
    {
        Problem = why;
        State = Phase.Idle;
        Meeting = null;
        writer = null;
        source = null;
        Changed?.Invoke();
    }

    private void Listen()
    {
        if (source is not { } s || writer is not { } w) return;
        listeningSince = DateTime.UtcNow;
        s.Start(sound => w.Append(sound));
    }

    /// <summary>The microphone changed, or the PC woke up: go on with what there is now. The writer notes the time without sound.</summary>
    public void Restart()
    {
        if (State != Phase.Recording || source is not { } s) return;
        lastRestart = DateTime.UtcNow;
        s.Stop();
        try
        {
            Listen();
            Microphone = s.Name;
            AppLog.Info("Opnames", "the microphone started again");
        }
        catch (Exception e) when (e is MeetingException or InvalidOperationException or IOException)
        {
            Warning = L("De microfoon is weg. De opname gaat verder zodra er weer een is.");
        }
        Changed?.Invoke();
    }

    public void Pause()
    {
        if (State != Phase.Recording) return;
        source?.Stop();
        writer?.Pause();
        Level = 0;
        Warning = null;
        State = Phase.Paused;
        Keep();
    }

    public void Resume()
    {
        if (State != Phase.Paused) return;
        State = Phase.Recording;
        Restart();
    }

    /// <summary>Remembers this moment.</summary>
    public void Mark()
    {
        if (!IsActive || writer is not { } w || Meeting is not { } m) return;
        Meeting = m with { Marks = [.. m.Marks, w.Seconds] };
        Keep();
    }

    public void Rename(string title)
    {
        if (Meeting is not { } m || m.Title == title) return;
        Meeting = m with { Title = title };
        Keep();
    }

    public void SetInformed(bool on)
    {
        if (Meeting is not { } m) return;
        Meeting = m with { Informed = on };
        Keep();
    }

    private static Meeting Titled(Meeting m) => string.IsNullOrWhiteSpace(m.Title) ? m with { Title = MeetingStore.TitleOf(m.Date) } : m;

    /// <summary>Marks and gaps are on disk at once: they survive a crash as the sound does.</summary>
    private void Keep()
    {
        if (writer is not { } w || Meeting is not { } m) return;
        Meeting = m = m with { Gaps = w.Gaps, Duration = w.Seconds };
        try { store.Save(Titled(m)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Error("Opnames", e.Message); }
        Changed?.Invoke();
    }

    /// <summary>Ends the recording; it is in the library when this returns.</summary>
    /// <param name="quitting">The app closes: nothing goes on with it now.</param>
    public Meeting? Stop(bool quitting = false)
    {
        if (!IsActive || writer is not { } w || Meeting is not { } m) return null;
        source?.Stop();
        double seconds = w.Finish();
        m = Titled(m with { Duration = seconds, Gaps = w.Gaps, Peaks = w.Peaks, Stage = MeetingStage.Recorded });
        try { store.Save(m); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the sound is on disk: the next start offers to recover it
            Problem = L($"De opname staat op de schijf, maar kon niet worden bijgeschreven: {e.Message}");
        }
        store.Live = null;
        writer = null;
        source = null;
        Meeting = null;
        Warning = null;
        Level = 0;
        State = Phase.Idle;
        Active = null;
        AppLog.Info("Opnames", $"{m.Id} recording stopped, {(int)m.Duration} s, {m.Gaps.Count} gaps");
        Changed?.Invoke();
        if (!quitting) Finished?.Invoke(m);
        return m;
    }

    // MARK: - watching over it

    private void StopFor(string why)
    {
        Stop();
        Problem = why;
        Changed?.Invoke();
    }

    /// <summary>Ten times a second for the meter; every ten seconds the disk.</summary>
    public void Tick(DateTime? at = null)
    {
        if (writer is not { } w) return;
        var now = at ?? DateTime.UtcNow;
        Seconds = w.Seconds;
        Level = State == Phase.Recording ? w.Level : 0;
        if (w.Failure is { } failure) { StopFor(L($"De opname is gestopt: schrijven op de schijf lukt niet ({failure.Message}). Wat er al was, is bewaard.")); return; }
        if (Seconds >= MeetingAudio.LongestSeconds) { StopFor(L("De opname is gestopt: langer dan 12 uur kan niet in één opname. Alles is bewaard.")); return; }
        if (ticks++ % 100 == 0)
        {
            long left = free();
            if (left < LeastDisk) { StopFor(L("De opname is gestopt: er is minder dan 2 GB vrij op de schijf. Wat er al was, is bewaard.")); return; }
            diskLow = left < LittleDisk;
        }
        if (State != Phase.Recording) return;
        var before = Warning;
        // no sound for three seconds: the microphone went without a word
        var heard = w.LastSound is { } l && l > listeningSince ? l : listeningSince;
        if ((now - heard).TotalSeconds > 3)
        {
            if ((now - lastRestart).TotalSeconds > 3) Restart();
            Warning = L("Er komt geen geluid binnen. De opname gaat verder zodra de microfoon het weer doet.");
        }
        else
        {
            if (w.Level > 0.25) quietSince = null; else quietSince ??= now;
            Warning = diskLow ? L("De schijf raakt vol. Bij minder dan 2 GB stopt de opname vanzelf.")
                : quietSince is { } q && (now - q).TotalSeconds > 20 ? L("Het is erg stil. Staat de microfoon dichtbij genoeg?") : null;
        }
        if (Warning != before) Changed?.Invoke();
    }
}
