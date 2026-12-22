using Xunit;

namespace WinAIMagic.Engine.Tests;

/// <summary>The Logboek page and the failure texts: a crash in words, a line with its kind, a log followed while it grows.</summary>
public class EngineLogTests : EngineTest
{
    [Fact]
    public void AWindowsCrashCodeIsSaidInWords()
    {
        var dll = EngineFailure.Stopped(unchecked((int)0xC0000135), [@"$ engine.exe --model C:\models\q.gguf --port 8080"]);
        Assert.Equal("De engine kon een onderdeel (een DLL) niet vinden (code 0xC0000135).", dll);

        // the engine's own code: the last error it wrote, not the command and not what came after
        Assert.Equal("De engine stopte onverwacht (code 3): error: unknown model architecture: 'qwen9'",
            EngineFailure.Stopped(3, ["$ engine.exe --model q.gguf", "load_tensors: loading", "error: unknown model architecture: 'qwen9'", "main: exiting"]));
        Assert.Equal("De engine stopte onverwacht (code 1): main: exiting", EngineFailure.Stopped(1, ["$ engine.exe", "main: exiting"]));
        Assert.Equal("0xC0000409", EngineFailure.CodeText(unchecked((int)0xC0000409)));
    }

    [Fact]
    public void ALogLineHasAKind()
    {
        Assert.Equal(LogKind.Command, LogLine.Kind("$ engine.exe --model q.gguf"));
        Assert.Equal(LogKind.Error, LogLine.Kind("llama_model_load: error loading model: unknown model architecture"));
        Assert.Equal(LogKind.Error, LogLine.Kind("2026-12-09T10:00:00 System.InvalidOperationException: Qwen4 startte niet."));
        Assert.Equal(LogKind.Error, LogLine.Kind("ggml_vulkan: Device memory allocation of size 4294967296 failed."));
        Assert.Equal(LogKind.Warning, LogLine.Kind("warning: no usable GPU found, --gpu-layers option will be ignored"));
        Assert.Equal(LogKind.Warning, LogLine.Kind("VRAM LOW: 0.4 GB free"));
        Assert.Equal(LogKind.Warning, LogLine.Kind("warning: failed to mlock 1234567-byte buffer: The paging file is too small"));
        Assert.Equal(LogKind.App, LogLine.Kind("WinAIMagic: afsluiten, engine niet klaar (Starting): niets bewaard"));
        Assert.Equal(LogKind.Detail, LogLine.Kind("   at WinAIMagic.App.AppState.StartEngineTask()"));
        Assert.Equal(LogKind.Info, LogLine.Kind("load_tensors: offloaded 10/41 layers to GPU"));
        // the word "low" in an ordinary line is no warning
        Assert.Equal(LogKind.Info, LogLine.Kind("sampler: temp 0.6, low priority off"));
    }

    /// <summary>app.log says itself what a line is: an [info] that holds the word "error" is none.</summary>
    [Fact]
    public void ALineOfTheAppsLogSaysItselfWhatItIs()
    {
        Assert.Equal(LogKind.Error, LogLine.KindOfApp("2026-12-22T10:00:00+01:00 [FOUT] Gesprek: het model antwoordt niet"));
        Assert.Equal(LogKind.App, LogLine.KindOfApp("2026-12-22T10:00:00+01:00 [info] Studio: error.txt niet gelezen"));
        Assert.Equal(LogKind.Detail, LogLine.KindOfApp("    failed to load model"));
    }

    [Fact]
    public void TheLogFollowerReadsOnlyWhatIsNew()
    {
        var file = Path.Combine(Root, "engine.log");
        var follower = new LogFollower(file);
        Assert.Equal((false, 0), Shape(follower.Poll()));

        File.WriteAllText(file, "$ engine.exe\nload_tensors: loading\n");
        var first = follower.Poll();
        Assert.True(first.Reset);
        Assert.Equal(["$ engine.exe", "load_tensors: loading"], first.Lines);
        Assert.Equal((false, 0), Shape(follower.Poll()));

        // a line without its end waits for the rest
        File.AppendAllText(file, "main: server is listening\nsrv  half");
        Assert.Equal(["main: server is listening"], follower.Poll().Lines);
        File.AppendAllText(file, " a line\r\n");
        var rest = follower.Poll();
        Assert.False(rest.Reset);
        Assert.Equal(["srv  half a line"], rest.Lines);

        // the model's metadata dump stays out: noise, with the file's original names
        File.AppendAllText(file, "llama_model_loader: - kv   0: general.name str = Original\nprint_info: n_vocab = 151936\n");
        Assert.Equal(["print_info: n_vocab = 151936"], follower.Poll().Lines);

        // the engine starts again: a new, shorter file
        File.WriteAllText(file, "$ engine.exe\n");
        var again = follower.Poll();
        Assert.True(again.Reset);
        Assert.Equal(["$ engine.exe"], again.Lines);

        File.Delete(file);
        Assert.Equal((true, 0), Shape(follower.Poll()));
    }

    private static (bool, int) Shape((bool Reset, List<string> Lines) r) => (r.Reset, r.Lines.Count);
}
