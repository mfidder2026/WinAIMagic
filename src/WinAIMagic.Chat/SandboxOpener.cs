using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using WinAIMagic.Core.Support;

namespace WinAIMagic.Chat;

/// <summary>Opens for a fenced command what a double click only shows. A browser or a viewer that a fenced program starts is fenced too, and
/// then does not work (a browser hangs, an app from the Store does not start). So Start-Process and Invoke-Item ask the app, through a
/// file in a folder of this command: a web address, a folder, a document or a page of the Windows settings opens as usual. A script or a
/// program never does: that runs behind the fence.</summary>
internal sealed class SandboxOpener : IDisposable
{
    /// <summary>What a double click only shows. Not here: scripts, programs, shortcuts, installers, documents with macros.</summary>
    private static readonly HashSet<string> Documents = new(StringComparer.OrdinalIgnoreCase)
    {
        ".html", ".htm", ".pdf", ".txt", ".md", ".log", ".csv", ".tsv", ".json", ".xml", ".yaml", ".yml", ".rtf", ".docx", ".xlsx", ".pptx", ".odt", ".ods",
        ".png", ".jpg", ".jpeg", ".gif", ".tif", ".tiff", ".bmp", ".webp", ".heic", ".svg", ".mp3", ".wav", ".m4a", ".flac", ".ogg", ".mp4", ".mov", ".mkv", ".webm",
        ".prg", ".d64", ".d71", ".d81", ".t64", ".tap", ".crt", ".sid", ".g64",
    };

    /// <summary>Programs of Windows that are apps from the Store by now, and only show or edit what they are given.</summary>
    private static readonly HashSet<string> Apps = new(StringComparer.OrdinalIgnoreCase) { "notepad", "calc", "mspaint" };

    public string Folder { get; }

    /// <summary>Opens it for real; a test puts its own here.</summary>
    internal static Action<string, string?> Launch { get; set; } = Start;

    public SandboxOpener(string temp)
    {
        Folder = Path.Combine(temp, "open-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
    }

    public void Dispose()
    {
        try { Directory.Delete(Folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>What to start and with which argument, or why not. `program`: the app the command names, or empty.</summary>
    internal static (string? File, string? Argument, string? Why) Decide(string program, string target)
    {
        if (program.Length > 0 && !Apps.Contains(program)) return (null, null, "that program runs inside the fence");
        if (target.Any(char.IsControl)) return (null, null, "not a name");
        if (program.Length > 0)
        {
            if (target.Length > 0 && Local(target) is not { IsFile: true }) return (null, null, "the file does not exist");
            return (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), program + ".exe"), target.Length == 0 ? null : target, null);
        }
        if (Uri.TryCreate(target, UriKind.Absolute, out var url) && !url.IsFile)
            return url.Scheme is "http" or "https" or "ms-settings" ? (url.AbsoluteUri, null, null) : (null, null, "only web addresses, documents and folders are opened from inside the fence");
        if (Local(target) is not { } entry) return (null, null, "the file does not exist");
        if (entry.IsFolder) return (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), target, null);
        // Windows drops dots and spaces at the end of a name, so "x.bat." must not pass for another kind
        return entry.IsFile && Documents.Contains(Path.GetExtension(target)) ? (target, null, null) : (null, null, "a script or program runs inside the fence");
    }

    private static FolderEntry? Local(string path) =>
        Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal) && path.IndexOf(':', 2) < 0 ? FolderWalk.Entry(path) : null;

    /// <summary>Looks for requests of the command and answers them.</summary>
    public void Poll()
    {
        List<FolderEntry> entries;
        entries = FolderWalk.List(Folder) ?? [];
        foreach (var e in entries)
        {
            if (!e.Name.EndsWith(".ask", StringComparison.Ordinal)) continue;
            var file = Path.Combine(Folder, e.Name);
            var why = "the request could not be read";
            try
            {
                // never through a link: the answer would say what is in a file the command cannot name
                if (e is { IsFile: true, Size: < 32_768 } && (File.ReadAllText(file, Encoding.UTF8).Split('\n') is [var program, var target]))
                {
                    (var open, var argument, why) = Decide(program.Trim(), target.TrimEnd('\r'));
                    if (open != null) Launch(open, argument);
                }
            }
            catch (Exception x) when (x is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException) { why = x.Message; }
            try
            {
                if (e.IsLink || e.IsFile) File.Delete(file);
                File.WriteAllText(Path.ChangeExtension(file, why == null ? ".yes" : ".no"), why ?? "");
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void Start(string file, string? argument)
    {
        if (AppLog.UnderTests) throw new InvalidOperationException("a test opens nothing");
        var info = new ProcessStartInfo(file) { UseShellExecute = true };
        if (argument != null) info.ArgumentList.Add(argument);
        Process.Start(info)?.Dispose();
    }

    /// <summary>Goes before the command: PowerShell's own ways to open something ask the app first. What the app does not open goes on as
    /// written, inside the fence.</summary>
    public const string Script = """
        function __wam_open([string]$app, [string]$what) {
          if (-not $env:WINAIMAGIC_OPEN) { return $false }
          if ($what -and $what -notmatch '^(https?://|ms-settings:)') {
            try { $what = (Get-Item -LiteralPath $what -Force -ErrorAction Stop).FullName } catch { return $false }
          }
          try {
            $f = [IO.Path]::Combine($env:WINAIMAGIC_OPEN, [guid]::NewGuid().ToString('N'))
            [IO.File]::WriteAllText("$f.tmp", "$app`n$what")
            [IO.File]::Move("$f.tmp", "$f.ask")
            for ($i = 0; $i -lt 200; $i++) {
              if ([IO.File]::Exists("$f.yes")) { return $true }
              if ([IO.File]::Exists("$f.no")) { return $false }
              [Threading.Thread]::Sleep(25)
            }
          } catch { }
          return $false
        }
        function Start-Process {
          [CmdletBinding(SupportsShouldProcess)] param(
            [Parameter(Mandatory, Position = 0)] [Alias('PSPath', 'Path')] [string]$FilePath, [Parameter(Position = 1)] [Alias('Args')] [string[]]$ArgumentList,
            [pscredential]$Credential, [string]$WorkingDirectory, [Alias('Lup')] [switch]$LoadUserProfile, [Alias('nnw')] [switch]$NoNewWindow, [switch]$PassThru,
            [Alias('RSE')] [string]$RedirectStandardError, [Alias('RSI')] [string]$RedirectStandardInput, [Alias('RSO')] [string]$RedirectStandardOutput,
            [string]$Verb, [Diagnostics.ProcessWindowStyle]$WindowStyle, [switch]$Wait, [switch]$UseNewEnvironment, [hashtable]$Environment)
          if (-not ($Credential -or $Verb -or $RedirectStandardError -or $RedirectStandardInput -or $RedirectStandardOutput -or $WhatIfPreference)) {
            $name = [IO.Path]::GetFileNameWithoutExtension(($FilePath -replace '[<>|"]', ''))
            if ($name -in 'notepad', 'calc', 'mspaint' -and $FilePath -notmatch '[\\/]') { if (__wam_open $name "$ArgumentList") { return } }
            elseif ($name -in 'explorer', 'chrome', 'msedge', 'firefox', 'brave', 'opera', 'iexplore' -and $ArgumentList.Count -eq 1) { if (__wam_open '' $ArgumentList[0]) { return } }
            elseif (-not $ArgumentList -and (__wam_open '' $FilePath)) { return }
          }
          [void]$PSBoundParameters.Remove('ErrorAction')
          try { Microsoft.PowerShell.Management\Start-Process @PSBoundParameters -ErrorAction Stop } catch { $PSCmdlet.WriteError($_) }
        }
        function Invoke-Item {
          [CmdletBinding(DefaultParameterSetName = 'Path', SupportsShouldProcess)] param(
            [Parameter(Mandatory, Position = 0, ParameterSetName = 'Path', ValueFromPipeline, ValueFromPipelineByPropertyName)] [string[]]$Path,
            [Parameter(Mandatory, ParameterSetName = 'LiteralPath', ValueFromPipelineByPropertyName)] [Alias('PSPath', 'LP')] [string[]]$LiteralPath)
          process {
            foreach ($what in @(if ($Path) { try { (Get-Item -Path $Path -Force -ErrorAction Stop).FullName } catch { $Path } } else { $LiteralPath })) {
              if ($WhatIfPreference -or -not (__wam_open '' $what)) {
                try { Microsoft.PowerShell.Management\Invoke-Item -LiteralPath $what -ErrorAction Stop } catch { $PSCmdlet.WriteError($_) }
              }
            }
          }
        }
        function notepad { if (-not (__wam_open 'notepad' "$args")) { & "$env:windir\System32\notepad.exe" @args } }
        function mspaint { if (-not (__wam_open 'mspaint' "$args")) { & "$env:windir\System32\mspaint.exe" @args } }
        function calc { if (-not (__wam_open 'calc' '')) { & "$env:windir\System32\calc.exe" } }
        function explorer { if (-not (__wam_open '' "$args")) { & "$env:windir\explorer.exe" @args } }
        foreach ($n in 'notepad', 'mspaint', 'calc', 'explorer') { Set-Alias "$n.exe" $n }

        """;
}
