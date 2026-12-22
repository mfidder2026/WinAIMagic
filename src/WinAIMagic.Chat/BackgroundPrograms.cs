using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WinAIMagic.Chat;

/// <summary>Programs that commands left running (an emulator, a test server), with the conversation that started them, so they do not pile up.
/// <para>What a Studio agent leaves stops when its next one starts, when its task ends and when the app closes: nobody is looking at it. In
/// an ordinary chat it depends on whether the user can see it. A program without a window (a server) stops the same way, or it would go on
/// unseen for days. A program with a window (a game, an editor with work in it) is the user's: only a new start of that same program takes
/// its place, and it stays when the app closes.</para></summary>
public static class BackgroundPrograms
{
    private sealed record Left(KillOnCloseJob Job, CommandOwner Owner, CommandSandbox.Fence? Fence);
    private static readonly Lock gate = new();
    private static readonly List<Left> all = [];

    /// <summary>After a command: does it still have programs running? Then the job is kept here, what the same conversation left before is
    /// stopped, and the names are returned (none for the helpers of a build). Null: nothing runs, and the job stays with the caller.</summary>
    internal static List<string>? Register(KillOnCloseJob job, CommandOwner owner, CommandSandbox.Fence? fence = null)
    {
        // the console of the command itself needs a moment to go
        for (int i = 0; i < 10 && job.Processes().Count > 0; i++) Thread.Sleep(50);
        var running = job.Processes();
        if (running.Count == 0) return null;
        var names = Names(running);
        // the job of an ordinary chat no longer stops with the app, however that ends; Quit decides
        if (!owner.Studio) job.Release();
        var left = new Left(job, owner, fence);
        fence?.Hold();
        List<Left> older;
        lock (gate)
        {
            older = owner.Conversation == null || names.Count == 0 ? [] : [.. all.Where(x => x.Owner.Conversation == owner.Conversation)];
            all.Add(left);
        }
        foreach (var x in older.Where(x => x.Owner.Studio || !HasWindow(x.Job.Processes()) || Names(x.Job.Processes()).Intersect(names, StringComparer.OrdinalIgnoreCase).Any())) x.Job.Terminate();
        _ = Watch(left);
        return names;
    }

    private static async Task Watch(Left left)
    {
        while (left.Job.Processes().Count > 0) await Task.Delay(1000).ConfigureAwait(false);
        lock (gate) all.Remove(left);
        left.Job.Dispose();
        left.Fence?.Released();
    }

    /// <summary>Stops what the commands of this conversation left running, but a chat's program with a window stays.</summary>
    public static void Stop(Guid conversation) => Stop(x => x.Owner.Conversation == conversation);

    /// <summary>The app closes.</summary>
    public static void Quit() => Stop(_ => true);

    private static void Stop(Func<Left, bool> which)
    {
        List<Left> mine;
        lock (gate) mine = [.. all.Where(which)];
        foreach (var x in mine) if (x.Owner.Studio || !HasWindow(x.Job.Processes())) x.Job.Terminate();
    }

    /// <summary>What the model reads about it, before the exit code.</summary>
    internal static string Note(IReadOnlyList<string> names, bool studio)
    {
        var what = string.Join(", ", names);
        return studio
            ? $"[still running in the background: {what}. It keeps running until you start the next one in the background, or your task ends; start at most one emulator and reuse it]"
            : $"[still running in the background: {what}. A program without a window stops when you start the next one in the background (start what belongs together in one command) and when the app closes; one with a window stays open for the user]";
    }

    /// <summary>What a build leaves for a while by itself: nobody started it, so it takes no program's place and the model does not read of it.</summary>
    private static readonly HashSet<string> Helpers = new(StringComparer.OrdinalIgnoreCase) { "conhost", "vctip", "mspdbsrv", "MSBuild", "VBCSCompiler" };

    private static List<string> Names(IReadOnlyList<int> processes)
    {
        var names = new List<string>();
        foreach (var id in processes)
        {
            try
            {
                using var p = Process.GetProcessById(id);
                if (!Helpers.Contains(p.ProcessName) && !names.Contains(p.ProcessName)) names.Add(p.ProcessName);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        }
        return names;
    }

    private static bool HasWindow(IReadOnlyList<int> processes)
    {
        bool found = false;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var id);
            if (processes.Contains(id) && IsWindowVisible(window)) found = true;
            return !found;
        }, IntPtr.Zero);
        return found;
    }

    private delegate bool WindowFound(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowFound found, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
}
