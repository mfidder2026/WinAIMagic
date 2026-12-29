using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

/// <summary>A piece of sound (one channel at 48 kHz), and when it began in seconds of <see cref="MeetingClock.Awake"/>, when the device says so.</summary>
public delegate void MeetingSound(short[] sound, double? began = null);

/// <summary>Where the sound comes from: the microphone, the other apps, or a test's own sound.</summary>
public interface IMeetingInput
{
    string Name { get; }
    /// <summary>Throws when there is no microphone.</summary>
    void Start(MeetingSound onSound);
    void Stop();
    /// <summary>Starting takes a moment: it is done away from the screen.</summary>
    bool Slow => false;
    /// <summary>Something plays that should be heard.</summary>
    bool Playing => false;
    /// <summary>It is not the right thing to listen to any more (the app closed, another came): it is started again. Asked every other second.</summary>
    bool Lost => false;
}

/// <summary>Records a conversation to disk (Nieuwe opname), until the user stops it: in the room with the microphone, or online with a second
/// track for the sound of the other apps. The microphone goes on whatever happens to the other track. Used on the UI thread, which calls
/// <see cref="Tick"/> ten times a second while it records.</summary>
/// <param name="busy">Why it cannot start now (a question is being dictated), or null.</param>
/// <param name="others">The sound of an app, or of every app; null when this PC cannot give it.</param>
/// <param name="listening">Which apps use a microphone now.</param>
/// <param name="clock">The tests' own.</param>
public sealed class MeetingRecorder(MeetingStore store, Func<IMeetingInput> input, Func<string?>? busy = null, Func<long>? freeDisk = null,
    Func<CallApp?, IMeetingInput?>? others = null, Func<IReadOnlyList<CallApp>>? listening = null, MeetingClock? clock = null)
{
    public enum Phase { Idle, Recording, Paused }
    /// <summary>What is wrong with the second track.</summary>
    /// <param name="Failed">Why it does not start; null: only silence comes in while something plays.</param>
    public sealed record OthersTrouble(string? Failed);

    internal const long LeastDisk = 2_000_000_000, LittleDisk = 5_000_000_000;

    private readonly Func<long> free = freeDisk ?? (() => FreeAt(store.Root));
    private IMeetingInput? source;
    private MeetingAudioWriter? writer;
    private int ticks;
    private DateTime? quietSince;
    private DateTime lastRestart, listeningSince;
    private bool diskLow;

    private IMeetingInput? theirs;
    private MeetingAudioWriter? theirWriter;
    private MeetingClock? time;
    private bool chosen;
    private DateTime othersTried;
    /// <summary>The second track is being started, away from the screen.</summary>
    private Task? starting;
    /// <summary>Since when something plays while only zeros come in; and since when the second track does not run.</summary>
    private DateTime? zerosSince, goneSince;
    private readonly List<MeetingGap> othersGaps = [];

    /// <summary>The app whose sound is taken, chosen or found; null: every app's.</summary>
    public CallApp? App { get; private set; }
    /// <summary>Whose sound the second track is ("Teams", "alle apps").</summary>
    public string OthersFrom { get; private set; } = "";
    public OthersTrouble? Trouble { get; private set; }
    public float OthersLevel { get; private set; }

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

    /// <param name="online">Also what the other apps play: of <paramref name="app"/>, or of the app that uses the microphone now.</param>
    public void Start(bool online = false, CallApp? app = null)
    {
        if (IsActive) return;
        Problem = null;
        Warning = null;
        diskLow = false;
        if (busy?.Invoke() is { } why) { Fail(why); return; }
        if (free() <= LeastDisk) { Fail(L("Er is minder dan 2 GB vrij op de schijf. Maak eerst ruimte.")); return; }
        source = input();
        var m = new Meeting { Title = MeetingStore.TitleOf(DateTime.Now), Stage = MeetingStage.Recording, Microphone = source.Name, Online = online ? true : null };
        try
        {
            store.Live = m.Id;
            store.Save(m);
            time = online ? clock ?? new MeetingClock() : null;
            writer = new MeetingAudioWriter(store.FileOf(m.Id, MeetingStore.RecordingName), time);
            if (online) theirWriter = new MeetingAudioWriter(store.FileOf(m.Id, MeetingStore.OthersName), time);
            Meeting = m;
            Microphone = source.Name;
            time?.Run(0);
            Listen();
        }
        catch (Exception e)
        {
            source.Stop();
            writer?.Dispose();
            theirWriter?.Dispose();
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
        if (online)
        {
            chosen = app != null;
            App = app ?? listening?.Invoke().FirstOrDefault();
            ListenToOthers(DateTime.UtcNow);
        }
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
        theirWriter = null;
        time = null;
        Changed?.Invoke();
    }

    private void Listen()
    {
        if (source is not { } s || writer is not { } w) return;
        listeningSince = DateTime.UtcNow;
        s.Start((sound, began) => w.Append(sound, host: began));
    }

    // MARK: - the others

    /// <summary>Starts the second track, or starts it again. When it fails the microphone goes on, and it is tried again.</summary>
    private void ListenToOthers(DateTime now)
    {
        // (while it starts there is nothing to stop or to start: what changed is seen when it is done)
        if (State != Phase.Recording || starting != null || theirWriter is not { } w) return;
        theirs?.Stop();
        othersTried = now;
        var s = theirs = others?.Invoke(App);
        if (s == null) { OthersFailed(L("Deze Windows geeft het geluid van andere apps niet."), now); return; }
        void Begin() => s.Start((sound, began) => w.Append(sound, host: began));
        if (s.Slow)
        {
            goneSince ??= now;
            var asked = App;
            starting = Task.Run(Begin);
            startedFor = asked;
            return;
        }
        try { Begin(); } catch (Exception e) { OthersFailed(e.Message, now); return; }
        OthersStarted(s, now);
    }

    private CallApp? startedFor;

    /// <summary>The start that was done away from the screen is ready.</summary>
    private void SeeOthersStart(DateTime now)
    {
        if (starting is not { IsCompleted: true } done || theirs is not { } s) return;
        starting = null;
        othersTried = now;
        if (done.Exception?.InnerException is { } problem) OthersFailed(problem.Message, now); else OthersStarted(s, now);
        // another app was chosen, or found, meanwhile
        if (App != startedFor) ListenToOthers(now);
    }

    private void OthersStarted(IMeetingInput s, DateTime now)
    {
        OthersFrom = s.Name;
        if (goneSince is { } from && (now - from).TotalSeconds is > 1.5 and var gone) othersGaps.Add(new(Math.Max(Far - gone, 0), gone, true));
        goneSince = null;
        if (Trouble?.Failed != null) Trouble = null;
        if (Meeting is { } m && m.App != App?.Name) { Meeting = m with { App = App?.Name }; Keep(); }
        else Changed?.Invoke();
    }

    private void OthersFailed(string why, DateTime now)
    {
        if (Trouble?.Failed == null) AppLog.Error("Opnames", $"the sound of other apps does not start: {why}");
        goneSince ??= now;
        Trouble = new(why);
        Changed?.Invoke();
    }

    /// <summary>The second track stops, also while it still starts: that start then stops itself.</summary>
    private void LeaveOthers()
    {
        starting = null;
        theirs?.Stop();
    }

    /// <summary>The user says whose sound it is; null: every app's.</summary>
    public void Take(CallApp? app)
    {
        if (Meeting?.Online != true) return;
        chosen = true;
        App = app;
        zerosSince = null;
        Trouble = null;
        ListenToOthers(DateTime.UtcNow);
        Changed?.Invoke();
    }

    /// <summary>Every other second.</summary>
    private void WatchOthers(DateTime now)
    {
        if (theirWriter is not { } w || State != Phase.Recording || starting != null) return;
        if (goneSince != null)
        {
            if ((now - othersTried).TotalSeconds > 5) ListenToOthers(now);
            return;
        }
        // the call began after the recording, or moved to another app
        if (!chosen && listening?.Invoke() is { Count: > 0 } apps && (App == null || !apps.Contains(App)))
        {
            App = apps[0];
            ListenToOthers(now);
        }
        else if (theirs is { Lost: true }) ListenToOthers(now);
        if (starting != null || goneSince != null) return;
        if (theirs is { } s && s.Name != OthersFrom) { OthersFrom = s.Name; Changed?.Invoke(); }
        // zeros while something plays: that sound does not come through; once something was heard, silence is silence
        if (w.Heard || theirs?.Playing != true)
        {
            zerosSince = null;
            if (Trouble is { Failed: null }) { Trouble = null; Changed?.Invoke(); }
            return;
        }
        zerosSince ??= now;
        if ((now - zerosSince.Value).TotalSeconds <= 15) return;
        if (Trouble == null) { Trouble = new((string?)null); Changed?.Invoke(); }
        if ((now - othersTried).TotalSeconds > 30) ListenToOthers(now);
    }

    /// <summary>How long the recording is: both tracks run on one clock.</summary>
    private double Far => Math.Max(writer?.Seconds ?? 0, theirWriter?.Seconds ?? 0);

    /// <summary>Both tracks end at the same moment.</summary>
    private void Even()
    {
        time?.Stop();
        if (theirWriter is not { } w) return;
        double end = Far;
        writer?.Fill(end);
        w.Fill(end);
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
        LeaveOthers();
        writer?.Pause();
        theirWriter?.Pause();
        Even();
        Level = OthersLevel = 0;
        Warning = null;
        State = Phase.Paused;
        Keep();
    }

    public void Resume()
    {
        if (State != Phase.Paused) return;
        State = Phase.Recording;
        time?.Run(Far);
        Restart();
        ListenToOthers(DateTime.UtcNow);
    }

    /// <summary>Remembers this moment.</summary>
    public void Mark()
    {
        if (!IsActive || writer == null || Meeting is not { } m) return;
        Meeting = m with { Marks = [.. m.Marks, Far] };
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

    private IReadOnlyList<MeetingGap> Gaps(MeetingAudioWriter w) => [.. w.Gaps.Concat(othersGaps).OrderBy(g => g.At)];

    /// <summary>Marks and gaps are on disk at once: they survive a crash as the sound does.</summary>
    private void Keep()
    {
        if (writer is not { } w || Meeting is not { } m) return;
        Meeting = m = m with { Gaps = Gaps(w), Duration = Far };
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
        LeaveOthers();
        w.Pause();
        theirWriter?.Pause();
        Even();
        double seconds = w.Finish();
        var peaks = w.Peaks;
        if (theirWriter is { } second)
        {
            second.Finish();
            if (second.Heard) peaks = MeetingAudio.Both(peaks, second.Peaks);
            // only zeros: there is nothing in it, and the microphone is then all there is
            else try { File.Delete(store.FileOf(m.Id, MeetingStore.OthersName)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Error("Opnames", e.Message); }
        }
        m = Titled(m with { Duration = seconds, Gaps = Gaps(w), Peaks = peaks, Stage = MeetingStage.Recorded });
        try { store.Save(m); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the sound is on disk: the next start offers to recover it
            Problem = L($"De opname staat op de schijf, maar kon niet worden bijgeschreven: {e.Message}");
        }
        store.Live = null;
        writer = null;
        source = null;
        theirs = null;
        theirWriter = null;
        time = null;
        App = null;
        chosen = false;
        zerosSince = goneSince = null;
        othersGaps.Clear();
        OthersFrom = "";
        Trouble = null;
        Meeting = null;
        Warning = null;
        Level = OthersLevel = 0;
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
        Seconds = Far;
        Level = State == Phase.Recording ? w.Level : 0;
        OthersLevel = State == Phase.Recording ? theirWriter?.Level ?? 0 : 0;
        if ((w.Failure ?? theirWriter?.Failure) is { } failure) { StopFor(L($"De opname is gestopt: schrijven op de schijf lukt niet ({failure.Message}). Wat er al was, is bewaard.")); return; }
        if (Seconds >= MeetingAudio.LongestSeconds) { StopFor(L("De opname is gestopt: langer dan 12 uur kan niet in één opname. Alles is bewaard.")); return; }
        SeeOthersStart(now);
        if (ticks % 20 == 0) WatchOthers(now);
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
                // (online it is normal to listen for minutes)
                : theirWriter == null && quietSince is { } q && (now - q).TotalSeconds > 20 ? L("Het is erg stil. Staat de microfoon dichtbij genoeg?") : null;
        }
        if (Warning != before) Changed?.Invoke();
    }
}
