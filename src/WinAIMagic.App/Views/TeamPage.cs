using System.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using WinAIMagic.Engine;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App.Views;

/// <summary>A role's icon and colour, the same everywhere in the Studio.</summary>
internal static class StudioLook
{
    public static string Icon(string? role) => role switch
    {
        StudioDefaults.Lead => Glyph.Megaphone,
        "ontwerper" => Glyph.Design,
        "programmeur" => Glyph.Code,
        "vormgever" => Glyph.Palette,
        "tester" => Glyph.Steps,
        "reviewer" => Glyph.Eye,
        _ => Glyph.Person,
    };

    public static Color Tint(string? role) => role switch
    {
        StudioDefaults.Lead => Theme.Violet,
        "ontwerper" => Theme.Pink,
        "programmeur" => Theme.Accent,
        "vormgever" => Theme.Amber,
        "tester" => Theme.Mint,
        "reviewer" => Theme.Cyan,
        _ => Colors.Gray,
    };

    /// <summary>What an attempt is, and what became of it.</summary>
    public static IEnumerable<UIElement> Marks(Conversation c)
    {
        if (c.StudioAttempt != null) yield return Ui.Badge(L("poging"), null, Theme.Pink);
        if (c.StudioOutcome == "chosen") yield return Ui.Badge(L("gekozen"), Glyph.Star, Theme.Mint);
        if (c.StudioOutcome == "dropped") yield return Ui.Badge(L("vervallen"));
    }

    /// <summary>What an agent does now: its last step while it works, else its error or the first line of what it said.</summary>
    public static string Now(AppState app, Conversation c)
    {
        var last = c.Messages.FindLast(m => m.Role == ChatRole.Assistant);
        if (app.Chat.IsBusy(c.Id) && last?.Activities.LastOrDefault()?.Label is { Length: > 0 } step) return step;
        if (c.Messages.LastOrDefault()?.Error is { } error) return error;
        var said = c.Messages.FindLast(m => m.Role == ChatRole.Assistant && m.Text.Length > 0)?.Text ?? "";
        return said.Split('\n').Select(l => l.Trim(' ', '\r', '#', '*')).FirstOrDefault(l => l.Length > 0) ?? L("Nog niet begonnen");
    }

    /// <summary>What the user clicked: a file in its own program, a folder in Explorer.</summary>
    public static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { App.Log(e); }
    }

    /// <summary>A lessons file, made first when there is none yet.</summary>
    public static void OpenLessons(string file, string title)
    {
        try
        {
            if (!File.Exists(file))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, $"# {title}\n\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { App.Log(e); return; }
        Open(file);
    }
}

/// <summary>Studio: a project in a folder, made by a team of local models that learn from each other, check each other and keep the best
/// attempt (TeamStudio).</summary>
public sealed class TeamPage : IPage
{
    public FrameworkElement View { get; }
    private readonly AppState app;
    private readonly StackPanel projects = Ui.V(14);
    private readonly TextBlock projectsTitle = Ui.Label(L("Projecten"), 18, null, FontWeights.SemiBold, display: true);
    private readonly NewStudioProject start;
    private readonly FrameworkElement startCard, pillars;
    private readonly Button add;
    private readonly Dictionary<Guid, StudioProjectCard> cards = [];
    private readonly TextBlock faster = Ui.Caption();
    private Guid? open;
    private bool showNew;
    private string order = "?";

    public TeamPage(AppState app)
    {
        this.app = app;
        var team = Ui.Btn(L("Team en modellen"), () => _ = StudioTeamDialog.Show(app), Glyph.Settings);
        add = Ui.Btn(L("Nieuw project"), () => { showNew = !showNew; Refresh(); }, Glyph.Add, Theme.Accent);
        var help = Ui.IconBtn(Glyph.Help, () => app.OpenHelp("studio"), L("Hulp bij dit onderdeel"));
        start = new NewStudioProject(app, () => { showNew = false; Refresh(); });
        startCard = Ui.Card(start.View, L("Nieuw project"), Glyph.Add, Theme.Violet);
        var four = new Grid { ColumnSpacing = 12 };
        (string Icon, Color Color, string Title, TextBlock Text)[] does =
        [
            (Glyph.Learn, Theme.Violet, L("Leren"), Ui.Caption(L("Elke fout wordt een les in LESSONS.md. Elke nieuwe agent krijgt de lessen bij zijn taak."))),
            (Glyph.Done, Theme.Mint, L("Controleren"), Ui.Caption(L("Na elke agent draait de harness de vaste controle zelf. De reviewer leest na op een ander model."))),
            (Glyph.Bolt, Theme.Amber, L("Versnellen"), faster),
            (Glyph.Star, Theme.Pink, L("Beste resultaat"), Ui.Caption(L("Een lastige stap proberen twee agents tegelijk, elk in een eigen kopie. De beste blijft."))),
        ];
        for (int i = 0; i < does.Length; i++)
        {
            four.ColumnDefinitions.Add(new ColumnDefinition());
            var (icon, color, title, text) = does[i];
            var pillar = Ui.Rounded(Theme.Solid(Colors.White, 0.05), 14, Ui.V(6, Ui.H(8, Ui.IconTile(icon, color), Ui.Bold(title)), text));
            pillar.Padding = new Thickness(14);
            pillar.BorderThickness = new Thickness(1);
            pillar.BorderBrush = Theme.Solid(color, 0.25);
            four.Children.Add(pillar.At(0, i));
        }
        pillars = four;
        View = Ui.Page(
            Ui.PageHead(Ui.PageIcon(Glyph.Team), L("Studio"),
                Ui.Label(L("Een team van lokale modellen dat samen een project maakt, van elkaar leert en elkaars werk controleert."), 14, Theme.Secondary, wrap: true), help, team, add),
            new StudioStrip(app, () => app.Team.Projects.Any(app.Team.IsWorking)), pillars, startCard, projectsTitle, projects);
        app.Watch(View, Refresh);
        View.Loaded += (_, _) => app.Team.ReloadRoles();
    }

    private void Refresh()
    {
        var list = app.Team.Projects;
        faster.SetIfChanged(L($"{TeamStudio.Slots} agents schrijven tegelijk op één engine; het tweede model werkt ernaast."));
        add.Show(list.Count > 0);
        projectsTitle.Show(list.Count > 0);
        startCard.Show(showNew || list.Count == 0);
        start.Refresh();
        if (open is not { } o || list.All(p => p.Id != o)) open = list.Count > 0 ? list[0].Id : null;
        var now = string.Join(",", list.Select(p => p.Id));
        if (now != order)
        {
            order = now;
            projects.Children.Clear();
            foreach (var gone in cards.Keys.Except(list.Select(p => p.Id)).ToList()) cards.Remove(gone);
            foreach (var p in list)
            {
                var id = p.Id;
                if (!cards.TryGetValue(id, out var card)) cards[id] = card = new StudioProjectCard(app, id, () => { open = id; Refresh(); });
                projects.Children.Add(card);
            }
        }
        foreach (var p in list) cards[p.Id].Update(p, p.Id == open);
    }
}

/// <summary>A folder and what the team makes in it.</summary>
internal sealed class NewStudioProject
{
    private readonly AppState app;
    private readonly Action done;
    private readonly TextBox brief;
    private readonly TextBlock name = Ui.Bold("", 15), path = Ui.Caption(), missing = Ui.Caption(L("Download eerst een model onder Modellen."));
    private readonly TextBlock problem = Ui.Caption("", new SolidColorBrush(Theme.Amber), 13);
    private readonly StackPanel badges = Ui.H(8);
    private readonly Button go, choose;
    private readonly FontIcon folderIcon = Ui.Icon(Glyph.Folder, 24, new SolidColorBrush(Theme.Amber));
    private string? folder;
    private bool starting;
    private string shown = "";

    public FrameworkElement View { get; }

    public NewStudioProject(AppState app, Action done)
    {
        (this.app, this.done) = (app, done);
        brief = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 96, MaxHeight = 260,
            PlaceholderText = L("Beschrijf wat je wilt, zo precies als je kunt: wat het doet, voor wie, hoe het eruitziet."),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(brief, L("Wat maakt het team?"));
        ScrollViewer.SetVerticalScrollBarVisibility(brief, ScrollBarVisibility.Auto);
        brief.TextChanged += (_, _) => Refresh();
        choose = Ui.Btn(L("Kies map…"), Choose, Glyph.Folder);
        go = Ui.Btn(L("Start de studio"), () => _ = Start(), Glyph.Play, Theme.Accent);
        go.HorizontalAlignment = HorizontalAlignment.Right;
        var examples = new Grid { ColumnSpacing = 8 };
        foreach (var text in new[]
        {
            L("Een klein platformspel voor de Commodore 64 met een eigen held, drie levels en muziek."),
            L("Een website voor een bakkerij met een menukaart en een contactformulier."),
            L("Een Python-programma dat mijn foto's op datum in mappen sorteert, met tests."),
        })
        {
            var label = Ui.Label(text, 12, Theme.Secondary);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            var example = ChatUi.Plain(ChatUi.Capsule(label), () => brief.Text = text, text);
            example.HorizontalAlignment = HorizontalAlignment.Stretch;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(example, text);
            examples.ColumnDefinitions.Add(new ColumnDefinition());
            examples.Children.Add(example.At(0, examples.ColumnDefinitions.Count - 1));
        }
        problem.TextWrapping = TextWrapping.Wrap;
        View = Ui.V(14,
            Ui.Row("auto,*,auto", 12, folderIcon, Ui.V(2, name, path), choose),
            Ui.V(6, Ui.Bold(L("Wat maakt het team?"), 14), brief, examples),
            badges, problem, Ui.Row("*,auto", 12, missing, go));
        Refresh();
    }

    public void Refresh()
    {
        name.SetIfChanged(folder == null ? L("Kies een map voor het project") : Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)));
        path.SetIfChanged(folder ?? L("Een lege map voor iets nieuws, of een bestaand project om verder te bouwen."));
        bool ready = app.TestUrl != null || app.Host.SelectedModel is { } m && app.Host.Store.StatusOf(m.Id).IsComplete;
        missing.Show(!ready);
        problem.SetIfChanged(app.Team.Problem ?? "");
        problem.Show(app.Team.Problem != null);
        bool loading = starting || app.Team.Preparing;
        go.IsEnabled = ready && !loading && folder != null && brief.Text.Trim().Length > 0;
        var key = $"{app.TeamEngines.TeamModel}|{app.TeamEngines.ReviewModel}|{TeamStudio.Slots}|{Settings.Shared.StudioAutonomous}|{Settings.Shared.Language}";
        if (key == shown) return;
        shown = key;
        badges.Children.Clear();
        var team = app.TeamEngines.TeamModel is { Length: > 0 } t ? t : L("geen model");
        badges.Children.Add(Ui.Badge(L($"Team: {team}"), Glyph.Cpu, Theme.Accent));
        badges.Children.Add(Ui.Badge(app.TeamEngines.ReviewModel is { } second ? L($"Tweede: {second}") : L("Geen tweede model"), Glyph.Eye, Theme.Cyan));
        badges.Children.Add(Ui.Badge(L($"{TeamStudio.Slots} tegelijk"), Glyph.Bolt, Theme.Amber));
        if (Settings.Shared.StudioAutonomous) badges.Children.Add(Ui.Badge(L("Werkt door zonder te vragen"), Glyph.Done, Theme.Mint));
    }

    private void Choose()
    {
        try { folder = NativePickers.Folder(WinRT.Interop.WindowNative.GetWindowHandle(app.Window)) ?? folder; }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { App.Log(e); }
        Refresh();
    }

    /// <summary>A folder without the picker (UI checks).</summary>
    internal void Fill(string at, string text) { folder = at; brief.Text = text; Refresh(); }

    internal async Task Start()
    {
        if (folder is not { } at) return;
        starting = true;
        Refresh();
        Guid? id;
        try { id = await app.Team.StartAsync(at, brief.Text.Trim()); }
        finally { starting = false; }
        Refresh();
        if (id is not { } project) return;
        brief.Text = "";
        done();
        app.Open(project);
    }
}

/// <summary>A project: how far it is, the team and what everyone does now, the checks, the lessons, the rounds in git and the fixed check.</summary>
internal sealed partial class StudioProjectCard : Grid
{
    private readonly AppState app;
    private readonly Guid id;
    private readonly Border card;
    private readonly TextBlock title = Ui.Label("", 18, null, FontWeights.SemiBold, display: true), path = Ui.Caption(), progress = Ui.Bold("", 14);
    private readonly Border status = new(), failed = new();
    private readonly Button stop, go;
    private readonly StackPanel body = Ui.V(16), team = Ui.V(2), checks = Ui.V(6), lessons = Ui.V(6), rounds = Ui.V(6);
    private readonly Grid bar = new() { Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.Solid(Colors.White, 0.08) };
    private readonly TextBox check;
    private readonly Button saveCheck;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer timer;
    private StudioBoard board = StudioBoard.Empty;
    private string teamKey = "?", boardKey = "?", statusKey = "?", checkShown = "?";
    private string? folder;
    private bool expanded, loading;

    public StudioProjectCard(AppState app, Guid id, Action expand)
    {
        (this.app, this.id) = (app, id);
        var lead = Ui.Btn(L("Regisseur"), () => app.Open(id), Glyph.Chat);
        var show = Ui.IconBtn(Glyph.Folder, () => { if (folder != null) StudioLook.Open(folder); }, L("Toon in Verkenner"));
        stop = Ui.Btn(L("Stop alles"), () => app.Team.StopAll(id), Glyph.Stop, Theme.Red);
        go = Ui.Btn(L("Ga door"), () => _ = app.Team.ResumeAsync(id), Glyph.Play, Theme.Accent);
        path.TextTrimming = TextTrimming.CharacterEllipsis;
        path.TextWrapping = TextWrapping.NoWrap;
        path.VerticalAlignment = VerticalAlignment.Center;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var top = Ui.Row("auto,*,auto,auto,auto,auto", 10, Ui.IconTile(Glyph.Folder, Theme.Amber, 34), Ui.V(3, title, Ui.Row("auto,*", 8, status, path)), lead, show, stop, go);

        check = new TextBox { PlaceholderText = L("bijvoorbeeld .\\build.ps1 (anders zet de regisseur hem zelf)"), FontFamily = Theme.Mono };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(check, L("Vaste controle"));
        saveCheck = Ui.Btn(L("Bewaar"), SaveCheck);
        check.TextChanged += (_, _) => saveCheck.IsEnabled = check.Text.Trim() != (app.Team.CheckCommand(id) ?? "");
        check.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { SaveCheck(); e.Handled = true; } };
        var harness = Ui.Row("auto,auto,*,auto", 10, Ui.Icon(Glyph.Done, 16, new SolidColorBrush(Theme.Mint)), Ui.Bold(L("Vaste controle"), 14), check, saveCheck)
            .Tip(L("Een commando dat met 0 eindigt als het werk klopt. De harness draait het na elke agent die iets veranderde, en op elke poging."));

        var open = Ui.Btn(L("Open"), () => { if (folder != null) StudioLook.OpenLessons(StudioLessons.In(folder), L("Lessen van het team")); });
        open.Padding = new Thickness(10, 2, 10, 3);
        body.Children.Add(Ui.V(6, Ui.Row("*,auto", 8, progress, failed), bar));
        body.Children.Add(Pair(Part(L("Team"), Glyph.Team, team), Part(L("Klaar als"), Glyph.Steps, checks)));
        body.Children.Add(Pair(Part(L("Lessen"), Glyph.Learn, lessons, open), Part(L("Rondes"), Glyph.Clock, rounds)));
        body.Children.Add(harness);
        card = Ui.Card(Ui.V(16, top, body), glow: Theme.Violet);
        // a closed card opens where it is clicked
        card.Background ??= new SolidColorBrush(Colors.Transparent);
        card.Tapped += (_, _) => { if (!expanded) expand(); };
        Children.Add(card);

        timer = app.Ui.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(4);
        timer.Tick += (_, _) => _ = LoadBoard();
        Loaded += (_, _) => { if (expanded) { timer.Start(); _ = LoadBoard(); } };
        Unloaded += (_, _) => timer.Stop();
    }

    private static Grid Pair(UIElement a, UIElement b)
    {
        var g = Ui.Row("*,*", 16, a, b);
        foreach (var e in g.Children.OfType<FrameworkElement>()) e.VerticalAlignment = VerticalAlignment.Stretch;
        return g;
    }

    private static Border Part(string title, string icon, UIElement content, UIElement? right = null)
    {
        var head = Ui.Row("auto,*,auto", 6, Ui.Icon(icon, 12, Theme.Secondary), Ui.Label(title.ToUpper(AppLanguages.Current.Culture()), 11, Theme.Secondary, FontWeights.SemiBold), right);
        var b = Ui.Rounded(Theme.Solid(Colors.Black, 0.14), 12, Ui.V(8, head, content));
        b.Padding = new Thickness(12);
        return b;
    }

    private void SaveCheck()
    {
        app.Team.SetCheck(check.Text, id);
        saveCheck.IsEnabled = false;
    }

    /// <summary>The team writes its files all the time: the board follows them, off the UI thread.</summary>
    private async Task LoadBoard()
    {
        if (loading || folder is not { } at) return;
        loading = true;
        try { board = await Task.Run(() => StudioBoard.LoadAsync(at)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { App.Log(e); }
        finally { loading = false; }
        ShowBoard();
    }

    public void Update(Conversation project, bool open)
    {
        folder = project.Workspace;
        title.SetIfChanged(project.DisplayTitle);
        path.SetIfChanged(folder ?? "");
        var agents = app.Team.Agents(id);
        int busy = agents.Count(a => app.Chat.IsBusy(a.Id)) + (app.Chat.IsBusy(id) ? 1 : 0);
        bool waits = app.Chat.ApprovalFor(id) != null || agents.Any(a => app.Chat.ApprovalFor(a.Id) != null);
        bool done = busy == 0 && project.StudioDone == true;
        stop.Show(busy > 0);
        go.Show(busy == 0);
        go.IsEnabled = !app.Team.Preparing;
        var key = $"{waits}|{busy}|{done}";
        if (key != statusKey)
        {
            statusKey = key;
            status.Child = waits ? Ui.Badge(L("Wacht op jou"), Glyph.Warning, Theme.Amber) : busy > 0 ? Ui.Badge(L($"{busy} aan het werk"), Glyph.Bolt, Theme.Accent)
                : done ? Ui.Badge(L("Klaar"), Glyph.Done, Theme.Mint) : Ui.Badge(L("Gepauzeerd"), Glyph.Pause);
            card.BorderBrush = Ui.CardEdge(busy > 0 ? Theme.Accent : done ? Theme.Mint : Theme.Violet);
        }
        body.Show(open);
        if (open != expanded)
        {
            expanded = open;
            if (!open) timer.Stop();
            else if (IsLoaded) { timer.Start(); _ = LoadBoard(); }
        }
        if (!open) return;
        var command = project.StudioCheck ?? "";
        if (command != checkShown)
        {
            checkShown = command;
            check.Text = command;
            saveCheck.IsEnabled = false;
        }
        UpdateTeam(project, agents);
        ShowBoard();
    }

    private void UpdateTeam(Conversation project, IReadOnlyList<Conversation> agents)
    {
        var all = agents.Prepend(project).Select(c => (C: c, Now: StudioLook.Now(app, c), Busy: app.Chat.IsBusy(c.Id), Asks: app.Chat.ApprovalFor(c.Id) != null,
                                                      Failed: c.Messages.LastOrDefault()?.Error != null, Model: app.Team.ModelNameOf(c))).ToList();
        var key = string.Join("|", all.Select(a => $"{a.C.Id}{a.Now}{a.Busy}{a.Asks}{a.Failed}{a.Model}{a.C.StudioAttempt}{a.C.StudioOutcome}"));
        if (key == teamKey) return;
        teamKey = key;
        team.Children.Clear();
        foreach (var a in all)
        {
            var c = a.C;
            var name = c.StudioLead == null ? L("Regisseur") : c.StudioAgent ?? "";
            var what = Ui.Caption(a.Now);
            what.TextWrapping = TextWrapping.NoWrap;
            what.TextTrimming = TextTrimming.CharacterEllipsis;
            var line = Ui.H(6, Ui.Bold(name, 14));
            foreach (var mark in StudioLook.Marks(c)) line.Children.Add(mark);
            FrameworkElement state = a.Asks ? Ui.Icon(Glyph.Warning, 13, Theme.Solid(Theme.Amber)).Tip(L("Wacht op jouw goedkeuring"))
                : a.Busy ? new Spinner(13) : a.Failed ? Ui.Icon(Glyph.Error, 13, Theme.Solid(Theme.Red)) : Ui.Icon(Glyph.CircleDone, 13, Theme.Solid(Theme.Mint, 0.8));
            var model = Ui.Label(a.Model, 11, Theme.Secondary);
            model.TextTrimming = TextTrimming.CharacterEllipsis;
            model.MaxWidth = 130;
            var row = ChatUi.Plain(Ui.Row("auto,*,auto,16", 10, Ui.IconTile(StudioLook.Icon(c.StudioRole), StudioLook.Tint(c.StudioRole), 26), Ui.V(1, line, what), model, state),
                () => app.Open(c.Id), a.Now);
            row.Padding = new Thickness(6, 5, 6, 5);
            row.CornerRadius = new CornerRadius(8);
            row.HorizontalAlignment = HorizontalAlignment.Stretch;
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            if (a.Busy) row.Background = Theme.Solid(Theme.Accent, 0.08);
            if (c.StudioOutcome == "dropped") row.Opacity = 0.55;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, name);
            team.Children.Add(row);
        }
        if (agents.Count == 0) team.Children.Add(Ui.Caption(L("De regisseur zet zo de eerste agents aan het werk.")));
    }

    private void ShowBoard()
    {
        var b = board;
        var key = $"{Settings.Shared.Language}|" + string.Join("|", b.Checks.Select(c => $"{c.Id}{c.Text}{c.Passed}")) + "#" + string.Join("|", b.Lessons) + "#" + string.Join("|", b.Commits.Select(c => c.Id + Sidebar.Ago(c.At)));
        if (key == boardKey) return;
        boardKey = key;

        progress.Text = b.Checks.Count == 0 ? L("Nog geen controles: de ontwerper zet ze in DESIGN.md onder \"Klaar als\".") : L($"{b.Passed} van {b.Checks.Count} controles geslaagd");
        failed.Child = b.Failed > 0 ? Ui.Badge(L($"{b.Failed} mislukt"), Glyph.Close, Theme.Red) : null;
        bar.Children.Clear();
        bar.ColumnDefinitions.Clear();
        void Share(int count, Brush? fill)
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(count, GridUnitType.Star) });
            if (fill != null) bar.Children.Add(new Border { Background = fill }.At(0, bar.ColumnDefinitions.Count - 1));
        }
        Share(b.Passed, new SolidColorBrush(Theme.Mint));
        Share(b.Failed, Theme.Solid(Theme.Red, 0.7));
        Share(Math.Max(b.Checks.Count - b.Passed - b.Failed, b.Checks.Count == 0 ? 1 : 0), null);

        checks.Children.Clear();
        if (b.Checks.Count == 0) checks.Children.Add(Ui.Caption(L("Komt in DESIGN.md; de tester vult de uitslag in TESTREPORT.md in.")));
        foreach (var c in b.Checks)
        {
            var text = Ui.Label(c.Text, 12, null, wrap: true);
            text.MaxLines = 2;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            checks.Children.Add(Ui.Row("16,auto,*", 6,
                Ui.Icon(c.Passed == true ? Glyph.CircleDone : c.Passed == false ? Glyph.Error : Glyph.Circle, 12, c.Passed == true ? Theme.Solid(Theme.Mint) : c.Passed == false ? Theme.Solid(Theme.Red) : Theme.Secondary),
                Ui.Label($"{c.Id}.", 12, Theme.Secondary), text.Tip(c.Text)));
        }

        lessons.Children.Clear();
        if (b.Lessons.Count == 0) lessons.Children.Add(Ui.Caption(L("Nog geen lessen. Een agent die een fout vindt, legt hem hier vast voor de rest van het team.")));
        foreach (var l in b.Lessons.TakeLast(6))
        {
            var text = Ui.Label(l, 12, null, wrap: true);
            text.MaxLines = 3;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            lessons.Children.Add(Ui.Row("16,*", 6, Ui.Icon(Glyph.Lightbulb, 12, Theme.Solid(Theme.Violet)), text.Tip(l)));
        }
        if (b.Lessons.Count > 6) lessons.Children.Add(Ui.Caption(L($"en nog {b.Lessons.Count - 6}")));

        rounds.Children.Clear();
        if (b.Commits.Count == 0) rounds.Children.Add(Ui.Caption(L("Elke ronde die bouwt en getest is, legt de regisseur vast in git.")));
        foreach (var c in b.Commits.Take(6))
        {
            var subject = Ui.Label(c.Subject, 12);
            subject.TextTrimming = TextTrimming.CharacterEllipsis;
            rounds.Children.Add(Ui.Row("auto,*,auto", 8, Ui.Label(c.Id, 12, Theme.Solid(Theme.Cyan), mono: true), subject.Tip(c.Subject), Ui.Label(Sidebar.Ago(c.At), 11, Theme.Secondary)));
        }
    }
}

/// <summary>While the Studio's engines load: which model, how far, and that the team waits for it. The team's model loads first and the
/// second one after it; without this the Studio looked idle for minutes.</summary>
internal sealed partial class StudioStrip : Grid
{
    private readonly AppState app;
    private readonly Func<bool> busy;
    private readonly StackPanel rows = Ui.V(6);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(0.5) };

    /// <param name="busy">The project on screen works: its second model is wanted now, also once the team's model is there.</param>
    public StudioStrip(AppState app, Func<bool> busy)
    {
        (this.app, this.busy) = (app, busy);
        var box = Ui.Rounded(Theme.Solid(Theme.Amber, 0.08), 10, rows);
        box.Padding = new Thickness(12, 8, 12, 8);
        Children.Add(box);
        Visibility = Visibility.Collapsed;
        timer.Tick += (_, _) => Update();
        Loaded += (_, _) => { Update(); timer.Start(); };
        Unloaded += (_, _) => timer.Stop();
    }

    public void Update()
    {
        var found = new List<(string Label, IEngine? Engine, string Note)>();
        var state = app.EngineState;
        bool teamLoads = state.Status == EngineStatus.Starting;
        if (teamLoads) found.Add((L($"Teammodel {app.TeamEngines.TeamModel} laden"), app.Host.Engine, state.Message));
        if (app.TestUrl == null && app.TeamEngines.Review is { } m)
        {
            var second = app.TeamEngines.Second;
            var s = second?.Model?.Id == m.Id ? second.State : EngineState.Stopped;
            if (s.Status == EngineStatus.Starting) found.Add((L($"Tweede model {m.Name} laden"), second, s.Message));
            // say that it comes, so a still Studio is not mistaken for a stuck one
            else if (!s.IsRunning && (app.Team.Preparing || teamLoads && busy())) found.Add((L($"Tweede model {m.Name} laden"), null, teamLoads ? L("na het teammodel") : L("start zo")));
        }
        this.Show(found.Count > 0);
        while (rows.Children.Count > found.Count) rows.Children.RemoveAt(rows.Children.Count - 1);
        while (rows.Children.Count < found.Count) rows.Children.Add(new Line());
        for (int i = 0; i < found.Count; i++) ((Line)rows.Children[i]).Set(found[i].Label, found[i].Engine, found[i].Note);
    }

    private sealed partial class Line : Grid
    {
        private readonly TextBlock label = Ui.Label("", 12, null, FontWeights.Medium), left = Ui.Label("", 11, Theme.Secondary), note = Ui.Label("", 11, Theme.Secondary);
        private readonly ProgressBar progress = new() { Maximum = 1, Foreground = new SolidColorBrush(Theme.Amber) };
        private readonly FontIcon waits = Ui.Icon(Glyph.Hourglass, 12, Theme.Secondary);
        private readonly Spinner turns = new(13);

        public Line()
        {
            note.TextTrimming = TextTrimming.CharacterEllipsis;
            Children.Add(Ui.Row("16,*", 8, new Grid { Children = { turns, waits } }, Ui.V(3, Ui.Row("*,auto", 8, label, left), progress, note)));
        }

        public void Set(string what, IEngine? engine, string says)
        {
            label.SetIfChanged(what);
            note.SetIfChanged(says);
            note.Show(says.Length > 0);
            turns.Show(engine != null);
            waits.Show(engine == null);
            progress.Show(engine != null);
            left.Show(engine != null);
            if (engine == null) return;
            double part = engine.LoadProgress;
            if (Math.Abs(progress.Value - part) > 0.002) progress.Value = part;
            int percent = (int)Math.Round(part * 100);
            left.SetIfChanged((engine as EngineBase)?.SecondsLeft is int n and > 0 ? L($"{percent}% · nog ongeveer {n} s") : $"{percent}%");
        }
    }
}

/// <summary>Above a Studio conversation: that this is not an ordinary chat but the director or one of its agents, on which model, in which
/// project.</summary>
internal sealed partial class StudioChatBar : Grid
{
    private readonly AppState app;
    private readonly StudioStrip strip;
    private readonly Border host = new();
    private readonly TextBlock problem = Ui.Caption("", new SolidColorBrush(Theme.Amber), 13);
    private Guid? lead;
    private string key = "";

    public StudioChatBar(AppState app)
    {
        this.app = app;
        strip = new StudioStrip(app, () => lead is { } id && app.Chat.IsBusy(id));
        Padding = new Thickness(20, 8, 20, 8);
        BorderThickness = new Thickness(0, 0, 0, 1);
        BorderBrush = Theme.Hairline;
        Visibility = Visibility.Collapsed;
        Children.Add(Ui.V(8, host, strip, problem));
    }

    public void Update(Conversation? c)
    {
        this.Show(c?.StudioRole != null);
        if (c?.StudioRole == null) return;
        lead = c.StudioLead ?? c.Id;
        problem.SetIfChanged(app.Team.Problem ?? "");
        problem.Show(app.Team.Problem != null);
        var model = app.Team.ModelNameOf(c);
        var now = $"{c.Id}|{c.StudioAttempt}|{c.StudioOutcome}|{model}|{app.Team.RoleTitle(c.StudioRole)}|{Settings.Shared.Language}";
        if (now == key) return;
        key = now;
        bool leads = c.StudioLead == null;
        var tint = StudioLook.Tint(c.StudioRole);
        Background = Theme.Solid(tint, 0.07);
        var name = Ui.H(6, Ui.Bold(leads ? L("Regisseur") : c.StudioAgent ?? app.Team.RoleTitle(c.StudioRole), 14));
        if (!leads) name.Children.Add(Ui.Label(app.Team.RoleTitle(c.StudioRole), 12, Theme.Secondary));
        foreach (var mark in StudioLook.Marks(c)) name.Children.Add(mark);
        var folder = (leads ? c : app.Store.Find(c.StudioLead!.Value))?.Workspace ?? c.Workspace ?? "";
        var project = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        var toLead = leads ? null : Ui.Btn(L("Regisseur"), () => app.Open(c.StudioLead!.Value), Glyph.Megaphone).Tip(L("Naar het gesprek van de regisseur"));
        var overview = Ui.Btn(L("Studio"), () => app.Pane = new Pane(PaneKind.Studio), Glyph.Team).Tip(L("Het overzicht van het project: team, controles, lessen en rondes"));
        var badge = Ui.Badge(model, Glyph.Cpu, tint);
        badge.VerticalAlignment = VerticalAlignment.Center;
        host.Child = Ui.Row("auto,*,auto,auto,auto", 10, Ui.IconTile(StudioLook.Icon(c.StudioRole), tint, 28), Ui.V(1, name, Ui.Caption(L($"Studio-project {project}"))), badge, toLead, overview);
    }
}

/// <summary>Who does what, on which model, and how many at the same time.</summary>
internal static class StudioTeamDialog
{
    public static async Task Show(AppState app)
    {
        app.Team.ReloadRoles();
        var s = Settings.Shared;
        var engines = app.TeamEngines;
        var store = app.Host.Store;
        var downloaded = store.Catalog.Models.Where(m => store.StatusOf(m.Id).IsComplete).ToList();
        bool working = app.Team.Projects.Any(app.Team.IsWorking);

        // the team's model is the app's chat model: choosing it here is the same as under Modellen
        var teams = downloaded.Select(m => (m.Name, m.Id)).ToList();
        if (teams.All(t => t.Id != app.Host.SelectedModelId)) teams.Insert(0, (L("Kies een model"), app.Host.SelectedModelId));
        var team = SettingsDialog.Pick(teams, app.Host.SelectedModelId, app.Select);
        team.IsEnabled = !working;
        var second = new ContentControl { Content = Ui.Caption(L("Kijkt welke modellen ernaast passen…")) };
        async void Fill()
        {
            // reads the models' headers
            var fits = await Task.Run(() => engines.ReviewChoices(app.Team.ReviewSlots));
            var choices = fits.Select(m => (m.Name, m.Id)).Prepend((L("Geen"), "")).ToList();
            if (s.StudioReviewModel is { Length: > 0 } chosen && choices.All(c => c.Item2 != chosen)) s.StudioReviewModel = "";
            var pick = SettingsDialog.Pick(choices, s.StudioReviewModel, v => { s.StudioReviewModel = v; app.Notify(); });
            pick.IsEnabled = !working;
            second.Content = pick;
        }
        Fill();
        var slots = SettingsDialog.Pick(Enumerable.Range(2, 5).Select(n => (n.ToString(AppLanguages.Current.Culture()), n)), TeamStudio.Slots, n => { TeamStudio.Slots = n; app.Notify(); });
        var roles = new List<UIElement>();
        foreach (var r in app.Team.Roles)
        {
            var pick = SettingsDialog.Pick([(L("Teammodel"), "team"), (engines.Review == null ? L("Tweede model (niet gekozen)") : L("Tweede model"), "review")], r.Model, m => app.Team.SetModel(r.Id, m));
            pick.VerticalAlignment = VerticalAlignment.Center;
            roles.Add(Ui.Row("auto,*,auto", 10, Ui.IconTile(StudioLook.Icon(r.Id), StudioLook.Tint(r.Id)), Ui.V(1, Ui.Label(r.Title, 14), Ui.Caption(r.Summary)), pick));
        }
        var edit = Ui.Btn(L("Rollen bewerken…"), () => StudioLook.Open(Paths.StudioRoles), Glyph.Folder);
        edit.HorizontalAlignment = HorizontalAlignment.Left;
        roles.Add(edit);
        int known = StudioLessons.Read(StudioLessons.Global).Count;
        var lessons = Ui.Btn(L("Open"), () => StudioLook.OpenLessons(StudioLessons.Global, L("Lessen van de Studio (elk project)")), Glyph.Learn);

        var body = Ui.V(16,
            Ui.Caption(L("Wie wat doet, op welk model, en hoeveel tegelijk."), null, 13),
            SettingsDialog.Section(L("Modellen"),
                SettingsDialog.Row(L("Teammodel"), team), SettingsDialog.Row(L("Tweede model"), second),
                SettingsDialog.Row(L("Beeldmodel"), Ui.Label(engines.ImageModel ?? L("Geen: download er een onder Modellen"), 14, engines.ImageModel == null ? Theme.Secondary : null)),
                SettingsDialog.Row(L("Tegelijk aan het werk"), slots),
                SettingsDialog.Toggle(L("Agents werken zonder te vragen in de projectmap"), s.StudioAutonomous, v => { s.StudioAutonomous = v; app.Notify(); }),
                SettingsDialog.Note(L("Aan: schrijven en opdrachten draaien in de projectmap gaan zonder kaart, zodat het team doorwerkt als je weg bent (wat je onder Instellingen → Werkmap verbiedt, blijft verboden). Uit: elke agent vraagt het jou op een kaart.")),
                SettingsDialog.Note(L("Het teammodel is ook het model van de chat; daarop werken meerdere agents tegelijk. Het tweede model draait ernaast en maakt andere fouten: goed voor het ontwerp, de review en de tweede poging van een lastige stap. Past het niet op de videokaart, dan rekent het op de processor.") + " "
                    + L("Met het beeldmodel tekenen de agents figuren en sprites; de app maakt er zelf een sprite van."))),
            SettingsDialog.Section(L("Rollen"), [.. roles]),
            SettingsDialog.Section(L($"Lessen voor elk project ({known})"),
                Ui.Row("*,auto", 12, Ui.Caption(L("Lessen die voor elk project gelden: een valkuil van een taal of gereedschap. De regisseur en de agents vullen ze aan.")), lessons)));
        body.Width = 600;
        body.Margin = new Thickness(0, 0, 14, 0);
        var dialog = Ui.Dialog(app);
        dialog.Title = L("Team en modellen");
        dialog.Content = new ScrollViewer { Content = body, MaxHeight = 600, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        dialog.CloseButtonText = L("Klaar");
        dialog.Resources["ContentDialogMaxWidth"] = 700.0;
        dialog.Resources["ContentDialogMaxHeight"] = 840.0;
        await dialog.ShowAsync();
    }
}
