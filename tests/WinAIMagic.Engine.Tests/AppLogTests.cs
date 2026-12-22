using System.IO.Compression;
using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Engine.Tests;

/// <summary>The app's own log: how a line looks, that it never grows without end, and what the Logboek page shows and saves.</summary>
public class AppLogTests : EngineTest
{
    private string Log(string name, string text = "")
    {
        var file = Path.Combine(Root, name);
        if (text.Length > 0) File.WriteAllText(file, text);
        return file;
    }

    [Fact]
    public void AnErrorIsWrittenWithTimeAreaAndIndentedLines()
    {
        var log = Log("app.log");
        AppLog.Write("FOUT", "Gesprek", "first\r\nsecond", log);
        var text = File.ReadAllText(log);
        Assert.Contains("[FOUT] Gesprek: first\n    second\n", text);
        Assert.StartsWith("20", text);
    }

    [Fact]
    public void ALongLogKeepsItsNewestHalfFromAWholeLine()
    {
        var log = Log("app.log");
        var line = new string('x', 999);
        int last = AppLog.MaxBytes / 1000 + 50;
        for (int i = 0; i <= last; i++) AppLog.Write("info", "t", $"{i} {line}", log);
        var text = File.ReadAllText(log);
        Assert.InRange(new FileInfo(log).Length, AppLog.MaxBytes / 2, AppLog.MaxBytes);
        Assert.StartsWith("20", text);
        Assert.Contains($"t: {last} ", text);
        Assert.DoesNotContain("t: 1 ", text);
    }

    [Fact]
    public void TheAppLogComesFirstThenTheNewest()
    {
        foreach (var (name, age) in new[] { ("engine.log", 100), ("image.log", 10), ("app.log", 1000), ("notes.txt", 0) })
            File.SetLastWriteTimeUtc(Log(name, "x\n"), DateTime.UtcNow.AddSeconds(-age));
        Assert.Equal(["app.log", "image.log", "engine.log"], AppLog.Files(Root).Select(Path.GetFileName));
    }

    [Fact]
    public void TheTailStartsOnAWholeLine()
    {
        var log = Log("engine.log", "aaaa\nbbbb\ncccc\n");
        Assert.Equal("cccc\n", AppLog.Tail(log, 7));
        Assert.Equal("aaaa\nbbbb\ncccc\n", AppLog.Tail(log));
    }

    [Fact]
    public void ANewStartKeepsTheLogOfTheRunBefore()
    {
        var log = Log("engine.log", "crash\n");
        AppLog.KeepPrevious(log);
        Assert.False(File.Exists(log));
        Assert.Equal("crash\n", File.ReadAllText(Log("engine.previous.log")));
    }

    /// <summary>Also a log that an engine is writing to at that moment, and what has no file of its own.</summary>
    [Fact]
    public void AllLogsGoIntoOneZip()
    {
        Log("app.log", "2026 [info] Start: x\n");
        Log("notes.txt", "not a log");
        using var writing = new FileStream(Log("engine.log", "listening\n"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var zip = Path.Combine(Root, "logs.zip");
        Assert.Null(AppLog.SaveAll(zip, [("about.txt", "WinAIMagic 1.0"), ("connector-a/b.log", "hello")], Root));
        using (var z = ZipFile.OpenRead(zip))
        {
            Assert.Equal(["about.txt", "app.log", "connector-a-b.log", "engine.log"], z.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
            using var r = new StreamReader(z.GetEntry("engine.log")!.Open());
            Assert.Equal("listening\n", r.ReadToEnd());
        }
        Assert.NotNull(AppLog.SaveAll(Path.Combine(Root, "no such folder", "logs.zip"), [], Root));
    }
}
