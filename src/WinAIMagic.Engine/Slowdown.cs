using System.Runtime.InteropServices;
using Windows.System.Power;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Engine;

public enum SlowdownKind { PushedOut, ShortOfMemory, WeakCharger, SavingPower, OnBattery, PowerPlan, ProcessorHeldBack }

/// <summary>What slows the model down from outside the app. Amount: GB or percent, whichever the kind speaks of; By: the programs to name.</summary>
public sealed record Slowdown(SlowdownKind Kind, double Amount = 0, string By = "")
{
    public string Text => Kind switch
    {
        SlowdownKind.PushedOut when By.Length > 0 =>
            L($"Een ander programma gebruikt de videokaart ({By}): ongeveer {Amount:0} GB van het model staat daardoor niet meer in het VRAM, en het schrijft veel trager. Sluit dat programma. Blijft het model daarna traag, start de engine dan opnieuw."),
        SlowdownKind.PushedOut =>
            L($"Een ander programma gebruikt de videokaart: ongeveer {Amount:0} GB van het model staat daardoor niet meer in het VRAM, en het schrijft veel trager. Sluit programma's die de videokaart gebruiken, zoals spellen. Blijft het model daarna traag, start de engine dan opnieuw."),
        SlowdownKind.ShortOfMemory when By.Length > 0 =>
            L($"Het werkgeheugen is bijna vol (nog {Amount:0.0} GB vrij): Windows wisselt geheugen uit met de schijf, en het model schrijft daardoor trager. Sluit programma's die veel geheugen gebruiken, zoals {By}."),
        SlowdownKind.ShortOfMemory =>
            L($"Het werkgeheugen is bijna vol (nog {Amount:0.0} GB vrij): Windows wisselt geheugen uit met de schijf, en het model schrijft daardoor trager. Sluit programma's die veel geheugen gebruiken."),
        SlowdownKind.WeakCharger =>
            L($"De lader levert minder dan de pc met het model gebruikt: de accu loopt toch leeg ({Amount:0}%). Als hij bijna leeg is, wordt het model veel trager. Gebruik een sterkere lader, zoals die bij je pc hoorde."),
        SlowdownKind.SavingPower =>
            L("Energiebesparing staat aan: Windows houdt de pc dan zuinig, en het model schrijft trager. Je zet het uit in de Windows-instellingen, bij Systeem → Energie."),
        SlowdownKind.OnBattery =>
            L($"Je pc werkt op de accu ({Amount:0}%). De processor en de videokaart krijgen dan meestal minder stroom, en het model schrijft trager. Sluit voor een lange taak de lader aan."),
        SlowdownKind.PowerPlan =>
            L($"Het energiebeheerschema van Windows laat de processor niet boven {Amount:0}% komen. Een deel van dit model rekent op de processor en schrijft daardoor trager. Je vindt het in het Configuratiescherm: Energiebeheer, de geavanceerde instellingen, Maximale processorstatus."),
        _ =>
            L($"De processor wordt afgeremd tot {Amount:0}% van zijn snelheid, meestal door warmte of te weinig stroom. Een deel van dit model rekent op de processor en schrijft daardoor trager. Maak de ventilatie vrij en controleer de lader."),
    };
}

/// <summary>One look at the PC. Without a battery `Battery` is null; the bytes on the card are its own memory (VRAM).</summary>
public sealed record PcReading
{
    public bool OnMains { get; init; } = true;
    public int? Battery { get; init; }
    /// <summary>Into the battery; negative while it runs down.</summary>
    public double BatteryWatts { get; init; }
    public bool SavingPower { get; init; }
    /// <summary>How far the power plan lets the processor go, and how far its firmware does at this moment (percent).</summary>
    public int PlanLimit { get; init; } = 100;
    public double ProcessorLimit { get; init; } = 100;
    public ulong RamTotal { get; init; }
    public ulong RamFree { get; init; }
    /// <summary>Bytes per second between the RAM and the disk for want of room.</summary>
    public double Paged { get; init; }
    public ulong CardTotal { get; init; }
    public ulong CardUsed { get; init; }
    public ulong ModelOnCard { get; init; }
    /// <summary>What other programs of the user's have on the card, by process. Null: not looked at this time.</summary>
    public IReadOnlyDictionary<int, (string Name, ulong Bytes)>? OnCard { get; init; }
    /// <summary>The programs with the most memory; only looked at when it runs out.</summary>
    public IReadOnlyList<string> Largest { get; init; } = [];
}

/// <summary>Follows the card's memory, the RAM, the battery and the processor while a model runs, and says what slows it down. No
/// hardware calls: the tests describe any PC.</summary>
public sealed class SlowdownWatch
{
    /// <summary>A model that has just started: its memory comes in over the first seconds.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(30);
    /// <summary>The model lost this much of the card's memory, on a card that is this full: another program took it. On a card with
    /// room the engine gave it back itself.</summary>
    public const ulong Lost = 1_500_000_000;
    public const double Full = 0.92;
    /// <summary>A program that took at least this much since is worth naming.</summary>
    private const ulong Took = 300_000_000;
    /// <summary>The charger is judged over this long: the PC draws more while the model reads than while it writes.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    /// <summary>Less than this between RAM and disk is the ordinary traffic of a PC.</summary>
    private const double Paging = 5_000_000;

    /// <summary>A condition that must last before it counts, and be gone for a while before it no longer does.</summary>
    private sealed class Lasting(double hold, double release)
    {
        private DateTime? first, last;
        public bool Begun => first != null;

        public bool Is(DateTime now, bool on)
        {
            if (on) (first, last) = (first ?? now, now);
            else if (last is { } l && (now - l).TotalSeconds >= release) (first, last) = (null, null);
            return first is { } f && ((last ?? f) - f).TotalSeconds >= hold;
        }
    }

    private readonly Lasting pushed = new(3, 10), memory = new(10, 20), heldBack = new(30, 30);
    private readonly List<(DateTime T, double Watts)> drain = [];
    private DateTime? since;
    private ulong most, lost;
    private Dictionary<int, ulong> before = [];
    private string by = "", largest = "";
    private double free, limit;

    public Slowdown? Now { get; private set; }

    /// <summary>One look. `busy`: the model reads or writes; an idle one is not slowed down. `usesProcessor`: a part of it runs there.</summary>
    public void Update(DateTime now, bool busy, bool usesProcessor, PcReading pc)
    {
        since ??= now;
        if (now - since < Settle) most = pc.ModelOnCard;
        else most = Math.Max(most, pc.ModelOnCard);

        bool gap = busy && now - since >= Settle && pc.CardTotal > 0 && most >= pc.ModelOnCard + Lost && pc.CardUsed >= pc.CardTotal * Full;
        bool isPushed = pushed.Is(now, gap);
        if (gap) lost = most - pc.ModelOnCard;
        if (pc.OnCard is { } programs)
        {
            if (!pushed.Begun) before = programs.ToDictionary(p => p.Key, p => p.Value.Bytes);
            else
                by = Names(programs.Select(p => (p.Value.Name, Bytes: p.Value.Bytes - Math.Min(p.Value.Bytes, before.GetValueOrDefault(p.Key))))
                    .Where(p => p.Bytes >= Took).OrderByDescending(p => p.Bytes).Select(p => p.Name));
        }

        ulong low = Math.Min(1_000_000_000, pc.RamTotal / 25);
        bool isShort = memory.Is(now, busy && pc.RamFree < low && pc.Paged >= Paging);
        if (pc.RamFree < low) (free, largest) = (pc.RamFree / 1e9, Names(pc.Largest));

        if (pc.Battery != null && pc.OnMains) drain.Add((now, pc.BatteryWatts));
        else drain.Clear();
        drain.RemoveAll(d => now - d.T > Window);

        bool held = heldBack.Is(now, busy && usesProcessor && pc.ProcessorLimit < 90);
        if (pc.ProcessorLimit < 90) limit = pc.ProcessorLimit;

        Now = isPushed ? new(SlowdownKind.PushedOut, Math.Round(lost / 1e9), by)
            : isShort ? new(SlowdownKind.ShortOfMemory, free, largest)
            : Draining(drain, now) ? new(SlowdownKind.WeakCharger, pc.Battery ?? 0)
            : pc.SavingPower ? new(SlowdownKind.SavingPower)
            : pc.Battery is { } percent && !pc.OnMains ? new(SlowdownKind.OnBattery, percent)
            : usesProcessor && pc.PlanLimit is > 0 and < 100 ? new(SlowdownKind.PowerPlan, pc.PlanLimit)
            : held ? new(SlowdownKind.ProcessorHeldBack, Math.Round(limit))
            : null;
    }

    private static string Names(IEnumerable<string> names) => string.Join(", ", names.Distinct().Take(2));

    /// <summary>On the charger, and yet the battery ran down over the last minutes (on average more than 1 W out of it).</summary>
    internal static bool Draining(IReadOnlyList<(DateTime T, double Watts)> samples, DateTime now) =>
        samples.Count > 0 && now - samples[0].T >= Window * 0.8 && samples.Average(s => s.Watts) < -1;

    /// <summary>A program of the user's, not a part of Windows (by where it runs from): the only ones worth naming.</summary>
    public static bool IsOwnProgram(string path) =>
        path.Length > 0 && !path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\", StringComparison.OrdinalIgnoreCase)
        && !path.Contains(@"\WindowsApps\MicrosoftWindows.", StringComparison.OrdinalIgnoreCase);

    /// <summary>pid_1234_luid_0x00000000_0x0000C1D2_phys_0.</summary>
    internal static int? PidOf(string instance)
    {
        int end = instance.IndexOf("_luid_", StringComparison.Ordinal);
        return instance.StartsWith("pid_", StringComparison.Ordinal) && end > 4 && int.TryParse(instance.AsSpan(4, end - 4), out int pid) ? pid : null;
    }
}

/// <summary>Reads what SlowdownWatch needs, for every make of PC and card: Windows' own counters and power calls. The model's memory on
/// the card is that of the engine's process and what it started.</summary>
public sealed class SlowdownReader : IDisposable
{
    private readonly IntPtr query, onCard, cardUsed, paged, written, limit;
    private DateTime lastPrograms = DateTime.MinValue;
    private HashSet<int> family = [];

    public SlowdownReader()
    {
        if (PdhCounters.PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) { query = IntPtr.Zero; return; }
        PdhCounters.PdhAddEnglishCounterW(query, @"\GPU Process Memory(*)\Dedicated Usage", IntPtr.Zero, out onCard);
        PdhCounters.PdhAddEnglishCounterW(query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out cardUsed);
        PdhCounters.PdhAddEnglishCounterW(query, @"\Memory\Pages Input/sec", IntPtr.Zero, out paged);
        PdhCounters.PdhAddEnglishCounterW(query, @"\Memory\Pages Output/sec", IntPtr.Zero, out written);
        PdhCounters.PdhAddEnglishCounterW(query, @"\Processor Information(_Total)\% Performance Limit", IntPtr.Zero, out limit);
        PdhCounters.PdhCollectQueryData(query);
    }

    /// <param name="engine">The process of the engine, or null when there is none.</param>
    /// <param name="cardTotal">The card's own memory; 0: no card, or one that shares the RAM.</param>
    public PcReading Read(int? engine, ulong cardTotal, long adapterLuid)
    {
        var o = Power(new PcReading());
        var (total, available) = SystemInfo.RamNow();
        o = o with { RamTotal = total, RamFree = available };
        if (total > 0 && available < 1_000_000_000) o = o with { Largest = Largest() };
        if (query == IntPtr.Zero || PdhCounters.PdhCollectQueryData(query) != 0) return o;
        o = o with
        {
            Paged = (One(paged) + One(written)) * Environment.SystemPageSize,
            ProcessorLimit = One(limit) is > 0 and var l ? l : 100,
        };
        if (cardTotal == 0 || engine is not { } pid) return o;

        var byProcess = new Dictionary<int, ulong>();
        foreach (var (name, value) in PdhCounters.Values(onCard))
            if (SlowdownWatch.PidOf(name) is { } p && PdhCounters.OnAdapter(name, adapterLuid)) byProcess[p] = byProcess.GetValueOrDefault(p) + (ulong)value;
        // whose they are takes a walk over all processes: not at every look
        IReadOnlyDictionary<int, (string, ulong)>? programs = null;
        if (!family.Contains(pid) || (DateTime.UtcNow - lastPrograms).TotalSeconds >= 5)
        {
            lastPrograms = DateTime.UtcNow;
            var all = EngineOrphans.Snapshot();
            family = Family(all, pid);
            var ours = Family(all, Environment.ProcessId);
            programs = all.Where(e => byProcess.ContainsKey(e.Pid) && !ours.Contains(e.Pid) && !family.Contains(e.Pid) && SlowdownWatch.IsOwnProgram(e.Path))
                .ToDictionary(e => e.Pid, e => (Path.GetFileNameWithoutExtension(e.Path), byProcess[e.Pid]));
        }
        return o with
        {
            CardTotal = cardTotal, CardUsed = PdhCounters.VramUsed(PdhCounters.Values(cardUsed), adapterLuid), OnCard = programs,
            ModelOnCard = family.Aggregate(0UL, (sum, p) => sum + byProcess.GetValueOrDefault(p)),
        };
    }

    private static double One(IntPtr counter) => PdhCounters.Values(counter) is [var v, ..] ? v.Value : 0;

    /// <summary>A process and all it started.</summary>
    internal static HashSet<int> Family(IReadOnlyList<EngineOrphans.Entry> all, int root)
    {
        var o = new HashSet<int> { root };
        for (int size = 0; size != o.Count;)
        {
            size = o.Count;
            foreach (var e in all) if (o.Contains(e.ParentPid)) o.Add(e.Pid);
        }
        return o;
    }

    /// <summary>The user's programs with the most memory, the app and its engines aside.</summary>
    private static List<string> Largest()
    {
        var all = EngineOrphans.Snapshot();
        var ours = Family(all, Environment.ProcessId);
        var paths = all.Where(e => !ours.Contains(e.Pid) && SlowdownWatch.IsOwnProgram(e.Path)).ToDictionary(e => e.Pid, e => e.Path);
        var o = new Dictionary<string, long>();
        foreach (var p in System.Diagnostics.Process.GetProcesses())
            using (p)
                if (paths.TryGetValue(p.Id, out var path))
                    try { o[Path.GetFileNameWithoutExtension(path)] = o.GetValueOrDefault(Path.GetFileNameWithoutExtension(path)) + p.WorkingSet64; }
                    catch (InvalidOperationException) { }
        return o.Where(p => p.Value >= 1_000_000_000).OrderByDescending(p => p.Value).Select(p => p.Key).Take(2).ToList();
    }

    private static PcReading Power(PcReading o)
    {
        if (GetSystemPowerStatus(out var s) && (s.BatteryFlag & 128) == 0 && s.BatteryFlag != 255 && s.BatteryPercent <= 100)
        {
            o = o with { OnMains = s.OnMains != 0, Battery = s.BatteryPercent };
            if (CallNtPowerInformation(SystemBatteryState, IntPtr.Zero, 0, out var b, (uint)Marshal.SizeOf<SYSTEM_BATTERY_STATE>()) == 0 && b.BatteryPresent != 0 && b.Rate != int.MinValue)
                o = o with { BatteryWatts = b.Rate / 1000.0 };
        }
        try { o = o with { SavingPower = PowerManager.EnergySaverStatus == EnergySaverStatus.On }; }
        catch (COMException) { }
        if (PowerGetActiveScheme(IntPtr.Zero, out var p) == 0)
        {
            var scheme = Marshal.PtrToStructure<Guid>(p);
            LocalFree(p);
            var (processor, maximum) = (ProcessorSettings, MaximumState);
            uint most = 100;
            uint rc = o.OnMains ? PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref processor, ref maximum, out most) : PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref processor, ref maximum, out most);
            if (rc == 0) o = o with { PlanLimit = (int)Math.Min(most, 100) };
        }
        return o;
    }

    public void Dispose()
    {
        if (query != IntPtr.Zero) PdhCounters.PdhCloseQuery(query);
    }

    private const int SystemBatteryState = 5;
    private static readonly Guid ProcessorSettings = new("54533251-82be-4824-96c1-47b60b740d00"), MaximumState = new("bc5038f7-23e0-4960-96da-33abaf5935ec");

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS { public byte OnMains, BatteryFlag, BatteryPercent, SystemStatusFlag; public uint BatteryLifeTime, BatteryFullLifeTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_BATTERY_STATE
    {
        public byte AcOnLine, BatteryPresent, Charging, Discharging, Spare1, Spare2, Spare3, Tag;
        public uint MaxCapacity, RemainingCapacity;
        public int Rate;   // mW, negative while it runs down
        public uint EstimatedTime, DefaultAlert1, DefaultAlert2;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr p);
    [DllImport("powrprof.dll")] private static extern uint CallNtPowerInformation(int level, IntPtr input, uint inputSize, out SYSTEM_BATTERY_STATE output, uint outputSize);
    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);
}
