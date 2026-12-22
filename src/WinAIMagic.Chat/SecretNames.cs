using System.Text.RegularExpressions;
using WinAIMagic.Core.Support;

namespace WinAIMagic.Chat;

/// <summary>The places where keys, passwords, mail and browser profiles are. Windows cannot keep one program of the user from reading what
/// the user can read, so this is a check on the words of a command and nothing more: a command that names such a place is not run. A script
/// that puts the name together by itself gets past it.</summary>
internal static partial class SecretNames
{
    /// <summary>Under the user's own folder; a project may have a .claude or .docker folder of its own.</summary>
    private static readonly string[] InHome =
    [
        @".azure", @".kube", @".docker", @".password-store", @".vault-token", @".terraform.d", @".s3cfg", @".pgpass", @".pypirc", @".npmrc", @".railway", @".config\gh", @".config\gcloud",
        @".config\rclone", @".config\op", @".cargo\credentials", @".gem\credentials", @".m2\settings", @".gradle\gradle.properties", @".cache\huggingface\token",
        @".cache\huggingface\stored_tokens", @".claude", @".codex", @".gemini", @".copilot", @".openclaw", @".python_history", @".node_repl_history", @".bash_history",
    ];

    /// <summary>In AppData, whatever stands in front of it.</summary>
    private static readonly string[] InAppData =
    [
        @"Microsoft\Credentials", @"Microsoft\Vault", @"Microsoft\Protect", @"Microsoft\Crypto", @"Microsoft\Outlook", @"Microsoft\Olk", @"Microsoft.OutlookForWindows",
        @"Microsoft\TokenBroker", @"Microsoft\IdentityCache", @"Microsoft\Windows\PowerShell\PSReadLine", @"Google\Chrome", @"Microsoft\Edge\User Data", @"Chromium\User Data",
        @"BraveSoftware", @"Mozilla\Firefox", @"Opera Software", @"Vivaldi", @"Thunderbird", @"GitHub CLI", @"gcloud", @"1Password", @"Bitwarden", @"KeePass", @"Signal",
        @"Telegram Desktop\tdata", @"npm-cache\_logs", @"NuGet\NuGet.Config",
    ];

    // these names are nothing else, wherever they stand
    [GeneratedRegex(@"(?<![\w.-])(\.ssh|\.aws|\.gnupg|\.git-credentials|[._]netrc)(?![\w-])|[\w$~\\*?]\.(pst|ost|kdbx)(?![\w-]|\.\w)|ConsoleHost_history", RegexOptions.IgnoreCase)]
    private static partial Regex Anywhere();

    // programs and calls that show a stored password
    [GeneratedRegex(@"\bcredential(-manager\S*)?\s+(fill|get)\b|\bvaultcmd\b|\bCredRead\w*|\bCredEnumerate\w*|\bPasswordVault\b|\bCryptUnprotectData\b|\]::Unprotect\(|\bGet-StoredCredential\b", RegexOptions.IgnoreCase)]
    private static partial Regex Calls();

    [GeneratedRegex(@"\$\{?env:(\w+)\}?|%(\w+)%", RegexOptions.IgnoreCase)]
    private static partial Regex Variables();

    [GeneratedRegex(@"\\+")]
    private static partial Regex Slashes();

    /// <summary>What the command names that it should not, or null.</summary>
    public static string? In(string command)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var text = Variables().Replace(command, m => Environment.GetEnvironmentVariable(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) ?? m.Value);
        // `.ssh`, .s^sh and ".ssh" are the same to the shell
        text = Slashes().Replace(text.Replace("`", "").Replace("^", "").Replace("\"", "").Replace("'", "").Replace('/', '\\'), @"\");
        text = Regex.Replace(text, @"\$\{?HOME\}?|(?<![\w\\.])~(?=\\|\s|$)", home.Replace("$", "$$"), RegexOptions.IgnoreCase);

        if (Anywhere().Match(text) is { Success: true } a) return a.Value.TrimStart('\\');
        if (Calls().Match(text) is { Success: true } c) return c.Value;
        foreach (var name in InHome) if (Names(text, home + "\\" + name) || Regex.IsMatch(text, @"\\Users\\[^\\]+\\" + Regex.Escape(name) + @"(?![\w-])", RegexOptions.IgnoreCase)) return name;
        foreach (var name in InAppData) if (Regex.IsMatch(text, @"(AppData\\(Local|Roaming|LocalLow)|\\Packages)\\" + Regex.Escape(name) + @"(?![\w])", RegexOptions.IgnoreCase)) return name;
        return InOwnData(text);
    }

    private static bool Names(string text, string path)
    {
        for (int i = text.IndexOf(path, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(path, i + 1, StringComparison.OrdinalIgnoreCase))
            if (i + path.Length == text.Length || !(char.IsLetterOrDigit(text[i + path.Length]) || text[i + path.Length] is '-' or '_')) return true;
        return false;
    }

    /// <summary>The app's own folder: conversations, settings with (encrypted) keys, memory. Not its logs, models and skills, nor the folders
    /// commands and the Studio work in.</summary>
    private static string? InOwnData(string text)
    {
        var own = Paths.AppData.TrimEnd('\\');
        for (int i = text.IndexOf(own, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(own, i + 1, StringComparison.OrdinalIgnoreCase))
        {
            var rest = text[(i + own.Length)..];
            if (rest.Length > 0 && (char.IsLetterOrDigit(rest[0]) || rest[0] is '-' or '_')) continue;
            if (!Regex.IsMatch(rest, @"^\\(Skills|Studio|StudioAttempts|Sandbox|models|Documenten|Afbeeldingen|[\w-]+\.log)(?![\w-])", RegexOptions.IgnoreCase)) return own;
        }
        return null;
    }

    /// <summary>What the model reads instead of a result.</summary>
    public static string Refused(string name) =>
        $"Error: not run, because the command names {name}: a place with keys, passwords, mail, a browser profile or WinAIMagic's own data. Do not try to get around it: tell the user what you wanted to look at. They can do it themselves, or switch off Settings → Work folder → Run commands in a sandbox.";
}
