using System.Collections;
using System.ComponentModel;
using WinAIMagic.Core.Support;

namespace WinAIMagic.Chat;

/// <summary>The fence around the model's commands. They run as the user, but one step below the normal level (IntegrityLabel): Windows itself
/// then refuses every change outside the work folder and a temp and cache folder of the app's own, in files, the registry and other
/// programs, and also when a script or a program the command starts tries it.
/// <para>What it is not: it does not keep a command from reading (SecretNames only looks at the words of a command; only the recordings are
/// closed, IntegrityLabel.Close), and not from the internet. Windows has no way to do either for one program without administrator rights.</para></summary>
public static class CommandSandbox
{
    internal static string Folder => Path.Combine(Paths.AppData, "Sandbox");
    private static string Temp => Path.Combine(Folder, "Temp");
    private static string Cache => Path.Combine(Folder, "Cache");

    /// <summary>One command behind the fence, from its start to the end of the last program it left running.</summary>
    internal sealed class Fence(IReadOnlyList<FencedFolders.Top> tops) : IDisposable
    {
        public SandboxOpener Opener { get; } = new(Temp);
        /// <summary>The block of variables for CreateProcess.</summary>
        public string Variables() => Block(Opener.Folder);

        /// <summary>The command left a program running, which ends later (Released).</summary>
        public void Hold() { foreach (var t in tops) FencedFolders.Hold(t); }
        public void Released() { foreach (var t in tops) FencedFolders.Leave(t, program: true); }

        private bool left;

        /// <summary>The command is over. Gives what was switched off in git, for the model.</summary>
        public string? Leave()
        {
            if (left) return null;
            left = true;
            var told = new List<string>();
            foreach (var t in tops) told.AddRange(FencedFolders.Leave(t));
            return told.Count == 0 ? null
                : $"[Switched off in the git repository this command made, because git would run it outside the fence: {string.Join("; ", told)}. It is kept beside it with {GitGuard.Off} behind its name. Do not try to get around it: tell the user, who can put it back.]";
        }

        public void Dispose()
        {
            Leave();
            Opener.Dispose();
        }
    }

    /// <summary>Makes the folder ready for a command. No fence: `Why` says it, and the command runs as before.</summary>
    internal static (Fence? Fence, string? Why) Enter(string folder)
    {
        if (FencedFolders.Refusal(folder) is { } why) return (null, why);
        try
        {
            Prepare();
            var root = FolderWalk.Root(folder);
            List<FencedFolders.Top> tops = [FencedFolders.At(root)];
            // a worktree (an attempt of the Studio) keeps its commits in its project's git folder
            if (GitGuard.SharedFolder(root) is { } shared) tops.Add(FencedFolders.At(shared));
            if (FencedFolders.Enter(tops) is { } not) return (null, not);
            try { return (new Fence(tops), null); }
            catch
            {
                foreach (var t in tops) FencedFolders.Leave(t);
                throw;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            AppLog.Error("Afscherming", e.Message);
            return (null, e.Message);
        }
    }

    // MARK: - the fence's own folders

    private static string? prepared;

    private static void Prepare()
    {
        if (prepared == Folder && Directory.Exists(Temp)) return;
        foreach (var dir in new[] { Temp, Cache })
        {
            Directory.CreateDirectory(dir);
            if (IntegrityLabel.Has(dir) == false) IntegrityLabel.SetOwn(dir);
        }
        foreach (var dir in new[] { "npm", "powershell" }) Directory.CreateDirectory(Path.Combine(Cache, dir));
        LinkPythonPackages();
        MakeNuGetSettings();
        prepared = Folder;
    }

    /// <summary>pip cannot write in the user's own packages from behind the fence, so it gets a folder of its own (PYTHONUSERBASE). What the
    /// user installed must still be found: a .pth file there names the folder with those packages.</summary>
    private static void LinkPythonPackages()
    {
        var own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Python");
        if (!Directory.Exists(own)) return;
        foreach (var version in Directory.GetDirectories(own, "Python3*"))
        {
            var packages = Path.Combine(version, "site-packages");
            if (!Directory.Exists(packages)) continue;
            var there = Path.Combine(Cache, "python", Path.GetFileName(version), "site-packages");
            Directory.CreateDirectory(there);
            File.WriteAllText(Path.Combine(there, "winaimagic.pth"), packages + "\n", AtomicFile.Utf8);
        }
    }

    /// <summary>The first `dotnet` command of a PC writes NuGet's settings in the user's folder. Behind the fence it cannot, and stops; so the
    /// app writes the file that NuGet would write.</summary>
    private static void MakeNuGetSettings()
    {
        if (AppLog.UnderTests) return;
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NuGet", "NuGet.Config");
        if (File.Exists(file) || !Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "sdk"))) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, """
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" protocolVersion="3" />
              </packageSources>
            </configuration>
            """);
    }

    // MARK: - for the app

    /// <summary>At the app's start, and when the user switches the fence on or off: marks on folders that no longer need them go (all of them
    /// when it is off), and so do temporary files of more than a week old.</summary>
    public static Task TidyAsync() => Task.Run(() =>
    {
        TidyTemp();
        FencedFolders.Tidy(all: !Settings.Shared.SandboxCommands);
    });

    /// <summary>The folders with marks, for the settings.</summary>
    public static IReadOnlyList<string> Folders => FencedFolders.Marked();

    /// <summary>Why commands in this folder run without the fence, or null.</summary>
    public static string? Refusal(string folder) => FencedFolders.Refusal(folder);

    private static void TidyTemp()
    {
        foreach (var x in Directory.Exists(Temp) ? new DirectoryInfo(Temp).EnumerateFileSystemInfos() : [])
        {
            if (DateTime.UtcNow - x.LastWriteTimeUtc < TimeSpan.FromDays(7)) continue;
            try { if (x is DirectoryInfo { LinkTarget: null } d) d.Delete(true); else x.Delete(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    // MARK: - variables

    /// <summary>What is different for a fenced command: temporary files and the caches of build tools go where it can write.</summary>
    private static Dictionary<string, string> Own()
    {
        string In(string name) => Path.Combine(Cache, name);
        return new(StringComparer.OrdinalIgnoreCase)
        {
            ["WINAIMAGIC_SANDBOX"] = "1", ["TEMP"] = Temp, ["TMP"] = Temp, ["PSModuleAnalysisCachePath"] = Path.Combine(In("powershell"), "ModuleAnalysisCache"),
            ["npm_config_cache"] = In("npm-cache"), ["npm_config_prefix"] = In("npm"), ["YARN_CACHE_FOLDER"] = In("yarn"), ["BUN_INSTALL_CACHE_DIR"] = In("bun"), ["DENO_DIR"] = In("deno"),
            ["PIP_CACHE_DIR"] = In("pip"), ["PYTHONUSERBASE"] = In("python"), ["UV_CACHE_DIR"] = In("uv"),
            ["NUGET_PACKAGES"] = In("nuget"), ["NUGET_HTTP_CACHE_PATH"] = In("nuget-http"),
            // packages the user has already are read there, not fetched again
            ["NUGET_FALLBACK_PACKAGES"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
            ["DOTNET_CLI_HOME"] = In("dotnet"), ["DOTNET_NOLOGO"] = "1", ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false", ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "false",
            // a build's helpers that stay for the next build would be fenced ones, and the user's own build would then use them and fail
            ["MSBUILDDISABLENODEREUSE"] = "1", ["UseSharedCompilation"] = "false", ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0", ["_MSPDBSRV_ENDPOINT_"] = "winaimagic",
            ["GOCACHE"] = In("go-build"), ["GOMODCACHE"] = In("go-mod"), ["CARGO_HOME"] = In("cargo"), ["GRADLE_USER_HOME"] = In("gradle"),
        };
    }

    private static string Block(string requests)
    {
        var all = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? "", StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in Own()) all[name] = value;
        if (!Directory.Exists(all["NUGET_FALLBACK_PACKAGES"])) all.Remove("NUGET_FALLBACK_PACKAGES");
        all["WINAIMAGIC_OPEN"] = requests;
        // programs that npm -g and pip installed behind the fence are found too, after the user's own
        var python = Path.Combine(Cache, "python");
        all["PATH"] = string.Join(';', new[] { all.GetValueOrDefault("PATH", ""), Path.Combine(Cache, "npm") }
            .Concat(Directory.Exists(python) ? Directory.GetDirectories(python, "Python3*").Select(d => Path.Combine(d, "Scripts")) : []));
        return string.Join('\0', all.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(x => x.Key + "=" + x.Value)) + "\0\0";
    }

    /// <summary>A variable as the model's commands see it: $env:TEMP in a command is the fence's.</summary>
    internal static string? Variable(string name) =>
        Settings.Shared.SandboxCommands && name.ToUpperInvariant() is "TEMP" or "TMP" && Directory.Exists(Temp) ? Temp : Environment.GetEnvironmentVariable(name);

    // MARK: - what the model is told

    private static readonly string[] Refusals =
    [
        "access is denied", "access to the path", "permission denied", "requested registry access is not allowed", "unauthorizedaccess", "eperm", "eacces", "winerror 5", "0x80070005", "0xc0000022",
        "toegang geweigerd", "toegang tot het pad", "zugriff verweigert", "der zugriff auf den pfad", "accès refusé", "l'accès au chemin", "general failure", "algemene fout",
    ];

    /// <summary>What the model is told when the fence may be why a command failed. In the result, not in the system prompt: that would change
    /// the start of every conversation.</summary>
    internal static string? Note(string output)
    {
        var text = output.ToLowerInvariant().Replace('/', '\\');
        if (text.Contains(@".git\config") || text.Contains(@".git\hooks") || text.Contains("could not lock config file"))
            return "[In a git repository that was already there, .git/config and .git/hooks cannot be changed from here: git would run what they name outside the fence. add, commit, branch, merge and worktree work. For a name in a commit use git -c user.name=... -c user.email=... commit. For a remote, a setting or a hook, tell the user the command; do not try to get around it.]";
        if (!Refusals.Any(text.Contains)) return null;
        return "[Commands run behind a fence: they write only in the work folder, in $env:TEMP and in build caches of their own, not elsewhere on the PC or in the registry, and they cannot reach other programs. winget, ping and apps from the Store do not work behind it (system_read can ping). If this command needs more, do not try to get around it: tell the user what you wanted to run; they can run it themselves, or change it in Settings → Work folder.]";
    }
}
