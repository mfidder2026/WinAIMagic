// The list of apps and the rules for when to offer follow Kleoth (https://github.com/ofcRS/kleoth), Apache License 2.0:
// MeetingAppCatalog.swift and MeetingDetector.swift. Changed for MacAIMagic and WinAIMagic: a shorter list, with the names of the Windows
// programs, simpler rules, no window titles. The licence is in licenses/Kleoth.txt.
using WinAIMagic.Core.Support;

namespace WinAIMagic.Studio.Meetings;

public enum CallKind { Call, Browser, Chat }

/// <summary>A program that runs: its file name without .exe, in small letters, and who started it.</summary>
public readonly record struct RunningProgram(string Exe, int Parent);

/// <summary>A program that uses sound now: it listens to a microphone, or plays something.</summary>
public readonly record struct SoundProgram(int Pid, bool Listens, bool Plays);

/// <summary>An app people hold online conversations in. <see cref="Id"/> is the name of its program.</summary>
public sealed record CallApp(string Id, string Name, CallKind Kind)
{
    /// <summary>In the order that counts when more than one listens.</summary>
    public static readonly IReadOnlyList<CallApp> All =
    [
        new("ms-teams", "Teams", CallKind.Call), new("teams", "Teams", CallKind.Call), new("zoom", "Zoom", CallKind.Call),
        new("ciscocollabhost", "Webex", CallKind.Call), new("webex", "Webex", CallKind.Call), new("webexmta", "Webex", CallKind.Call),
        new("chrome", "Chrome", CallKind.Browser), new("msedge", "Edge", CallKind.Browser), new("firefox", "Firefox", CallKind.Browser),
        new("arc", "Arc", CallKind.Browser), new("brave", "Brave", CallKind.Browser), new("vivaldi", "Vivaldi", CallKind.Browser), new("opera", "Opera", CallKind.Browser),
        new("slack", "Slack", CallKind.Chat), new("discord", "Discord", CallKind.Chat), new("whatsapp", "WhatsApp", CallKind.Chat),
        new("whatsapp.root", "WhatsApp", CallKind.Chat), new("signal", "Signal", CallKind.Chat),
    ];

    /// <summary>The app a program belongs to, and its first program: a browser's sound comes from a helper, and Teams' from a web view, that it
    /// started itself.</summary>
    public static (CallApp App, int Root)? Of(int pid, IReadOnlyDictionary<int, RunningProgram> running)
    {
        CallApp? app = null;
        int root = 0;
        for (int i = 0; i < 16 && running.TryGetValue(pid, out var p); i++, pid = p.Parent)
        {
            var its = All.FirstOrDefault(a => a.Id == p.Exe);
            if (app == null) app = its;
            else if (its != app) break;
            if (app != null) root = pid;
        }
        return app == null ? null : (app, root);
    }

    /// <summary>What uses the microphone now, the likeliest first.</summary>
    public static IReadOnlyList<CallApp> Listening(IEnumerable<SoundProgram> sound, IReadOnlyDictionary<int, RunningProgram> running)
    {
        var now = sound.Where(s => s.Listens).Select(s => Of(s.Pid, running)?.App).OfType<CallApp>().ToHashSet();
        return [.. All.Where(now.Contains)];
    }

    /// <summary>The ones that are open, to choose from.</summary>
    public static IReadOnlyList<CallApp> Open(IReadOnlyDictionary<int, RunningProgram> running)
    {
        var there = running.Values.Select(p => p.Exe).ToHashSet();
        return [.. All.Where(a => there.Contains(a.Id)).DistinctBy(a => a.Name)];
    }
}

/// <summary>When to offer to record, and when to say that the call seems over. Only rules: the time comes from outside.</summary>
public sealed class CallWatch
{
    /// <param name="Start">Offer to record; false: suggest to stop.</param>
    public sealed record Offer(bool Start, CallApp App);
    private sealed class Held(CallApp app, DateTime since) { public CallApp App => app; public DateTime Since => since; public DateTime? Gone; public bool Settled; }

    /// <summary>How long an app listens before it counts as a call; a browser may only look for a voice command.</summary>
    private static double Patience(CallKind k) => k == CallKind.Call ? 5 : 12;
    /// <summary>A shorter gap (another headset) is the same call.</summary>
    private const double Gap = 8, Over = 20;

    private readonly Dictionary<string, Held> held = [];
    /// <summary>The call being recorded, and whether was said that it is over.</summary>
    private CallApp? recorded;
    private bool saidOver;

    public Offer? Now { get; private set; }

    /// <param name="recording">An online recording runs.</param>
    /// <param name="room">A recording of the room runs. Neither gets an offer to start.</param>
    public void See(IReadOnlyList<CallApp> apps, DateTime at, bool recording = false, bool room = false, IReadOnlySet<string>? never = null)
    {
        foreach (var a in apps) if (held.TryGetValue(a.Id, out var had)) had.Gone = null; else held[a.Id] = new Held(a, at);
        foreach (var (id, h) in held.ToList())
        {
            if (apps.Any(a => a.Id == id)) continue;
            h.Gone ??= at;
            if ((at - h.Gone.Value).TotalSeconds >= Gap && !(recording && recorded?.Id == id)) held.Remove(id);
        }
        if (recording || room)
        {
            // what goes on during a recording is recorded: no question about it afterwards
            foreach (var h in held.Values) h.Settled = true;
            if (Now is { Start: true }) Now = null;
        }
        if (!recording)
        {
            recorded = null;
            saidOver = false;
            if (Now is { Start: false } || Now is { Start: true } n && (!held.ContainsKey(n.App.Id) || never?.Contains(n.App.Id) == true)) Now = null;
            if (room || Now != null) return;
            var due = held.Values.Where(h => h.Gone == null && !h.Settled && h.App.Kind != CallKind.Chat && never?.Contains(h.App.Id) != true && (at - h.Since).TotalSeconds >= Patience(h.App.Kind)).ToList();
            if (CallApp.All.Select(a => due.Find(h => h.App == a)).FirstOrDefault(h => h != null) is not { } first) return;
            first.Settled = true;
            Now = new Offer(true, first.App);
            return;
        }
        // the call that is recorded: the first that listens, and the next when people move to another app
        if (apps.Count > 0 && (recorded == null || !apps.Contains(recorded))) recorded = apps[0];
        if (recorded == null || !held.TryGetValue(recorded.Id, out var call)) return;
        if (call.Gone is { } gone)
        {
            if (saidOver || (at - gone).TotalSeconds < Over) return;
            saidOver = true;
            Now = new Offer(false, recorded);
        }
        else
        {
            saidOver = false;
            if (Now is { Start: false }) Now = null;
        }
    }

    /// <summary>The user chose; the same call is not asked about again.</summary>
    public void Answered() => Now = null;
}

/// <summary>Looks which app listens, when the user asked for that, and offers to record. It never starts by itself; no window title is read, and
/// the log gets the name of the app and nothing else. On the UI thread.</summary>
/// <param name="listening">Which apps use a microphone now.</param>
public sealed class CallOffers(MeetingRecorder recorder, Func<IReadOnlyList<CallApp>> listening)
{
    public enum Answer { Yes, No, Never }

    private CallWatch watch = new();

    public CallWatch.Offer? Offer { get; private set; }
    /// <summary>There is something to ask, or nothing any more.</summary>
    public event Action? Changed;

    /// <summary>Every few seconds.</summary>
    public void Look(DateTime? now = null)
    {
        bool online = recorder is { IsActive: true, Meeting.Online: true };
        watch.See(listening(), now ?? DateTime.UtcNow, online, recorder.IsActive && !online, Settings.Shared.MeetingsNever.Split('\n').ToHashSet());
        Show();
    }

    /// <summary>The switch in the settings went off.</summary>
    public void Forget()
    {
        watch = new();
        Show();
    }

    private void Show()
    {
        if (Offer == watch.Now) return;
        Offer = watch.Now;
        if (Offer is { } o) AppLog.Info("Opnames", o.Start ? $"{o.App.Name} uses the microphone: recording offered" : $"{o.App.Name} let go of the microphone: stopping offered");
        Changed?.Invoke();
    }

    public void Reply(Answer answer)
    {
        if (Offer is not { } was) return;
        watch.Answered();
        Show();
        if (was.Start && answer == Answer.Yes) recorder.Start(online: true, was.App);
        else if (was.Start && answer == Answer.Never)
        {
            if (!Settings.Shared.MeetingsNever.Split('\n').Contains(was.App.Id)) Settings.Shared.MeetingsNever += was.App.Id + "\n";
        }
        else if (!was.Start && answer == Answer.Yes) recorder.Stop();
    }
}
