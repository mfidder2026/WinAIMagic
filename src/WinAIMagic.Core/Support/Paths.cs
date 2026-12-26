using System.Runtime.InteropServices;

namespace WinAIMagic.Core.Support;

/// <summary>Where WinAIMagic keeps its models, its engine and its conversations.</summary>
public static class Paths
{
    private static string? appData;

    /// <summary>Tests point this at a temporary folder.</summary>
    public static string AppData
    {
        get
        {
            if (appData == null)
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (Portable) (appData, PortableOnDrive) = Support.Portable.DataFolder(AppRoot, local);
                else appData = Path.Combine(local, "WinAIMagic");
                Directory.CreateDirectory(appData);
            }
            return appData;
        }
        set { appData = value; Directory.CreateDirectory(value); }
    }

    /// <summary>WinAIMagic Portable: portable.txt beside WinAIMagic.exe keeps everything in WinAIMagic-data beside it, documents and
    /// images too, so the whole folder runs from a USB drive (Support.Portable).</summary>
    public static bool Portable => Support.Portable.IsOn(AppRoot);

    /// <summary>The portable app writes its data on its own drive; false when that drive could not be written and the data went
    /// to %LOCALAPPDATA%\WinAIMagic Portable.</summary>
    public static bool PortableOnDrive { get; private set; } = true;

    public static string DefaultModelsRoot => Path.Combine(AppData, "models");

    /// <summary>The folder with one subfolder per model: chosen by the user, else the default.</summary>
    public static string ModelsRoot => string.IsNullOrEmpty(Settings.Shared.ModelFolder) ? DefaultModelsRoot : Settings.Shared.ModelFolder;

    public static string ModelDir(string id) => Path.Combine(ModelsRoot, id);
    public static string VisionDir => Path.Combine(ModelsRoot, "vision");

    public static string SettingsFile => Path.Combine(AppData, "settings.json");
    public static string ConversationsFile => Path.Combine(AppData, "conversations.json");
    public static string BenchmarksFile => Path.Combine(AppData, "benchmarks.json");
    public static string EngineLog => Path.Combine(AppData, "engine.log");
    public static string EngineFastLog => Path.Combine(AppData, "engine-fast.log");
    public static string ImageLog => Path.Combine(AppData, "image.log");
    public static string SpeechLog => Path.Combine(AppData, "speech.log");
    /// <summary>What went wrong in the app itself: an exception with its stack, one after the other.</summary>
    public static string CrashLog => Path.Combine(AppData, "crash.log");
    /// <summary>The app's own log: the errors the user saw, and when the app started (AppLog).</summary>
    public static string AppLog => Path.Combine(AppData, "app.log");
    /// <summary>The log of the Studio's second engine.</summary>
    public static string EngineStudioLog => Path.Combine(AppData, "engine-studio.log");
    /// <summary>The Studio's roles, one Markdown file each, and the lessons for every project.</summary>
    public static string StudioRoles => Path.Combine(AppData, "Studio");
    /// <summary>The copies of a project in which agents try the same step (git worktrees).</summary>
    public static string StudioAttempts => Path.Combine(AppData, "StudioAttempts");
    /// <summary>What the user wants remembered, one Markdown file per thing (Memory).</summary>
    public static string Memory => Path.Combine(AppData, "Geheugen");
    /// <summary>The work folders as they were before the steps of the last 30 days (FileSnapshots).</summary>
    public static string Snapshots => Path.Combine(AppData, "Snapshots");
    public static string GeneralNotes => Path.Combine(AppData, "WINAIMAGIC.md");

    /// <summary>The user's own skills (a folder per skill with SKILL.md); one with the name of a built-in skill replaces it.</summary>
    public static string UserSkills => Path.Combine(AppData, "Skills");
    /// <summary>One folder per system change the model made: the plan, the values before and after, and exports for undo.</summary>
    public static string Changes => Path.Combine(AppData, "Changes");

    /// <summary>Scheduled tasks (Taken).</summary>
    public static string Tasks => Path.Combine(AppData, "tasks.json");
    /// <summary>The heartbeat's checklist.</summary>
    public static string Heartbeat => Path.Combine(AppData, "HEARTBEAT.md");
    /// <summary>The connectors, in the mcpServers format of Claude Desktop.</summary>
    public static string McpConfig => Path.Combine(AppData, "mcp.json");
    /// <summary>The Telegram accounts that may talk to this PC, and how far the bot has read.</summary>
    public static string Telegram => Path.Combine(AppData, "telegram.json");
    /// <summary>The recordings, a folder each (Opnames). No tool of the model may read or write there.</summary>
    public static string Meetings => Path.Combine(AppData, "Meetings");
    /// <summary>The index for searching them; it can be made again from the folders.</summary>
    public static string MeetingsIndex => Path.Combine(Meetings, "search.sqlite");

    /// <summary>Whether this lies in the recordings.</summary>
    public static bool IsMeeting(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return full.Equals(Meetings, StringComparison.OrdinalIgnoreCase) || full.StartsWith(Meetings + "\\", StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>A log per connector (its stderr, what failed).</summary>
    public static string McpLogs => Path.Combine(AppData, "Connectors");

    /// <summary>Documents\WinAIMagic, through the Known Folder API so a OneDrive redirection is followed.</summary>
    public static string DocumentsRoot
    {
        get
        {
            var dir = Portable ? Path.Combine(AppData, "Documenten") : Path.Combine(KnownDocuments(), "WinAIMagic");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>Pictures\WinAIMagic, where the images go; made when the first image is. A OneDrive redirection is followed here too.</summary>
    public static string PicturesFolder => Portable ? Path.Combine(AppData, "Afbeeldingen")
        : Path.Combine(Known(new Guid("33E28130-4E1E-4676-835A-98395C3BC3BB"), Environment.SpecialFolder.MyPictures), "WinAIMagic");

    /// <summary>The folder of the installed app: the engine folder lies beside WinAIMagic.exe.</summary>
    public static string AppRoot => AppContext.BaseDirectory;

    /// <summary>The number in Directory.Build.props: the sidebar, the system check and an exported measurement show it.</summary>
    public static string AppVersion => typeof(Paths).Assembly.GetName().Version?.ToString(3) ?? "?";

    /// <summary>The installation's engine folder: cuda\, vulkan\, cpu\, tiered\, python\ (installer\WinAIMagic.iss).</summary>
    public static string EngineRoot => Path.Combine(AppRoot, "engine");

    private static string KnownDocuments() => Known(new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7"), Environment.SpecialFolder.MyDocuments);

    private static string Known(Guid folder, Environment.SpecialFolder otherwise)
    {
        if (SHGetKnownFolderPath(ref folder, 0, IntPtr.Zero, out var p) == 0)
        {
            try { return Marshal.PtrToStringUni(p) ?? Environment.GetFolderPath(otherwise); }
            finally { Marshal.FreeCoTaskMem(p); }
        }
        return Environment.GetFolderPath(otherwise);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
