using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WinAIMagic.Core.Support;

namespace WinAIMagic.Chat;

/// <summary>The conversation a command of the model is for, and whether that is a task of the Studio.</summary>
internal sealed record CommandOwner(Guid? Conversation, bool Studio)
{
    /// <summary>Of the run this code works for.</summary>
    public static CommandOwner Current => new(ChatClient.RunConversation, ChatClient.RunStudio != null);
}

/// <summary>What a command writes: its start and its end stay, however much there is. A build says at its end what went wrong, and only the
/// first 400 kB was kept.</summary>
internal sealed class CommandOutput(int keep = 200_000)
{
    private readonly byte[] head = new byte[keep], tail = new byte[keep];
    private int headLength, tailLength, tailAt;
    private long dropped;

    public void Add(ReadOnlySpan<byte> d)
    {
        int first = Math.Min(d.Length, keep - headLength);
        d[..first].CopyTo(head.AsSpan(headLength));
        headLength += first;
        d = d[first..];
        if (d.Length > keep) { dropped += d.Length - keep; d = d[^keep..]; }
        dropped += Math.Max(0, tailLength + d.Length - keep);
        tailLength = Math.Min(keep, tailLength + d.Length);
        // the end is a ring: tailAt is where the next byte goes
        while (d.Length > 0)
        {
            int n = Math.Min(d.Length, keep - tailAt);
            d[..n].CopyTo(tail.AsSpan(tailAt));
            tailAt = (tailAt + n) % keep;
            d = d[n..];
        }
    }

    /// <summary>All of it when it is short, else its start and its end with what is missing between them.</summary>
    public string Text(int most = 30_000, int part = 12_000)
    {
        var end = new byte[tailLength];
        int start = tailLength < keep ? 0 : tailAt, n = Math.Min(tailLength, keep - start);
        Array.Copy(tail, start, end, 0, n);
        Array.Copy(tail, 0, end, n, tailLength - n);
        if (dropped == 0)
        {
            var text = AtomicFile.Utf8.GetString([.. head.AsSpan(0, headLength), .. end]);
            return text.Length <= most ? text : TextLimit.Prefix(text, part) + $"\n… ({text.Length - 2 * part} characters cut) …\n" + TextLimit.Suffix(text, part);
        }
        string a = AtomicFile.Utf8.GetString(head, 0, headLength), z = AtomicFile.Utf8.GetString(end);
        return TextLimit.Prefix(a, part) + $"\n… ({a.Length + z.Length + dropped - 2 * part} characters cut) …\n" + TextLimit.Suffix(z, part);
    }
}

/// <summary>Runs one PowerShell command in its own Job Object. The wait is for the shell, not for the pipe: a program the
/// command left running may hold the pipe open for hours, and the time-out and the result must not depend on that.</summary>
internal static class CommandRunner
{
    /// <summary>What the shell wrote is in the pipe when it exits; a program still holding the pipe is not waited for.</summary>
    private static readonly TimeSpan DrainTime = TimeSpan.FromMilliseconds(300);

    /// <summary>Tests choose the shell; else pwsh if present, else Windows PowerShell 5.1. A pwsh from the Store does not count:
    /// what it starts leaves the Job Object (measured), so a time-out or Stop would not stop the tree.</summary>
    public static string? ShellOverride { get; set; }
    private static readonly Lazy<string> FoundShell = new(FindShell);
    public static string Shell => ShellOverride ?? FoundShell.Value;

    public static string WindowsPowerShell =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");

    private static string FindShell()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (dir.Contains(@"\WindowsApps", StringComparison.OrdinalIgnoreCase)) continue;
            try { if (File.Exists(Path.Combine(dir.Trim(), "pwsh.exe"))) return Path.Combine(dir.Trim(), "pwsh.exe"); }
            catch (ArgumentException) { }
        }
        var seven = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe");
        return File.Exists(seven) ? seven : WindowsPowerShell;
    }

    /// <summary>UTF-8 in and out on both PowerShells, then the command, then the exit code of what ran last.</summary>
    private static string Script(string command, bool fenced) =>
        "try { $__utf8 = New-Object System.Text.UTF8Encoding $false; [Console]::OutputEncoding = $__utf8; $OutputEncoding = $__utf8 } catch { }\n"
        + "$PSDefaultParameterValues['*:Encoding'] = 'utf8'; $env:PYTHONIOENCODING = 'utf-8'\n"
        + (fenced ? SandboxOpener.Script : "") + command + "\n"
        + "if (-not $?) { if ($LASTEXITCODE) { exit $LASTEXITCODE }; exit 1 }\nexit 0\n";

    /// <summary>`owner`: of a command the model wrote for a work folder (run_command, the Studio's check). It runs behind the fence when the user
    /// has that on, and what it leaves running is remembered. Without one: a plan the user approved, or the app's own command.</summary>
    public static async Task<string> RunAsync(string command, string folder, int timeout, CancellationToken ct, CommandOwner? owner = null)
    {
        bool fenced = owner != null && Settings.Shared.SandboxCommands;
        if (fenced && SecretNames.In(command) is { } secret) return SecretNames.Refused(secret) + "\n[exit code 1]";
        CommandSandbox.Fence? fence = null;
        string? open = null;
        if (fenced) (fence, open) = await Task.Run(() => CommandSandbox.Enter(folder), CancellationToken.None).ConfigureAwait(false);
        // a file, so the length of a command has no limit and errors stay plain text (-EncodedCommand reports them as XML)
        var script = Path.Combine(Path.GetTempPath(), "winaimagic-" + Guid.NewGuid().ToString("N") + ".ps1");
        try
        {
            await File.WriteAllTextAsync(script, Script(command, fence != null), new UTF8Encoding(true), CancellationToken.None).ConfigureAwait(false);
            return await RunScriptAsync(script, folder, timeout, owner, fence, open, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or TimeoutException)
        {
            return $"Error: could not start the command: {e.Message}";
        }
        finally
        {
            if (fence != null) await Task.Run(fence.Dispose, CancellationToken.None).ConfigureAwait(false);
            try { File.Delete(script); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task<string> RunScriptAsync(string script, string folder, int timeout, CommandOwner? owner, CommandSandbox.Fence? fence, string? open, CancellationToken ct)
    {
        var name = "winaimagic-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var job = new KillOnCloseJob();
        bool kept = false;
        IntPtr process = IntPtr.Zero;
        try
        {
            using (var write = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Anonymous, HandleInheritability.Inheritable))
            {
                var connected = pipe.WaitForConnectionAsync(CancellationToken.None);
                write.Connect(5000);
                await connected.ConfigureAwait(false);
                process = Start($"\"{Shell}\" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\"", folder, write.SafePipeHandle, job, fence);
            }
            using var stopReading = new CancellationTokenSource();
            var output = new CommandOutput();
            var reader = ReadAsync(pipe, output, stopReading.Token);

            // (the end is heard at once: looking every 50 ms made each short command wait that long)
            using var ended = new ProcessEnd(process);
            var deadline = DateTime.UtcNow.AddSeconds(timeout);
            bool timedOut = false, stopped = false;
            while (WaitForSingleObject(process, 0) != 0)
            {
                if (ct.IsCancellationRequested) { stopped = true; break; }
                if (DateTime.UtcNow > deadline) { timedOut = true; break; }
                fence?.Opener.Poll();
                await Task.WhenAny(ended.Task, Task.Delay(50, CancellationToken.None)).ConfigureAwait(false);
            }
            if (stopped || timedOut)
            {
                job.Terminate();
                WaitForSingleObject(process, 5000);
            }
            string? running = null;
            if (!stopped && !timedOut)
            {
                // what it started on purpose goes on, also after this job's handle is gone
                if (owner == null) job.Release();
                else if (BackgroundPrograms.Register(job, owner, fence) is { } names)
                {
                    kept = true;
                    if (names.Count > 0) running = "\n" + BackgroundPrograms.Note(names, owner.Studio);
                }
            }
            var switchedOff = fence == null ? null : await Task.Run(fence.Leave, CancellationToken.None).ConfigureAwait(false);

            await Task.WhenAny(reader, Task.Delay(DrainTime, CancellationToken.None)).ConfigureAwait(false);
            stopReading.Cancel();
            await reader.ConfigureAwait(false);

            GetExitCodeProcess(process, out var code);
            var text = output.Text();
            var status = stopped ? "stopped by the user" : timedOut ? $"stopped after {timeout} s (timeout)" : $"exit code {unchecked((int)code)}";
            // the status stays last: the Studio's check and the system tools read it there
            // (PowerShell goes on after an error, and then ends with 0)
            var note = fence == null || stopped || timedOut || code == 0 && !text.Contains("PermissionDenied: (") ? null : CommandSandbox.Note(text);
            return (text.Length == 0 ? "(no output)" : text) + running + Line(open == null ? null : $"[ran without the fence: {open}]") + Line(note) + Line(switchedOff) + $"\n[{status}]";
        }
        finally
        {
            if (process != IntPtr.Zero) CloseHandle(process);
            if (!kept) job.Dispose();
        }
    }

    private static string Line(string? note) => note == null ? "" : "\n" + note;

    /// <summary>Told by Windows when the process ends.</summary>
    private sealed class ProcessEnd : IDisposable
    {
        private readonly ManualResetEvent handle = new(false);
        private readonly RegisteredWaitHandle wait;
        private readonly TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Task => done.Task;

        public ProcessEnd(IntPtr process)
        {
            handle.SafeWaitHandle.Dispose();
            handle.SafeWaitHandle = new SafeWaitHandle(process, ownsHandle: false);
            wait = ThreadPool.RegisterWaitForSingleObject(handle, (_, _) => done.TrySetResult(), null, Timeout.Infinite, true);
        }

        public void Dispose()
        {
            // until no wait on the handle is left: the process's handle is closed right after this
            using var gone = new ManualResetEvent(false);
            if (wait.Unregister(gone)) gone.WaitOne(1000);
            handle.Dispose();
        }
    }

    private static async Task ReadAsync(Stream pipe, CommandOutput output, CancellationToken stop)
    {
        var buffer = new byte[16_384];
        try
        {
            while (true)
            {
                int n = await pipe.ReadAsync(buffer, stop).ConfigureAwait(false);
                if (n == 0) return;
                output.Add(buffer.AsSpan(0, n));
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
    }

    /// <summary>Starts the shell inside the job from its first instruction (suspended until it is in: a job given as a
    /// start attribute fails on a pwsh from the Store), with only these handles inherited: another inheritable handle
    /// of the app (an engine's pipe) would stay open as long as a program started here runs.</summary>
    private static IntPtr Start(string commandLine, string folder, SafePipeHandle output, KillOnCloseJob job, CommandSandbox.Fence? fence)
    {
        using var nul = File.OpenHandle("NUL", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var self = GetCurrentProcess();
        if (!DuplicateHandle(self, nul, self, out var input, 0, true, DuplicateSameAccess)) throw new Win32Exception();
        using (input)
        {
            var handles = new[] { output.DangerousGetHandle(), input.DangerousGetHandle() };
            var handleList = GCHandle.Alloc(handles, GCHandleType.Pinned);
            IntPtr size = IntPtr.Zero, attributes = IntPtr.Zero;
            try
            {
                InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
                attributes = Marshal.AllocHGlobal(size);
                if (!InitializeProcThreadAttributeList(attributes, 1, 0, ref size)) throw new Win32Exception();
                if (!UpdateProcThreadAttribute(attributes, 0, AttributeHandleList, handleList.AddrOfPinnedObject(), handles.Length * IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception();
                var info = new StartupInfoEx
                {
                    StartupInfo = new StartupInfo
                    {
                        cb = Marshal.SizeOf<StartupInfoEx>(),
                        dwFlags = StartfUseStdHandles,
                        hStdInput = input.DangerousGetHandle(),
                        hStdOutput = output.DangerousGetHandle(),
                        hStdError = output.DangerousGetHandle(),
                    },
                    lpAttributeList = attributes,
                };
                const uint how = CreateNoWindow | ExtendedStartupInfoPresent | CreateSuspended;
                ProcessInformation created;
                if (fence == null)
                {
                    if (!CreateProcess(null, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, true, how, IntPtr.Zero, folder, ref info, out created)) throw new Win32Exception();
                }
                else
                {
                    var token = IntegrityLabel.Token();
                    var variables = Marshal.StringToHGlobalUni(fence.Variables());
                    try
                    {
                        if (!CreateProcessAsUser(token, null, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, true, how | CreateUnicodeEnvironment, variables, folder, ref info, out created)) throw new Win32Exception();
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(variables);
                        CloseHandle(token);
                    }
                }
                try
                {
                    job.Assign(created.hProcess);
                    ResumeThread(created.hThread);
                }
                catch (Win32Exception)
                {
                    TerminateProcess(created.hProcess, 1);
                    CloseHandle(created.hProcess);
                    throw;
                }
                finally
                {
                    CloseHandle(created.hThread);
                }
                return created.hProcess;
            }
            finally
            {
                if (attributes != IntPtr.Zero) { DeleteProcThreadAttributeList(attributes); Marshal.FreeHGlobal(attributes); }
                handleList.Free();
            }
        }
    }

    private const int StartfUseStdHandles = 0x100;
    private const uint CreateNoWindow = 0x08000000, ExtendedStartupInfoPresent = 0x00080000, CreateSuspended = 4, CreateUnicodeEnvironment = 0x400, DuplicateSameAccess = 2;
    private static readonly IntPtr AttributeHandleList = 0x20002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateProcessW")]
    private static extern bool CreateProcess(string? application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles,
        uint flags, IntPtr environment, string? directory, ref StartupInfoEx info, out ProcessInformation created);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateProcessAsUserW")]
    private static extern bool CreateProcessAsUser(IntPtr token, string? application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles,
        uint flags, IntPtr environment, string? directory, ref StartupInfoEx info, out ProcessInformation created);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returned);
    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DuplicateHandle(IntPtr sourceProcess, SafeFileHandle source, IntPtr targetProcess, out SafeFileHandle target, uint access, bool inherit, uint options);
}
