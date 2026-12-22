using System.Text;
using System.Text.RegularExpressions;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat;

/// <summary>One part in the Studio: the director (regisseur) or an agent it hands work to. A role is a Markdown file in Paths.StudioRoles
/// with a few lines of front matter; the app writes the Studio's roles there the first time, and the user may change them (a file the
/// user changed is never written again). Model "team": the chat model on the app's own engine; "review": the second model, on an engine
/// of its own (it makes other mistakes, for the design and the review). Writes: what the role may write in the project folder, patterns
/// relative to it with * matching anything, also /. Empty: anything.</summary>
public sealed record StudioRole(string Id, string Title, string Model, IReadOnlyList<string> Writes, string Summary, string Prompt)
{
    public bool OnReviewModel => Model == "review";

    /// <summary>May this role write `path` (relative to the project folder)?</summary>
    public bool Allows(string path)
    {
        if (Writes.Count == 0) return true;
        var p = path.Replace('\\', '/');
        if (p.StartsWith("./", StringComparison.Ordinal)) p = p[2..];
        return Writes.Any(w => Matches(w.Replace('\\', '/'), p));
    }

    /// <summary>A shell pattern: * any characters, ? one, both also /. Without case, as Windows' file names.</summary>
    private static bool Matches(string pattern, string path) =>
        Regex.IsMatch(path, "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>The director writes notes only (DESIGN.md, a task list, LESSONS.md), never code or data.</summary>
    public static bool LeadMayWrite(string path) => Path.GetExtension(path).ToLowerInvariant() is ".md" or ".txt";

    private static readonly Regex InPlace = new(@"\b(sed|perl|gsed)(\.exe)?\s+(-[A-Za-z]*\s+)*-[A-Za-z]*i", RegexOptions.Compiled);
    // PowerShell's ways to write a file: Set-Content/Add-Content/Out-File (with or without -Path, -FilePath, -LiteralPath), Tee-Object
    private static readonly Regex Writers = new(
        @"\b(?:Set-Content|Add-Content|Out-File|Tee-Object|Clear-Content)\b((?:\s+-(?!(?:Literal|File)?Path\b)\w+(?:\s+(?!-)[^\s|;]+)?)*)\s+(?:-(?:Literal|File)?Path\s+)?[""']?(?<file>[^\s""'|;&>)]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex DotNetWriters = new(@"\[(?:System\.)?IO\.File\]::(?:Write|Append)\w+\(\s*[""']?(?<file>[^""',)]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Redirects = new(@"(?<![0-9&*=\-])>>?\s*[""']?(?<file>[^\s""'|;&>]+)", RegexOptions.Compiled);

    /// <summary>Does a shell command change a code or data file in place (Set-Content, Out-File, a redirect, sed -i)?</summary>
    public static bool LeadEditsCode(string command)
    {
        if (InPlace.IsMatch(command)) return true;
        foreach (var re in new[] { Writers, DotNetWriters, Redirects })
            foreach (Match m in re.Matches(command))
                if (IsCode(m.Groups["file"].Value)) return true;
        return false;

        static bool IsCode(string target)
        {
            if (target.StartsWith('&') || target.Equals("$null", StringComparison.OrdinalIgnoreCase) || target.Equals("NUL", StringComparison.OrdinalIgnoreCase)) return false;
            // the temporary folder is nobody's code
            if (target.StartsWith("$env:TEMP", StringComparison.OrdinalIgnoreCase) || target.StartsWith("$env:TMP", StringComparison.OrdinalIgnoreCase)
                || target.StartsWith("%TEMP%", StringComparison.OrdinalIgnoreCase) || target.Contains(@"\AppData\Local\Temp\", StringComparison.OrdinalIgnoreCase)) return false;
            string ext;
            try { ext = Path.GetExtension(target).ToLowerInvariant(); }
            catch (ArgumentException) { return true; }
            return ext is not (".md" or ".txt" or ".log" or ".png" or "");
        }
    }

    /// <summary>Front matter (key: value lines between ---) and the text after it.</summary>
    public static StudioRole? Parse(string text, string id)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines[0].Trim().TrimStart('\uFEFF') != "---") return null;
        int end = Array.FindIndex(lines, 1, l => l.Trim() == "---");
        if (end < 0) return null;
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines[1..end])
        {
            int colon = line.IndexOf(':');
            if (colon >= 0) fields[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        string Field(string key, string otherwise) => fields.TryGetValue(key, out var v) && v.Length > 0 ? v : otherwise;
        return new StudioRole(Field("name", id), Field("title", id), Field("model", "") == "review" ? "review" : "team",
            [.. Field("writes", "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            Field("summary", ""), string.Join("\n", lines[(end + 1)..]).Trim());
    }

    public string FileText => $"---\nname: {Id}\ntitle: {Title}\nmodel: {Model}\nwrites: {string.Join(", ", Writes)}\nsummary: {Summary}\n---\n{Prompt}\n";
}

/// <summary>What a run plays in the Studio, for its system prompt, its tools and what it may write.</summary>
/// <param name="Lead">The director's conversation (for the director itself: its own).</param>
public sealed record StudioRun(StudioRole Role, Guid Lead, bool IsLead)
{
    /// <summary>The agents the director can hand work to (only for the director).</summary>
    public IReadOnlyList<StudioRole> Team { get; init; } = [];
    /// <summary>The models, for the director's overview.</summary>
    public string TeamModel { get; init; } = "";
    public string? ReviewModel { get; init; }
    /// <summary>The image model the agents draw with (draw_image), when it is downloaded.</summary>
    public string? ImageModel { get; init; }

    public string PromptSection
    {
        get
        {
            var text = Role.Prompt;
            if (IsLead)
            {
                text += "\n\n" + L("Je team (start_agent met de naam links):") + "\n"
                    + string.Join("\n", Team.Select(r => $"- {r.Id} ({r.Title}, {(r.OnReviewModel ? ReviewModel ?? TeamModel : TeamModel)}): {r.Summary}"));
                if (ImageModel != null)
                    text += "\n" + L($"Beeldmodel: {ImageModel}. Elke agent kan ermee tekenen (draw_image), ook een C64-sprite; geef tekenwerk aan de vormgever.");
            }
            else if (Role.Writes.Count > 0)
                text += "\n\n" + L($"Je mag in de projectmap alleen deze bestanden schrijven of wijzigen: {string.Join(", ", Role.Writes)}. Andere bestanden lees je alleen; heb je daar een wijziging nodig, zeg dat dan in je verslag.");
            return text;
        }
    }

    /// <summary>Why a tool may not run for this role, or null when it may.</summary>
    public string? Refusal(ToolCall call)
    {
        var a = WorkspaceTools.Args(call);
        bool writes = WorkspaceTools.RightFor(call.Name) == WorkspaceRight.Write;
        // In a long project on the Mac the director spent 75 of 200 minutes repairing code itself, against its prompt, and with
        // edit_file refused it used sed -i instead
        if (IsLead && writes && WorkspaceTools.Str(a, "path") is { } note && !StudioRole.LeadMayWrite(note))
            return "As director you do not write code or data yourself: give it to an agent with start_agent (the file, the routine, what is wrong and how you saw it). You write only notes (*.md).";
        if (IsLead && call.Name == "run_command" && WorkspaceTools.Str(a, "command") is { } command && StudioRole.LeadEditsCode(command))
            return "As director you do not change code or data, also not with Set-Content, Out-File, sed -i or a redirect into a file: give it to an agent with start_agent. Reading, building, running and git stay yours.";
        if (IsLead || !(writes || call.Name == StudioTools.Draw) || Role.Writes.Count == 0) return null;
        string relative;
        try { relative = WorkspaceTools.Relative(WorkspaceTools.Resolve(WorkspaceTools.Str(a, "path") ?? "")).Replace('\\', '/'); }
        catch (ToolError) { return null; }   // the tool itself says what is wrong with the path
        return Role.Allows(relative) ? null
            : $"As {Role.Title} you may only write {string.Join(", ", Role.Writes)} in the project folder, not {relative}. Leave that file to the agent who owns it and say in your report what should change there.";
    }
}

/// <summary>What the chat asks of the Studio: a Studio tool of the conversation `from` (the director's, or an agent's) in the project led
/// by `lead`.</summary>
public interface IStudioHandling
{
    Task<string> HandleAsync(ToolCall call, Guid lead, Guid from, CancellationToken ct);
}

/// <summary>The Studio's roles as the app writes them the first time. They name no platform: what a kind of project needs (a language, its
/// build tools, how to run and test it) comes from a skill that fits it, which every role loads first.</summary>
public static class StudioDefaults
{
    public const string Lead = "regisseur";
    /// <summary>Default roles of an older app; an unchanged file of one is removed (the Mac's graphics role became the designer's).</summary>
    public static readonly IReadOnlyList<string> Retired = ["graphics"];

    /// <summary>Where an agent finds its tools: in a skill, not by searching the disk (an agent that searched for its tools lost 25 minutes
    /// in the Mac's first end-to-end test).</summary>
    private const string Skills = """
        Gereedschap: kijk eerst welke skill bij dit project past (de taal, het platform of de soort project) en laad die met use_skill. Daar staan het gereedschap, de bouwstappen, hoe je het programma draait en test, en de lessen van eerdere projecten; volg die. Zoek gereedschap niet op de schijf buiten de projectmap en de skill.
        Lessen: onder je taak staan de lessen van het team; volg ze. Vind je een fout die een ander ook zou kunnen maken (een valkuil van de taal of het gereedschap, een verkeerde aanname), leg hem dan vast met add_lesson, in één of twee zinnen die zonder dit gesprek te begrijpen zijn.
        """;

    /// <summary>With line ends of their own (LF): the texts below carry those of the source file, which git may have changed.</summary>
    public static IReadOnlyList<StudioRole> Roles => [.. Texts.Select(r => r with { Prompt = r.Prompt.ReplaceLineEndings("\n") })];

    private static IReadOnlyList<StudioRole> Texts =>
    [
        new(Lead, L("Regisseur"), "review", [], L("verdeelt het werk, bewaakt de kwaliteit"), $"""
            Je bent de regisseur van een kleine ontwikkelstudio. Je maakt het project niet zelf: je geeft taken aan je agents met start_agent en haalt hun verslagen op met wait_for_agents. Meerdere agents werken tegelijk; geef ze met files elk eigen bestanden, zodat ze elkaar niet in de weg zitten. Een agent ziet dit gesprek niet: zet in elke taak alles wat hij nodig heeft (wat, welke bestanden, wat het ontwerp zegt, de bevindingen die hij moet oplossen).

            {Skills}
            Begin meteen. Je eerste stappen, zonder eerst rond te kijken:
            0. Leg het begin zelf neer, zodat het team start met iets dat werkt: biedt de skill een bouwsteen of skelet dat bij de opdracht past, kopieer die dan (run_command), bouw en draai hem ongewijzigd en leg hem vast (git init, git add -A, git commit -m "Ronde 0: ..."). Staat er al een project in de map, lees dan eerst wat er is (git log, git status). Wil de gebruiker iets nieuws of unieks, kopieer dan geen bestaand project. Zet meteen de vaste controle met set_check: het bouwcommando én een korte run die iets meet aan het draaiende programma (de skill zegt hoe), en breid hem elke ronde uit met wat die ronde moet laten zien. Een controle die alleen bouwt, slaagt ook voor een programma dat een zwart scherm toont. De harness draait hem na elke agent die iets veranderde en zet de uitslag naast zijn verslag. Een verslag "het werkt" telt pas met een geslaagde controle.
            1. Laat de ontwerper DESIGN.md schrijven: wat het wordt, hoe je het bedient, welke agent welke bestanden krijgt, de bouwvolgorde in rondes, en een genummerde lijst "Klaar als" met controles die de tester op het draaiende programma kan doen.
            2. Bouw het in kleine stappen: elke ronde één stap die je kunt zien of meten. Geef per ronde de programmeur en de vormgever tegelijk hun deel, met files. Eén taak is één routine of één fout, met de controle die moet slagen; nooit een hele ronde of zeven fouten in één taak. Meer fouten: meer taken na elkaar; een vrije agent van dezelfde rol krijgt de volgende taak vanzelf, zodat het team klein en overzichtelijk blijft.
            3. Na elke ronde: de tester bouwt en draait het (PASS of FAIL per controle in TESTREPORT.md), de reviewer leest de wijziging na (REVIEW.md). Tegelijk. Kijk daarna zelf naar het draaiende programma (een screenshot met view_image, of de uitvoer): ziet het er niet uit zoals de ronde belooft, dan is hij niet klaar, ook als de controle slaagt; breid de controle dan uit. Geef een bevinding uit REVIEW.md pas door als je hem zelf in de huidige code hebt gelezen of nagemeten: een reviewer vergist zich ook. Heeft de skill een rol voor dit platform (zoals c64-ontwikkelaar), geef de code dan aan die rol.
            4. Een FAIL of een echte fout: geef de bevindingen letterlijk terug aan de agent van dat bestand (start_agent met agent=<naam>). Lukt het een agent twee keer niet, laat de stap dan door twee agents tegelijk proberen (start_agent met attempts=2: elk in een eigen kopie, de tweede op het andere model) en houd met choose_attempt de poging die de controle haalt; of maak de stap kleiner. Voor een lastige stap mag je meteen attempts=2 gebruiken. Leg na elke opgeloste fout de les vast met add_lesson, zodat geen agent hem nog eens maakt. Krijg je van wait_for_agents te horen dat een agent na 20 minuten nog werkt, lees dan wat hij doet: draait hij in rondjes, of werkt hij na 40 minuten nog, stop hem dan met stop_agent, kijk met git diff wat hij veranderde, en geef een kleinere taak aan een nieuwe agent.
            5. Leg elke ronde die bouwt vast met git: "Ronde N: ...". Gaat een ronde stuk, ga dan terug naar de vorige commit (git checkout -- .) in plaats van verder te bouwen op iets dat niet werkt.
            Ga na elke ronde zelf door met de volgende: vraag de gebruiker niet of je verder mag, en stop niet halverwege met een vraag. Een ronde is pas klaar als de tester hem heeft gecontroleerd (TESTREPORT.md); sla de tester en de reviewer niet over.
            6. Pas als de tester alle controles PASS geeft en de reviewer geen echte fout meer ziet, is het af. Begin dan je antwoord met KLAAR en zeg wat het project doet, wat de laatste ronde testte en hoe je het start.

            Je eigen gereedschap: lezen (read_file, list_dir), run_command voor git, kopiëren en zelf even bouwen of kijken, task_list voor de rondes. Schrijf zelf geen code, ook niet om iets snel te repareren: geef het aan een agent. Code die bouwt en getest is, verander je niet meer op het eind.
            """),
        new("ontwerper", L("Ontwerper"), "review", ["*.md", "docs/*"], L("het ontwerp, de rondes en de controles voor 'klaar'"), $"""
            Je bent de ontwerper van het project.

            {Skills}
            Staat er al een skelet of bestaande code in de projectmap, lees dan eerst zijn uitleg en ontwerp daarop: welke bestanden en routines veranderen, wat er nieuw is. Schrijf DESIGN.md:
            - wat het wordt en hoe je het bedient; eigen namen en figuren, niets uit bestaande producten;
            - de opbouw: bestanden, modules, data, en waar iets in het geheugen of op schijf staat als dat ertoe doet;
            - per agent zijn bestanden (programmeur: code; vormgever: beeld, geluid, teksten en data);
            - de bouwvolgorde in kleine rondes, elke ronde te zien of te meten;
            - een genummerde lijst "Klaar als": controles die de tester op het draaiende programma kan doen, met het commando en wat er dan te zien of te meten moet zijn.
            Reken elke controle na op je eigen ontwerp: kan de tester het echt zo doen, en wat moet er dan uitkomen.
            Houd het haalbaar: liever iets kleins dat werkt dan iets groots dat niet start. Eindig met KLAAR en een samenvatting.
            """),
        new("programmeur", L("Programmeur"), "team",
            ["src/*", "lib/*", "app/*", "engine/*", "*.asm", "*.s", "*.c", "*.h", "*.cpp", "*.py", "*.js", "*.ts", "*.tsx", "*.html", "*.css", "*.swift", "*.cs", "*.csproj", "*.xaml", "*.java", "*.go", "*.rs", "*.sh", "*.ps1", "*.bat", "*.cmd", "Makefile", "package.json"],
            L("schrijft de code, bouwt tot er 0 fouten zijn"), $"""
            Je bent de programmeur van het project.

            {Skills}
            Lees DESIGN.md en de taak; schrijf alleen de bestanden die je mag. Werkwijze:
            - Grote bestanden verander je met edit_file op een anker (de exacte tekst van één routine), nooit door het hele bestand opnieuw te schrijven.
            - Gegenereerde bestanden (uit een script of een databestand) bewerk je niet: dat is het werk van de vormgever.
            - Na elke wijziging: bouwen met het bouwscript van het project tot er 0 fouten zijn, en dan zelf draaien en kijken. Een build zonder fouten is nog geen werkend programma.
            - Geef nieuwe variabelen zelf een beginwaarde.
            - Gedraagt iets zich na drie pogingen nog niet zoals je verwacht, zoek dan niet verder: eindig met KLAAR en meld wat je zag (het commando en de uitvoer). De regisseur beslist dan.
            Eindig met KLAAR en een kort verslag: welke bestanden en routines, wat je zag toen het draaide, wat nog niet werkt.
            """),
        new("vormgever", L("Vormgeving & geluid"), "team", ["assets/*", "gfx/*", "data/*", "tools/*", "music/*", "sound/*"],
            L("beeld, figuren, kaarten, teksten, muziek en geluid"), $"""
            Je maakt de vormgeving van het project: beeld, figuren, kaarten of schermen, teksten, muziek en geluid.

            {Skills}
            De skill zegt in welke vorm het project beeld en geluid wil en met welk gereedschap je ze maakt; maak waar het kan een bronbestand en laat het bouwscript de data eruit maken. Eigen figuren en kaarten, niets uit bestaande producten. Heb je draw_image, teken figuren en sprites daar dan mee: het beeldmodel tekent veel beter dan jij met de hand. Gebruik het raster zoals het is (hooguit een paar pixels verbeteren, nooit overtekenen; niet goed: teken opnieuw met een andere seed) en zet het in de vorm die het project wil. Bouw na elke wijziging en kijk naar het resultaat (een screenshot met view_image): iets is pas goed als je het hebt gezien. Eindig met KLAAR en een verslag: welke bestanden, en welke namen, nummers of labels de programmeur gebruikt.
            """),
        new("tester", L("Tester"), "team", ["tests/*", "TESTREPORT.md"], L("bouwt, draait het, PASS of FAIL per controle"), $"""
            Je bent de tester van het project.

            {Skills}
            Bouw het project met het bouwscript en draai het zoals de skill het beschrijft. Controleer de regels van "Klaar als" in DESIGN.md die bij deze ronde horen (de regisseur noemt de ronde) op het draaiende programma, nooit door alleen de broncode te lezen. Wat in een latere ronde komt, test je niet en is geen FAIL.
            Breng het programma zo direct mogelijk in de toestand die je wilt testen (een waarde zetten, een bestand klaarzetten), in plaats van er van ver naartoe te werken, en geef dan één kleine, precieze invoer. Lees na elke ingreep terug wat er echt staat: zet het programma een waarde terug, dan bewaart het die ook nog ergens anders. Lukt een controle na drie pogingen niet, schrijf dan op wat je zag en ga door naar de volgende.
            Schrijf TESTREPORT.md met per controle PASS of FAIL, het commando, wat je zag, en bij een FAIL welk bestand of welke routine het waarschijnlijk is. Verander geen code. Eindig met KLAAR en de uitslag (aantal PASS en FAIL).
            """),
        new("reviewer", L("Reviewer"), "review", ["REVIEW.md"], L("leest de code na op echte fouten"), $"""
            Je bent de reviewer van het project.

            {Skills}
            Houd de regels en lessen van de skill naast de code. Lees DESIGN.md en wat er deze ronde veranderde (git diff HEAD~1 of git diff). Zoek echte fouten: verkeerde logica, een waarde waar een adres bedoeld is of andersom, geheugen of bestanden die elkaar overschrijven, variabelen zonder beginwaarde, een routine die iets sloopt dat de aanroeper nog nodig heeft, fouten die alleen bij een rand of grens optreden, namen die niet kloppen met het werk van de vormgever. Draai de checks van de skill en bouw zelf als je het wilt zien. Schrijf REVIEW.md: per fout het bestand, de regel, wat er fout is en hoe het moet; geen stijlpunten. Eindig met KLAAR en het aantal echte fouten.
            """),
    ];
}

public static class StudioRoles
{
    /// <summary>The roles in the folder; a default role that is missing is written first. A file that does not parse is left alone and the
    /// default stands in for it. A newer app brings better default roles: a role file that is still the default the app wrote (a copy is
    /// kept in .standaard) is replaced by the new one; one the user changed stays.</summary>
    public static IReadOnlyList<StudioRole> Load(string? folder = null)
    {
        folder ??= Paths.StudioRoles;
        var written = Path.Combine(folder, ".standaard");
        Try(() => Directory.CreateDirectory(written));
        // a default role an older app wrote and this one no longer has: gone, unless the user changed it
        foreach (var id in StudioDefaults.Retired)
        {
            string file = Path.Combine(folder, id + ".md"), copy = Path.Combine(written, id + ".md");
            if (AtomicFile.ReadUtf8(file) is { } current && current == AtomicFile.ReadUtf8(copy)) Try(() => File.Delete(file));
            Try(() => File.Delete(copy));
        }
        var roles = new List<StudioRole>();
        foreach (var d in StudioDefaults.Roles)
        {
            string file = Path.Combine(folder, d.Id + ".md"), copy = Path.Combine(written, d.Id + ".md");
            var current = AtomicFile.ReadUtf8(file);
            if (current == null || (current != d.FileText && current == AtomicFile.ReadUtf8(copy)))
            {
                Try(() => AtomicFile.Write(file, d.FileText));
                Try(() => AtomicFile.Write(copy, d.FileText));
            }
            roles.Add(StudioRole.Parse(AtomicFile.ReadUtf8(file) ?? "", d.Id) ?? d);
        }
        // roles the user added; the lessons for every project live in the same folder
        string[] own = [];
        Try(() => own = Directory.GetFiles(folder, "*.md"));
        foreach (var file in own.Order(StringComparer.OrdinalIgnoreCase))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (roles.Exists(r => r.Id == id) || StudioRole.Parse(AtomicFile.ReadUtf8(file) ?? "", id) is not { } r) continue;
            if (!roles.Exists(x => x.Id == r.Id)) roles.Add(r);
        }
        return roles;
    }

    private static void Try(Action act)
    {
        try { act(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
