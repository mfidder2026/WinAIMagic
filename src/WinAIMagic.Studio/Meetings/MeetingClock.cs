using System.Runtime.InteropServices;

namespace WinAIMagic.Studio.Meetings;

/// <summary>The one clock of the two tracks of an online recording: a moment of the PC's own clock has one place in the recording, the same
/// for both tracks. It stands still in a pause.</summary>
/// <param name="now">The PC's clock in seconds; the tests have their own.</param>
public sealed class MeetingClock(Func<double>? now = null)
{
    private readonly object gate = new();
    private double from;
    private double? anchor;

    public Func<double> Now { get; } = now ?? Awake;

    /// <summary>Seconds this PC was awake: this clock stands still while it sleeps, so a night asleep is no night of silence.</summary>
    public static double Awake()
    {
        QueryUnbiasedInterruptTimePrecise(out ulong t);
        return t / 1e7;
    }

    [DllImport("api-ms-win-core-realtime-l1-1-1.dll")] private static extern void QueryUnbiasedInterruptTimePrecise(out ulong time);

    /// <summary>From this moment on the recording goes on at <paramref name="seconds"/>.</summary>
    public void Run(double seconds) { lock (gate) { from = seconds; anchor = Now(); } }
    public void Stop() { lock (gate) anchor = null; }

    /// <summary>Where in the recording a moment is; null while it stands still.</summary>
    public double? Place(double moment) { lock (gate) return anchor is { } a ? Math.Max(from + moment - a, 0) : null; }

    /// <summary>When sound of this length began. A stamp that cannot be right (a driver without a clock) is read as "it just came".</summary>
    public double Moment(double stamp, double seconds)
    {
        double at = Now();
        return stamp > at - 10 && stamp < at + 1 ? stamp : at - seconds;
    }

    // MARK: - keeping a track on the clock

    /// <summary>Later than this is missing sound, and becomes silence. Less is the unrest of time stamps, or a device whose clock runs a little
    /// faster or slower than the PC's.</summary>
    internal const double Hole = 0.08, Unrest = 0.005;

    /// <summary>How many samples a piece of <paramref name="count"/> should become longer (or shorter), when the track is
    /// <paramref name="behind"/> so many samples: at most one in two hundred, which nobody hears.</summary>
    internal static int Correction(double behind, int count)
    {
        if (Math.Abs(behind) <= Unrest * MeetingAudio.Rate) return 0;
        int most = count / 200;
        return (int)Math.Clamp(behind, -most, most);
    }

    /// <summary>The same sound in a few samples more or less.</summary>
    internal static short[] Stretch(short[] sound, int extra)
    {
        int n = sound.Length + extra;
        if (extra == 0 || sound.Length < 2 || n < 2) return sound;
        var o = new short[n];
        double step = (double)(sound.Length - 1) / (n - 1);
        for (int i = 0; i < n; i++)
        {
            double at = i * step;
            int k = Math.Min((int)at, sound.Length - 2);
            o[i] = (short)Math.Round(sound[k] + (at - k) * (sound[k + 1] - sound[k]));
        }
        return o;
    }
}

/// <summary>When each piece of a device began that gives no times with its sound (Windows' wave input): from when it came. A piece comes late
/// when the PC is busy, never early; so a late one is no missing sound, and the earliest ones say where the device really is.</summary>
internal sealed class SteadyMoments
{
    /// <summary>The wave input holds eight pieces of a tenth of a second: only after a longer wait can sound have fallen away.</summary>
    private const double Lost = 0.8;
    private readonly object gate = new();
    private double? next;

    public void Reset() { lock (gate) next = null; }

    /// <param name="came">When it came, less its length.</param>
    public double Next(double came, double length)
    {
        lock (gate)
        {
            // a little towards the clock at every piece: a device that runs slow comes later and later
            double at = next is not { } n || came < n || came - n > Lost ? came : n + (came - n) * 0.02;
            next = at + length;
            return at;
        }
    }
}
