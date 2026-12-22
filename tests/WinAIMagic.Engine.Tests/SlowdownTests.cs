using WinAIMagic.Core.Support;
using Xunit;
using Xunit.Abstractions;

namespace WinAIMagic.Engine.Tests;

/// <summary>What slows the model down from outside the app. The situations are described, not made: only the readings themselves are
/// those of this PC.</summary>
public class SlowdownTests(ITestOutputHelper output) : EngineTest
{
    private const ulong GB = 1_000_000_000;
    private static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    /// <summary>A desktop with a card of 16 GB, of which the model has 13.</summary>
    private static readonly PcReading Fine = new() { RamTotal = 64 * GB, RamFree = 20 * GB, CardTotal = 16 * GB, CardUsed = 15 * GB, ModelOnCard = 13 * GB };

    private static DateTime At(double seconds) => Start.AddSeconds(seconds);

    /// <summary>A game takes the card while the model writes: it is named, and the warning goes 10 s after the model is back. The first
    /// 30 s, an idle model, a program that was already there, and an engine that gives memory back on a card with room say nothing.</summary>
    [Fact]
    public void AProgramThatPushesTheModelOutOfTheGPUIsNamed()
    {
        var before = new Dictionary<int, (string, ulong)> { [500] = ("Editor", 900_000_000) };
        var during = new Dictionary<int, (string, ulong)> { [500] = ("Editor", 950_000_000), [32829] = ("OutpostVelia", 6 * GB), [32830] = ("Klein", 50_000_000) };
        var pushed = Fine with { ModelOnCard = 7 * GB, CardUsed = 15_800_000_000 };

        var w = new SlowdownWatch();
        w.Update(At(0), true, false, Fine);
        w.Update(At(10), true, false, Fine with { ModelOnCard = 5 * GB, CardUsed = 15_800_000_000 });
        Assert.Null(w.Now);   // still loading
        for (int s = 32; s <= 40; s += 2) w.Update(At(s), true, false, Fine with { OnCard = s == 32 ? before : null });
        for (int s = 42; s <= 60; s += 2) w.Update(At(s), false, false, pushed);
        Assert.Null(w.Now);   // idle: nobody waits for it
        for (int s = 62; s <= 80; s += 2) w.Update(At(s), true, false, Fine with { ModelOnCard = 9 * GB, CardUsed = 10 * GB });
        Assert.Null(w.Now);   // the engine gave it back itself: the card has room

        w.Update(At(82), true, false, pushed);
        Assert.Null(w.Now);   // not for a moment
        w.Update(At(84), true, false, pushed with { OnCard = during });
        w.Update(At(86), true, false, pushed);
        Assert.Equal(new Slowdown(SlowdownKind.PushedOut, 6, "OutpostVelia"), w.Now);
        Assert.Contains("OutpostVelia", w.Now!.Text);
        w.Update(At(90), true, false, Fine);
        Assert.Equal(SlowdownKind.PushedOut, w.Now?.Kind);   // it may come back: wait
        w.Update(At(98), true, false, Fine);
        Assert.Null(w.Now);
    }

    /// <summary>The battery runs down although the charger is in. Judged over minutes, as reading draws more than writing.</summary>
    [Fact]
    public void AChargerThatCannotKeepUpIsNoticed()
    {
        var w = new SlowdownWatch();
        for (int m = 0; m <= 4; m++)
            w.Update(At(m * 60), true, false, Fine with { Battery = 90 - m, BatteryWatts = m % 2 == 0 ? -25 : 4 });
        Assert.Equal(new Slowdown(SlowdownKind.WeakCharger, 86), w.Now);
        Assert.Contains("86%", w.Now!.Text);
        for (int m = 5; m <= 10; m++) w.Update(At(m * 60), true, false, Fine with { Battery = 86, BatteryWatts = 17 });
        Assert.Null(w.Now);
        Assert.False(SlowdownWatch.Draining([(Start, -30)], At(60)));   // one minute says nothing yet
    }

    [Fact]
    public void TheBatteryIsSaid()
    {
        var w = new SlowdownWatch();
        w.Update(At(0), false, false, Fine with { OnMains = false, Battery = 62, BatteryWatts = -40 });
        Assert.Equal(new Slowdown(SlowdownKind.OnBattery, 62), w.Now);
        Assert.Contains("62%", w.Now!.Text);
        // what Windows then does counts more
        w.Update(At(2), false, false, Fine with { OnMains = false, Battery = 19, SavingPower = true });
        Assert.Equal(SlowdownKind.SavingPower, w.Now?.Kind);
        w.Update(At(4), false, false, Fine with { Battery = 62, BatteryWatts = 30 });
        Assert.Null(w.Now);
    }

    [Fact]
    public void OnlyTheUsersOwnProgramsAreNamed()
    {
        Assert.Equal(32829, SlowdownWatch.PidOf("pid_32829_luid_0x00000000_0x0000C1D2_phys_0"));
        Assert.Null(SlowdownWatch.PidOf("luid_0x00000000_0x0000C1D2_phys_0"));
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Assert.True(SlowdownWatch.IsOwnProgram(@"D:\Games\OutpostVelia\OutpostVelia.exe"));
        Assert.False(SlowdownWatch.IsOwnProgram(Path.Combine(windows, @"System32\dwm.exe")));
        Assert.False(SlowdownWatch.IsOwnProgram(@"C:\Program Files\WindowsApps\MicrosoftWindows.Client.WebExperience_1.0_x64__cw5n1h2txyewy\Widgets.exe"));
        Assert.False(SlowdownWatch.IsOwnProgram(""));
    }

    /// <summary>Little RAM left is no trouble in itself (a model that fills it is meant to), nor is reading from the disk: together, for a
    /// while, during an answer, they are.</summary>
    [Fact]
    public void APcThatPagesWhileTheModelWritesIsNoticed()
    {
        var full = Fine with { RamFree = 400_000_000 };
        var paging = full with { Paged = 60_000_000, Largest = ["Browser", "Editor"] };
        var w = new SlowdownWatch();
        for (int s = 0; s <= 20; s += 2) w.Update(At(s), true, false, full);
        for (int s = 22; s <= 40; s += 2) w.Update(At(s), true, false, Fine with { Paged = 900_000_000 });
        for (int s = 42; s <= 60; s += 2) w.Update(At(s), false, false, paging);
        Assert.Null(w.Now);
        for (int s = 62; s <= 70; s += 2) w.Update(At(s), true, false, paging);
        Assert.Null(w.Now);
        w.Update(At(72), true, false, paging);
        Assert.Equal(new Slowdown(SlowdownKind.ShortOfMemory, 0.4, "Browser, Editor"), w.Now);
    }

    /// <summary>A processor that may not run at full speed only matters to a model that partly runs on it.</summary>
    [Fact]
    public void AHeldBackProcessorCountsForAModelThatRunsOnIt()
    {
        var plan = Fine with { PlanLimit = 80 };
        var w = new SlowdownWatch();
        w.Update(At(0), true, false, plan);
        Assert.Null(w.Now);
        w.Update(At(2), true, true, plan);
        Assert.Equal(new Slowdown(SlowdownKind.PowerPlan, 80), w.Now);

        var hot = Fine with { ProcessorLimit = 54.6 };
        w = new SlowdownWatch();
        for (int s = 0; s <= 28; s += 2) w.Update(At(s), true, true, hot);
        Assert.Null(w.Now);
        w.Update(At(30), true, true, hot);
        Assert.Equal(new Slowdown(SlowdownKind.ProcessorHeldBack, 55), w.Now);
    }

    [Fact]
    public void TheEnginesOwnProcessesAreOneFamily() =>
        Assert.Equal([10, 11, 12], SlowdownReader.Family([new(12, 11, "c"), new(11, 10, "b"), new(20, 1, "x"), new(10, 1, "a")], 10).Order());

    /// <summary>The readings work on this PC, whatever it is, and a look is cheap enough for every two seconds.</summary>
    [Fact]
    public void ThisPcCanBeRead()
    {
        using var r = new SlowdownReader();
        r.Read(Environment.ProcessId, 16 * GB, 0);
        Thread.Sleep(300);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var pc = r.Read(Environment.ProcessId, 16 * GB, 0);
        output.WriteLine($"LOOK {clock.Elapsed.TotalMilliseconds:F1} ms: {pc}");
        Assert.InRange(pc.RamFree, 1UL, pc.RamTotal);
        Assert.InRange(pc.PlanLimit, 1, 100);
        Assert.InRange(pc.ProcessorLimit, 1, 100);
        Assert.True(pc.Battery is null or >= 0 and <= 100);
        Assert.True(pc.OnMains || pc.Battery != null);
    }
}
