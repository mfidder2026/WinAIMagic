using System.Diagnostics;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Chat.Tests;

/// <summary>A command that starts a program (an emulator, a server) leaves it running: the app remembers it and stops it, so the Studio's
/// agents do not leave ten emulators open. The programs here are a ping that takes a minute, and a window of the test's own.</summary>
public class BackgroundProgramsTests : ChatTest
{
    private const string Ping = "$p = Start-Process ping -ArgumentList '-n','60','127.0.0.1' -WindowStyle Hidden -PassThru; \"pid $($p.Id)\"";
    private const string Window = """
        '$f = New-Object System.Windows.Forms.Form; $f.ShowInTaskbar = $false; $f.StartPosition = "Manual"; $f.Location = "-3000,-3000"; $f.Text = "WinAIMagicTest"; $f.ShowDialog()' | Set-Content venster.ps1
        $p = Start-Process powershell -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-Command','Add-Type -AssemblyName System.Windows.Forms; . .\venster.ps1' -WindowStyle Hidden -PassThru
        for ($i = 0; $i -lt 100 -and -not (Get-Process -Id $p.Id).MainWindowTitle; $i++) { Start-Sleep -Milliseconds 100 }; "pid $($p.Id)"
        """;
    private readonly List<int> started = [];
    private readonly string folder;

    public BackgroundProgramsTests()
    {
        folder = NewFolder("werk");
        Settings.Shared.SandboxCommands = false;
    }

    public override void Dispose()
    {
        foreach (var id in started) if (Running(id)) try { using var p = Process.GetProcessById(id); p.Kill(); } catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        base.Dispose();
    }

    private async Task<(int Id, string Text)> Start(string command, CommandOwner owner)
    {
        var text = await CommandRunner.RunAsync(command, folder, 60, CancellationToken.None, owner);
        Assert.EndsWith("[exit code 0]", text);
        var id = int.Parse(text.Split('\n').First(l => l.StartsWith("pid ")).AsSpan(4));
        started.Add(id);
        return (id, text);
    }

    private static bool Running(int id)
    {
        try { using var p = Process.GetProcessById(id); return !p.HasExited; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    [Fact]
    public async Task TheNextBackgroundProgramStopsTheOneBefore()
    {
        var owner = new CommandOwner(Guid.NewGuid(), Studio: true);
        var (a, text) = await Start(Ping, owner);
        Assert.Contains("[still running in the background: PING", text, StringComparison.OrdinalIgnoreCase);
        Assert.True(Running(a));
        // a command that leaves nothing does not stop it
        await CommandRunner.RunAsync("'hallo'", folder, 60, CancellationToken.None, owner);
        Assert.True(Running(a));
        var (b, _) = await Start(Ping, owner);
        await Until(() => !Running(a), 5);
        Assert.True(Running(b));
        BackgroundPrograms.Stop(owner.Conversation!.Value);
        await Until(() => !Running(b), 5);
    }

    [Fact]
    public async Task AnotherConversationKeepsItsProgram()
    {
        CommandOwner mine = new(Guid.NewGuid(), false), theirs = new(Guid.NewGuid(), false);
        var (a, _) = await Start(Ping, theirs);
        var (b, _) = await Start(Ping, mine);
        await Task.Delay(300);
        Assert.True(Running(a) && Running(b));
        // a server without a window does not outlive the app
        BackgroundPrograms.Stop(theirs.Conversation!.Value);
        await Until(() => !Running(a), 5);
        Assert.True(Running(b));
        BackgroundPrograms.Stop(mine.Conversation!.Value);
        await Until(() => !Running(b), 5);
    }

    [Fact]
    public async Task ACommandThatEndsLeavesNothing()
    {
        Assert.Equal("hallo\r\n\n[exit code 0]", await CommandRunner.RunAsync("'hallo'", folder, 60, CancellationToken.None, new CommandOwner(Guid.NewGuid(), Studio: true)));
    }

    /// <summary>In a chat a program with a window is the user's: it stays when a server is started or the conversation goes. The Studio's stops.</summary>
    [Fact]
    public async Task AWindowOfTheUserStays()
    {
        var chat = new CommandOwner(Guid.NewGuid(), false);
        var (window, _) = await Start(Window, chat);
        var (server, _) = await Start(Ping, chat);
        BackgroundPrograms.Stop(chat.Conversation!.Value);
        await Until(() => !Running(server), 5);
        Assert.True(Running(window));
        // the same program again takes its place
        var (again, _) = await Start(Window, chat);
        await Until(() => !Running(window), 5);
        Assert.True(Running(again));

        var studio = new CommandOwner(Guid.NewGuid(), true);
        var (theirs, _) = await Start(Window, studio);
        BackgroundPrograms.Stop(studio.Conversation!.Value);
        await Until(() => !Running(theirs), 5);
    }
}
