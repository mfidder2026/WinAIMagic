using System.Text.Json.Nodes;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat;

/// <summary>A skill: instructions for one subject (taskbar and appearance, energy, network…) with commands that were tested on
/// this platform. Only the name and description go in the system prompt; the model loads the rest with use_skill, so a local
/// model does not read every skill on every message.
/// `Folder`: the folder of a skill the user put in the skills folder (null for a built-in one); its scripts sit there.</summary>
public sealed record Skill(string Name, string Description, string Platform, string Body, string? Folder = null);

public static class Skills
{
    public const string ToolName = "use_skill";
    public const string ThisPlatform = "windows";

    /// <summary>SKILL.md: front matter between --- lines (name, description, platform), then the instructions. `folder` is a
    /// built-in skill's name, or the full path of a user's skill folder.</summary>
    public static Skill? Parse(string text, string folder)
    {
        var (fields, body) = FrontMatter.Parse(text);
        bool own = Path.IsPathRooted(folder);
        var name = (fields.GetValueOrDefault("name") ?? (own ? Path.GetFileName(folder.TrimEnd('\\', '/')) : folder)).Trim();
        if (name.Length == 0 || body.Length == 0) return null;
        return new Skill(name, fields.GetValueOrDefault("description") ?? "", (fields.GetValueOrDefault("platform") ?? "all").ToLowerInvariant(), body,
            own ? folder : null);
    }

    /// <summary>The skills from these sources, in order; a later one replaces a skill of the same name. A built-in skill of another
    /// platform is left out; one the user put in the skills folder always loads (the owner copied the Mac's C64 skill, with
    /// "platform: macos", and the app skipped it without a word).</summary>
    public static List<Skill> Load(IEnumerable<IEnumerable<(string Folder, string Text)>> sources, string platform = ThisPlatform)
    {
        var byName = new Dictionary<string, Skill>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
            foreach (var (folder, text) in source)
                if (Parse(text, folder) is { } s && (s.Platform == "all" || s.Platform == platform || s.Folder != null))
                    byName[s.Name] = s;
        return byName.Values.OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>Every SKILL.md one level down in this folder: (the folder's full path, the text).</summary>
    public static IEnumerable<(string Folder, string Text)> FromFolder(string root)
    {
        if (!Directory.Exists(root)) yield break;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var file = Path.Combine(dir, "SKILL.md");
            string? text = null;
            try { if (File.Exists(file)) text = File.ReadAllText(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (text != null) yield return (Path.GetFullPath(dir), text);
        }
    }

    /// <summary>The skills that come with the app ("uiterlijk/SKILL.md" → "uiterlijk").</summary>
    public static IEnumerable<(string Folder, string Text)> BuiltIn() =>
        BundledTexts.Under("skills").Select(x => (x.Path.Split('/')[0], x.Text));

    /// <summary>The built-in skills, then the user's own.</summary>
    public static List<Skill> All => Load([BuiltIn(), FromFolder(Paths.UserSkills)]);

    public static JsonObject Definition => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = ToolName,
            ["description"] = "Load the full instructions of a skill from the list in the system prompt. Do this before you work on that subject: the skill has commands that were tested on this computer.",
            ["parameters"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject { ["name"] = new JsonObject { ["type"] = "string", ["description"] = "The skill's name, exactly as listed" } },
                ["required"] = new JsonArray("name"),
            },
        },
    };

    /// <summary>For the system prompt: one line per skill. Sorted, so the prompt stays the same and the engine can reuse it.</summary>
    public static string PromptSection(IReadOnlyList<Skill> skills) =>
        skills.Count == 0 ? ""
        : L("Je hebt skills: instructies per onderwerp, met geteste commando's. Laad een skill met use_skill voordat je aan dat onderwerp werkt, en volg hem op:")
          + "\n" + string.Join("\n", skills.Select(s => $"- {s.Name}: {s.Description}"));

    public static string Run(ToolCall call, IReadOnlyList<Skill>? skills = null, int? limit = null, bool commands = true)
    {
        skills ??= All;
        var name = (WorkspaceTools.Str(WorkspaceTools.Args(call), "name") ?? "").Trim();
        if (skills.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } found) return Text(found, limit, commands);
        return $"There is no skill named \"{name}\". Available: " + string.Join(", ", skills.Select(s => s.Name));
    }

    /// <summary>What the model reads of a skill. A user's skill says where its files are, so its scripts can be found; one written
    /// for another platform (the Mac's) gets its Mac folder replaced by the real one and a note on what differs here. `limit`: the
    /// most characters of the body the conversation can take. A longer skill keeps its start, then gets the headings of the rest and
    /// where its file is, so the model reads the parts it needs (on the Mac a 71 KB C64 skill did not fit next to a question in a
    /// 24-32K context: the engine refused the whole request).
    /// `commands`: false on the shared chat page, where none can be run and nothing outside the folder is read.</summary>
    public static string Text(Skill s, int? limit = null, bool commands = true)
    {
        var body = s.Body;
        var head = $"# Skill: {s.Name}\n\n";
        if (!commands)
            head += "Commands cannot be run in this conversation: use what this skill explains, skip its commands and scripts, and never say you ran one.\n\n";
        else if (s.Folder is { } folder)
        {
            // "$HOME/Library/Application Support/MacAIMagic/Skills/c64-basic-v2" and "~/Library/…": the folder on this pc
            body = MacSkillFolder.Replace(body, folder.Replace("$", "$$"));
            head += $"This skill's own files (scripts beside SKILL.md) are in: {folder}\n";
            if (s.Platform is not ("all" or ThisPlatform))
                head += $"This skill was written for {s.Platform}, and this pc runs Windows. Adapt its commands: run_command runs PowerShell, "
                    + "so use `python` instead of `python3`, `$env:USERPROFILE` instead of `$HOME` or `~`, Get-ChildItem instead of ls/mdfind, "
                    + "Get-Process/Stop-Process instead of pgrep/pkill, and Start-Process instead of `open`. Programs named in it (such as an "
                    + "emulator) may be installed elsewhere here or not at all: look for them before you use them.\n";
            head += "\n";
        }
        if (limit is { } most && body.Length > most) body = Shortened(body, most, commands && s.Folder is { } f ? Path.Combine(f, "SKILL.md") : null);
        return head + body;
    }

    public static string Shortened(string body, int limit, string? file)
    {
        var cut = body[..Math.Max(0, Math.Min(limit, body.Length))];
        int end = cut.LastIndexOf('\n');
        var kept = end >= 0 ? cut[..end] : cut;
        var all = body[kept.Length..].Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith('#')).ToList();
        var headings = all.Take(80).Select(h => "  " + h).ToList();
        if (all.Count > 80) headings.Add($"  … and {all.Count - 80} more headings");
        var note = $"\n\n[This skill is longer than this conversation can hold: {kept.Length} of its {body.Length} characters are above.";
        if (file != null)
            note += $" The rest is in {file}. Read only the section you need with run_command, for example "
                + $"`Select-String -Path '{file}' -Pattern '^#'` for the headings with their line numbers and "
                + $"`Get-Content '{file}' | Select-Object -Skip (FROM-1) -First (TO-FROM+1)` for the lines between them.";
        if (headings.Count > 0) note += " Headings in the part left out:\n" + string.Join("\n", headings);
        return kept + note + "]";
    }

    private static readonly System.Text.RegularExpressions.Regex MacSkillFolder =
        new(@"(\$HOME|~)/Library/Application Support/MacAIMagic/Skills/[^/""'\s`]+", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Words that say nothing about a subject.</summary>
    private static readonly HashSet<string> Common =
    [
        "voor", "met", "een", "het", "van", "naar", "zodra", "worden", "wordt", "moet", "laden", "plus", "geteste", "vaste",
        "code", "harde", "regels", "this", "that", "with", "when", "from", "load", "loaded", "into", "your", "what", "alle",
        "deze", "maken", "schrijven", "programmeren", "gebruik", "door", "over", "wilt", "skill", "instructies", "windows",
    ];

    internal static HashSet<string> Words(string text)
    {
        var words = new HashSet<string>();
        var word = new System.Text.StringBuilder();
        foreach (var ch in text.ToLowerInvariant() + " ")
        {
            if (char.IsLetterOrDigit(ch)) { word.Append(ch); continue; }
            if (word.Length > 0) { words.Add(word.ToString()); word.Clear(); }
        }
        return words;
    }

    /// <summary>The words of a question, and what two words next to each other also mean: "kick assembler" is "kickassembler",
    /// and "commodore 64" is "c64" (a name's first letter with its number, also "amiga 500" for "a500").</summary>
    internal static HashSet<string> QuestionWords(string text)
    {
        var list = new List<string>();
        var word = new System.Text.StringBuilder();
        foreach (var ch in text.ToLowerInvariant() + " ")
        {
            if (char.IsLetterOrDigit(ch)) { word.Append(ch); continue; }
            if (word.Length > 0) { list.Add(word.ToString()); word.Clear(); }
        }
        var words = new HashSet<string>(list);
        for (int i = 0; i + 1 < list.Count; i++)
        {
            string a = list[i], b = list[i + 1];
            words.Add(a + b);
            if (a.All(char.IsLetter) && b.All(char.IsDigit)) words.Add(a[0] + b);
        }
        return words;
    }

    /// <summary>The skills a question is clearly about: a word of the skill's name that no other skill has, and at least three
    /// words of its name and description together in the question. A small model often skips use_skill; then the app loads
    /// these itself. Two skills on one subject (C64 BASIC and C64 assembler) share "c64" and "commodore", so the question must
    /// name what sets one apart ("basic", "assembler"): "commodore 64 assembler programmeur" loaded the BASIC skill and never
    /// the assembler one (2026-11-10).</summary>
    public static List<Skill> Matching(string question, IReadOnlyList<Skill>? skills = null)
    {
        var list = skills ?? All;
        var asked = QuestionWords(question);
        // "sprite" counts for "sprites" (a shared start of four letters), "assembler" for "kickassembler" (six inside)
        bool Found(string term) => asked.Any(a => a == term
            || (Math.Min(a.Length, term.Length) >= 4 && (a.StartsWith(term, StringComparison.Ordinal) || term.StartsWith(a, StringComparison.Ordinal)))
            || (Math.Min(a.Length, term.Length) >= 6 && (term.Contains(a, StringComparison.Ordinal) || a.Contains(term, StringComparison.Ordinal))));
        var sets = list.Select(s =>
        {
            var name = Words(s.Name.Replace('-', ' '));
            name.ExceptWith(Common);
            var terms = new HashSet<string>(name);
            terms.UnionWith(Words(s.Description).Where(w => w.Length >= 4 || w.Any(char.IsDigit)));
            terms.ExceptWith(Common);
            return (Name: name, All: terms);
        }).ToList();
        var scored = new List<(Skill Skill, int Own, int Hits)>();
        for (int i = 0; i < list.Count; i++)
        {
            var (name, all) = sets[i];
            var others = new HashSet<string>();
            var ownName = new HashSet<string>(name);
            for (int j = 0; j < sets.Count; j++)
                if (j != i) { others.UnionWith(sets[j].All); ownName.ExceptWith(sets[j].Name); }
            var hits = all.Where(Found).ToList();
            // a word of the name that no other skill has: "basic" or "v2", "kickassembler"; "c64" does not tell them apart
            if (!(ownName.Count == 0 ? name : ownName).Any(Found) || hits.Count < 3) continue;
            scored.Add((list[i], hits.Count(h => !others.Contains(h)), hits.Count));
        }
        return scored.OrderByDescending(x => x.Own).ThenByDescending(x => x.Hits).Take(2).Select(x => x.Skill).ToList();
    }

    /// <summary>The step of a skill the app loaded itself.</summary>
    public static string AutoLabel(string name) => L($"Skill geladen: {name} (vanzelf)");

    public static string Label(ToolCall call) => L($"Skill laden: {WorkspaceTools.Str(WorkspaceTools.Args(call), "name") ?? ""}");
}
