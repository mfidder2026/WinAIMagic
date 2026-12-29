// Made after an idea of Kleoth (https://github.com/ofcRS/kleoth), Apache License 2.0: the sound of the meeting app as a second track, and asking
// the system which programs use the microphone. Its code is for the Mac; this is written for Windows.
using System.Diagnostics;
using System.Runtime.InteropServices;
using WinAIMagic.Core.Support;
using WinAIMagic.Studio.Meetings;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App;

/// <summary>Which programs run, and which of them use sound now: only that, no window titles and no sound. Reading it takes some milliseconds, so it
/// happens away from the screen, and an answer of a moment ago is good enough.</summary>
internal static class AppSounds
{
    /// <param name="Loud">The programs of which something can be heard now.</param>
    internal sealed record State(IReadOnlyDictionary<int, RunningProgram> Running, IReadOnlyList<SoundProgram> Sound, IReadOnlySet<int> Loud, long At);

    private static readonly object Gate = new();
    private static State last = new(new Dictionary<int, RunningProgram>(), [], new HashSet<int>(), long.MinValue / 2);
    private static Task? reading;

    /// <summary>Tests of the screen: the app that calls (<c>--call=Teams</c>); nothing real is looked at.</summary>
    public static Func<IReadOnlyList<CallApp>>? StandIn { get; set; }

    public static State Now()
    {
        Task mine;
        long old;
        lock (Gate)
        {
            old = Environment.TickCount64 - last.At;
            if (old < 1_500) return last;
            mine = reading ??= Task.Run(() =>
            {
                State? s = null;
                try { s = Read(); }
                catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException) { AppLog.Error("Opnames", $"the list of sound could not be read: 0x{e.HResult:X8}"); }
                finally { lock (Gate) { last = s ?? last with { At = Environment.TickCount64 }; reading = null; } }
            });
        }
        // the first time, or after a long while: wait for it a moment
        if (old > 10_000) mine.Wait(400);
        lock (Gate) return last;
    }

    public static IReadOnlyList<CallApp> Listening() => StandIn?.Invoke() ?? Now() switch { var s => CallApp.Listening(s.Sound, s.Running) };
    public static IReadOnlyList<CallApp> Open() => StandIn?.Invoke() ?? CallApp.Open(Now().Running);

    /// <summary>Whether a program is this app, or one it started.</summary>
    internal static bool IsOwn(int pid, IReadOnlyDictionary<int, RunningProgram> running)
    {
        for (int i = 0; i < 16; i++)
        {
            if (pid == Environment.ProcessId) return true;
            if (!running.TryGetValue(pid, out var p)) return false;
            pid = p.Parent;
        }
        return false;
    }

    private static State Read()
    {
        var running = Programs();
        var sound = new List<SoundProgram>();
        var loud = new HashSet<int>();
        var all = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        for (int flow = 0; flow < 2; flow++)     // 0: what plays, 1: what listens
        {
            if (all.EnumAudioEndpoints(flow, 1, out var devices) != 0 || devices.GetCount(out int count) != 0) continue;
            for (int d = 0; d < count; d++)
            {
                var id = typeof(IAudioSessionManager2).GUID;
                if (devices.Item(d, out var device) != 0 || device.Activate(ref id, 23, IntPtr.Zero, out var made) != 0
                    || ((IAudioSessionManager2)made).GetSessionEnumerator(out var sessions) != 0 || sessions.GetCount(out int n) != 0) continue;
                for (int i = 0; i < n; i++)
                {
                    if (sessions.GetSession(i, out var session) != 0 || session.GetState(out int state) != 0 || state != 1) continue;
                    if (session.GetProcessId(out int pid) < 0 || pid == 0 || IsOwn(pid, running)) continue;
                    sound.Add(new(pid, flow == 1, flow == 0));
                    if (flow == 0 && session is IAudioMeterInformation meter && meter.GetPeakValue(out float peak) == 0 && peak > 0.001f) loud.Add(pid);
                }
            }
        }
        return new(running, sound, loud, Environment.TickCount64);
    }

    private static Dictionary<int, RunningProgram> Programs()
    {
        var o = new Dictionary<int, RunningProgram>();
        var shot = CreateToolhelp32Snapshot(2, 0);
        if (shot == new IntPtr(-1)) return o;
        try
        {
            var e = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() };
            for (bool more = Process32FirstW(shot, ref e); more; more = Process32NextW(shot, ref e))
                o[e.Id] = new(Path.GetFileNameWithoutExtension(e.File).ToLowerInvariant(), e.Parent);
        }
        finally { CloseHandle(shot); }
        return o;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public int Size, Usage, Id;
        public IntPtr Heap;
        public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr CreateToolhelp32Snapshot(int flags, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(IntPtr shot, ref ProcessEntry e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(IntPtr shot, ref ProcessEntry e);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int i, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, IntPtr options, [MarshalAs(UnmanagedType.IUnknown)] out object made);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int i, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        void GetDisplayName(); void SetDisplayName(); void GetIconPath(); void SetIconPath(); void GetGroupingParam(); void SetGroupingParam();
        void RegisterAudioSessionNotification(); void UnregisterAudioSessionNotification(); void GetSessionIdentifier(); void GetSessionInstanceIdentifier();
        [PreserveSig] int GetProcessId(out int pid);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float peak); }
}

/// <summary>The sound other apps play, of one app when it is open, else of all but WinAIMagic. It is heard as always: Windows hands over a copy
/// (process loopback, on every Windows 11). Used once: a new start is a new one.</summary>
internal sealed class AppSoundInput(CallApp? app) : IMeetingInput
{
    private readonly ManualResetEvent stop = new(false);
    private volatile bool stopped;
    private int root;
    /// <summary>The chosen app is not open, so everything is taken meanwhile.</summary>
    private volatile bool everything;

    public bool Slow => true;
    public string Name => everything || app == null ? L("alle apps") : app.Name;

    /// <summary>The first program of the app: the one that makes sound, or else any.</summary>
    private static int RootOf(CallApp app, AppSounds.State s)
    {
        foreach (var p in s.Sound) if (CallApp.Of(p.Pid, s.Running) is { } its && its.App == app) return its.Root;
        foreach (var (pid, p) in s.Running) if (p.Exe == app.Id && CallApp.Of(pid, s.Running) is { } its) return its.Root;
        return 0;
    }

    public bool Playing
    {
        get
        {
            var s = AppSounds.Now();
            return s.Loud.Any(p => app == null || everything || CallApp.Of(p, s.Running)?.App == app);
        }
    }

    /// <summary>The app closed, or the one that was wanted is there now.</summary>
    public bool Lost
    {
        get
        {
            if (stopped) return true;
            if (app == null) return false;
            var s = AppSounds.Now();
            return everything ? RootOf(app, s) != 0 : !(s.Running.TryGetValue(root, out var p) && p.Exe == app.Id) || RootOf(app, s) != root;
        }
    }

    public void Start(MeetingSound onSound)
    {
        root = app == null ? 0 : RootOf(app, AppSounds.Now());
        everything = root == 0;
        var begun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() => Work(onSound, begun)) { IsBackground = true, Name = "app-sound", Priority = ThreadPriority.AboveNormal }.Start();
        begun.Task.GetAwaiter().GetResult();
    }

    public void Stop()
    {
        stopped = true;
        stop.Set();
    }

    private static void Check(int hr, string step)
    {
        if (hr < 0) throw new MeetingException(L($"Windows gaf het geluid van andere apps niet ({step}, fout 0x{hr:X8})."));
    }

    private void Work(MeetingSound onSound, TaskCompletionSource begun)
    {
        IAudioClient? client = null;
        try
        {
            client = Activate(everything ? Environment.ProcessId : root, exclude: everything);
            const int rate = MeetingAudio.Rate;
            var format = new WaveFormat { Tag = 1, Channels = 2, Rate = rate, BytesPerSecond = rate * 4, BlockAlign = 4, Bits = 16 };
            // shared, loopback, an event for each piece, and Windows converts to this format
            Check(client.Initialize(0, 0x20000 | 0x40000 | unchecked((int)0x80000000) | 0x08000000, 2_000_000, 0, ref format, IntPtr.Zero), "format");
            using var ready = new AutoResetEvent(false);
            Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()), "event");
            var id = typeof(IAudioCaptureClient).GUID;
            Check(client.GetService(ref id, out var made), "service");
            var sound = (IAudioCaptureClient)made;
            Check(client.Start(), "start");
            begun.SetResult();
            WaitHandle[] both = [stop, ready];
            while (!stopped)
            {
                WaitHandle.WaitAny(both, 500);
                while (!stopped && sound.GetNextPacketSize(out int waiting) is var hr)
                {
                    if (hr < 0) { stopped = true; break; }       // (it is seen as lost, and started again)
                    if (waiting == 0) break;
                    if (sound.GetBuffer(out var data, out int frames, out int flags, out _, out long at) < 0) { stopped = true; break; }
                    var piece = new short[frames];
                    if ((flags & 2) == 0) Mono(data, piece);
                    sound.ReleaseBuffer(frames);
                    // the stamp is of the clock that goes on while the PC sleeps
                    double age = (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency - at / 1e7;
                    if (!stopped && frames > 0) onSound(piece, (flags & 4) == 0 && at > 0 && age is >= 0 and < 5 ? MeetingClock.Awake() - age : null);
                }
            }
            client.Stop();
        }
        catch (Exception e)
        {
            stopped = true;
            if (!begun.TrySetException(e)) AppLog.Error("Opnames", $"the sound of other apps stopped: {e.Message}");
        }
        finally { if (client != null) Marshal.ReleaseComObject(client); }
    }

    private static void Mono(IntPtr data, short[] into)
    {
        var two = new short[into.Length * 2];
        Marshal.Copy(data, two, 0, two.Length);
        for (int i = 0; i < into.Length; i++) into[i] = (short)((two[2 * i] + two[2 * i + 1]) / 2);
    }

    private static IAudioClient Activate(int pid, bool exclude)
    {
        // AUDIOCLIENT_ACTIVATION_PARAMS: process loopback, of this program and what it started, or of all but those; in a PROPVARIANT with a blob
        IntPtr want = Marshal.AllocHGlobal(12), box = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.Copy(new[] { 1, pid, exclude ? 1 : 0 }, 0, want, 3);
            Marshal.Copy(new byte[24], 0, box, 24);
            Marshal.WriteInt16(box, 65);
            Marshal.WriteInt32(box, 8, 12);
            Marshal.WriteIntPtr(box, 16, want);
            var done = new Done();
            var id = typeof(IAudioClient).GUID;
            Check(ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref id, box, done, out var asked), "app");
            if (!done.Ready.WaitOne(10_000)) throw new MeetingException(L("Windows gaf het geluid van andere apps niet: er kwam geen antwoord."));
            Check(asked.GetActivateResult(out int result, out var made), "app");
            Check(result, "app");
            return (IAudioClient)made;
        }
        finally { Marshal.FreeHGlobal(want); Marshal.FreeHGlobal(box); }
    }

    /// <summary>Windows calls this on a thread of its own.</summary>
    [ComVisible(true)]
    private sealed class Done : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEvent Ready = new(false);
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation) => Ready.Set();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSecond; public short BlockAlign, Bits, Extra; }

    [DllImport("Mmdevapi.dll", CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(string device, ref Guid id, IntPtr want, IActivateAudioInterfaceCompletionHandler done, out IActivateAudioInterfaceAsyncOperation operation);

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface IAgileObject;

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler { void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation); }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation { [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object made); }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shared, int flags, long buffer, long period, ref WaveFormat format, IntPtr session);
        void GetBufferSize(); void GetStreamLatency(); void GetCurrentPadding(); void IsFormatSupported(); void GetMixFormat(); void GetDevicePeriod();
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        void Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long place, out long at);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }
}
