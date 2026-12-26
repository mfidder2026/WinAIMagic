using System.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using WinAIMagic.Core.Support;
using WinAIMagic.Engine;
using static WinAIMagic.Core.Support.Lang;
using Color = Windows.UI.Color;

namespace WinAIMagic.App.Views;

/// <summary>Logboek: what goes wrong now, in words, and the logs of the engines and the app, a line at a time with an icon per kind.
/// The log on screen follows the file while the engine writes it.</summary>
public sealed class LogPage : IPage
{
    /// <summary>The rows on screen; the file can be opened for the rest.</summary>
    private const int MaxRows = 500;

    private sealed record Source(string Id, string Title, string Icon, string File);

    public FrameworkElement View { get; }
    private readonly AppState app;
    private readonly TextBlock summary = Ui.Label("", 14, Theme.Secondary, wrap: true);
    private readonly StackPanel problems = Ui.V(0);
    private readonly Border problemCard;
    /// <summary>The card's head follows what is wrong: a red cross, an orange triangle, or the green bolt when all is well.</summary>
    private readonly StackPanel problemHead = Ui.H(8);
    private readonly StackPanel tabs = Ui.H(6);
    private readonly TextBlock path = Ui.Label("", 12, Theme.Tertiary, mono: true, select: true);
    private readonly StackPanel counts = Ui.H(8);
    private readonly StackPanel rows = Ui.V(1);
    private readonly TextBlock nothing = Ui.Caption("", size: 13);
    private readonly ScrollViewer scroller;
    /// <summary>The log of the run before this one, where the engine kept it: a failure is still there after a new start.</summary>
    private readonly CheckBox runBefore = new() { Content = L("Vorige keer"), MinWidth = 0 };
    private readonly TextBlock saved = Ui.Caption("", size: 13);
    private readonly CheckBox onlyProblems = new() { Content = L("Alleen fouten en waarschuwingen"), MinWidth = 0 };
    private readonly List<string> lines = [];
    /// <summary>The errors per log, counted off this thread and only over what is new: a running engine writes all the time.</summary>
    private readonly Dictionary<string, int> errorsIn = [];
    private readonly Dictionary<string, LogFollower> counters = [];
    private bool counting;
    private string problemKey = "", tabKey = "", sourceId = "engine";
    private LogFollower? follower;
    private EngineStatus engineWas = EngineStatus.Stopped;
    private bool atEnd = true;

    public LogPage(AppState app)
    {
        this.app = app;
        problemCard = Ui.Card(Ui.V(12, problemHead, problems));

        var refresh = Ui.Btn(L("Vernieuwen"), () => Open(sourceId), Glyph.Refresh);
        var save = Ui.Btn(L("Bewaar alle logs…"), SaveAll, Glyph.Zip);
        var folder = Ui.Btn(L("Open map"), () => Shell("explorer.exe", $"\"{Paths.AppData}\""), Glyph.Folder);
        onlyProblems.Checked += (_, _) => Render();
        onlyProblems.Unchecked += (_, _) => Render();
        runBefore.Click += (_, _) => Open(sourceId);
        runBefore.Tip(L("Het logbestand van de vorige keer dat dit onderdeel draaide"));
        saved.Show(false);
        var copy = Ui.IconBtn(Glyph.Copy, () => Ui.Copy(string.Join(Environment.NewLine, Visible())), L("Kopieer de regels"));
        var openFile = Ui.IconBtn(Glyph.Document, () => { if (Current() is { } s && File.Exists(Shown(s))) Shell(Shown(s), null); }, L("Open het bestand"));

        scroller = new ScrollViewer
        {
            Content = Ui.V(0, nothing, rows), Height = 460, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            ZoomMode = ZoomMode.Disabled, Padding = new Thickness(6, 6, 14, 6),
        };
        nothing.Margin = new Thickness(10);
        scroller.ViewChanged += (_, e) => { if (!e.IsIntermediate) atEnd = scroller.VerticalOffset >= scroller.ScrollableHeight - 24; };
        var box = Ui.Rounded(Theme.Solid(Colors.Black, 0.32), 10, scroller);

        var head = Ui.Row("*,auto,auto,auto,auto", 8, Ui.V(2, counts, path), runBefore, onlyProblems, copy, openFile);
        var logCard = Ui.Card(Ui.V(12, new ScrollViewer
        {
            Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Auto, VerticalScrollMode = ScrollMode.Disabled, Padding = new Thickness(0, 0, 0, 4),
        }, head, box), L("Logbestanden"), Glyph.Document, Theme.Accent);

        View = Ui.Page(Ui.PageHead(Ui.PageIcon(Glyph.Log), L("Logboek"), Ui.V(4, summary, saved), refresh, folder, save), problemCard, logCard);
        app.Watch(View, Update);
        app.WatchSamples(View, Follow);
        View.Loaded += (_, _) => { if (follower == null) Open(sourceId); };
    }

    private static List<Source> Sources() =>
    [
        new("engine", L("Model"), Glyph.Models, Paths.EngineLog),
        new("fast", L("Snel model"), Glyph.Fast, Paths.EngineFastLog),
        new("studio", L("Tweede model (Studio)"), Glyph.Team, Paths.EngineStudioLog),
        new("image", L("Beeld"), Glyph.Image, Paths.ImageLog),
        new("speech", L("Spraak"), Glyph.Mic, Paths.SpeechLog),
        new("app", L("App"), Glyph.Gears, Paths.AppLog),
        // the whole text of what went wrong inside the app, for whoever has to repair it
        new("crash", L("App, details"), Glyph.Bullets, Paths.CrashLog),
    ];

    private Source? Current() => Sources().FirstOrDefault(s => s.Id == sourceId);

    private static string Before(Source s) => System.IO.Path.ChangeExtension(s.File, ".previous.log");
    private string Shown(Source s) => runBefore.IsChecked == true && File.Exists(Before(s)) ? Before(s) : s.File;

    private static LogKind Kind(string source, string line) => source == "app" ? LogLine.KindOfApp(line) : LogLine.Kind(line);
    private LogKind Kind(string line) => Kind(sourceId, line);

    /// <summary>All logs in one zip where the user wants it, with the app's version and Windows', to send along with a problem.</summary>
    internal void SaveAll()
    {
        if (NativePickers.Save(WinRT.Interop.WindowNative.GetWindowHandle(app.Window), $"WinAIMagic-logs-{DateTime.Now:yyyy-MM-dd}.zip", ".zip") is not { } zip) return;
        var texts = app.Connectors.Servers.Select(c => ($"connector-{c.Name}.log", app.Connectors.LogOf(c.Name))).Where(t => t.Item2.Length > 0)
            .Prepend(("about.txt", AppState.About));
        var problem = AppLog.SaveAll(zip, texts);
        saved.Text = problem == null ? L("Bewaard") + ": " + zip : L("Bewaren mislukt") + ": " + problem;
        saved.Foreground = problem == null ? Theme.Secondary : Theme.Solid(Theme.Pink);
        saved.Show(true);
        if (problem == null) DocUi.Reveal(zip);
    }

    /// <summary>A file in its own program, or the folder in Explorer: what the user clicked, nothing else.</summary>
    private static void Shell(string file, string? args)
    {
        try { Process.Start(new ProcessStartInfo(file, args ?? "") { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { App.Log(e); }
    }

    /// <summary>The engines' states changed: what goes wrong now, and the tabs.</summary>
    private void Update()
    {
        UpdateProblems();
        UpdateTabs();
    }

    // MARK: - what goes wrong now

    private void UpdateProblems()
    {
        var host = app.Host;
        var found = new List<(string Icon, Color Color, string Title, string Detail, Func<UIElement>? Action)>();
        foreach (var (model, message) in app.FailedEngines())
            found.Add((Glyph.Error, Theme.Pink, L($"{model} startte niet"), message, model == app.FailedChatModel ? () => Ui.Btn(L("Opnieuw"), Retry, Glyph.Refresh) : null));
        if (host.Images.Error is { Length: > 0 } image) found.Add((Glyph.Error, Theme.Pink, L("Beeld"), image, null));
        if (Speech.Shared.Problem is { Length: > 0 } speech) found.Add((Glyph.Warning, Theme.Amber, L("Spraak"), speech, null));
        if (!app.EngineState.IsActive && host.SelectedModel is { } chosen && !host.CanStart && host.WhyNotStartable is { } why)
            found.Add((Glyph.Warning, Theme.Amber, L($"{chosen.ShortName} kan nog niet starten"), why, null));
        // the engine the app chose, and what it passed over: an NVIDIA card without the NVIDIA pack runs in the limited mode
        var choice = host.Choice;
        bool noPack = choice.PackMissing;
        // no engine at all: even the last in the chain is missing from the installation
        bool none = choice.Backend.Unavailable != null;
        int trouble = found.Count;
        found.Add((none ? Glyph.Error : noPack ? Glyph.Warning : Glyph.Info, none ? Theme.Pink : noPack ? Theme.Amber : Theme.Accent, L("Engine"), choice.Reason,
            none || noPack ? () => Ui.Btn(L("Naar Systeem"), () => app.Pane = new Pane(PaneKind.System), Glyph.System) : null));
        if (none || noPack) trouble++;

        summary.SetIfChanged(trouble > 0 ? L("Er gaat iets mis. Hieronder staat wat en waarom, en de logbestanden met de details.")
            : L("Alles draait zoals het hoort. Hieronder staan de logbestanden van de engines en de app."));
        var (glyph, glow) = found.Any(f => f.Color == Theme.Pink) ? (Glyph.Error, Theme.Pink) : trouble > 0 ? (Glyph.Warning, Theme.Amber) : (Glyph.Bolt, Theme.Mint);

        var key = string.Join("|", found.Select(f => f.Title + f.Detail)) + glyph + Settings.Shared.Language;
        if (key == problemKey) return;
        problemKey = key;
        problemCard.BorderBrush = Ui.CardEdge(glow);
        problemCard.Background = Ui.CardFill(glow);
        problemHead.Children.Clear();
        problemHead.Children.Add(Ui.IconTile(glyph, glow));
        problemHead.Children.Add(Ui.Label(L("Nu"), 15, null, FontWeights.SemiBold, display: true));
        problems.Children.Clear();
        if (trouble == 0)
        {
            problems.Children.Add(ProblemRow(Glyph.Done, Theme.Mint, L("Geen fouten"), L("Geen engine is vastgelopen en elk model dat klaarstaat kan starten."), null));
            problems.Children.Add(Ui.Divider());
        }
        for (int i = 0; i < found.Count; i++)
        {
            if (i > 0) problems.Children.Add(Ui.Divider());
            var f = found[i];
            problems.Children.Add(ProblemRow(f.Icon, f.Color, f.Title, f.Detail, f.Action?.Invoke()));
        }
    }

    private void Retry()
    {
        app.StartEngine();
        if (sourceId == "engine") follower?.Restart();
    }

    private static FrameworkElement ProblemRow(string icon, Color color, string title, string detail, UIElement? action)
    {
        var tile = Ui.IconTile(icon, color, 28);
        tile.VerticalAlignment = VerticalAlignment.Top;
        var text = Ui.Label(detail, 13, Theme.Secondary, wrap: true, select: true);
        var copy = Ui.IconBtn(Glyph.Copy, () => Ui.Copy(title + Environment.NewLine + detail), L("Kopieer de melding"));
        copy.VerticalAlignment = VerticalAlignment.Top;
        var right = Ui.H(4, action, copy);
        right.VerticalAlignment = VerticalAlignment.Top;
        var row = Ui.Row("auto,*,auto", 12, tile, Ui.V(3, Ui.Bold(title, 14, Theme.Solid(color == Theme.Accent || color == Theme.Mint ? Colors.White : color)), text), right);
        row.Padding = new Thickness(0, 10, 0, 10);
        return row;
    }

    // MARK: - the logs

    private void UpdateTabs()
    {
        var sources = Sources();
        var key = sourceId + "|" + string.Join("|", sources.Select(s => s.Id + errorsIn.GetValueOrDefault(s.File) + File.Exists(s.File))) + Settings.Shared.Language;
        if (key == tabKey) return;
        tabKey = key;
        tabs.Children.Clear();
        foreach (var s in sources) tabs.Children.Add(Tab(s));
    }

    /// <summary>The errors in each log: its end at first, then what came after it. One count at a time.</summary>
    private async void Count()
    {
        if (counting) return;
        counting = true;
        try
        {
            var sources = Sources();
            var found = await Task.Run(() => sources.Select(s =>
            {
                if (!counters.TryGetValue(s.File, out var c)) counters[s.File] = c = new LogFollower(s.File);
                var (reset, added) = c.Poll();
                return (s.File, reset, Errors: added.Count(l => Kind(s.Id, l) == LogKind.Error));
            }).ToList());
            foreach (var (file, reset, errors) in found) errorsIn[file] = (reset ? 0 : errorsIn.GetValueOrDefault(file)) + errors;
            UpdateTabs();
        }
        catch (Exception e) { App.Log(e); }
        finally { counting = false; }
    }

    private Button Tab(Source s)
    {
        bool on = s.Id == sourceId, there = File.Exists(s.File);
        int errors = errorsIn.GetValueOrDefault(s.File);
        var content = Ui.H(7, Ui.Icon(s.Icon, 13, on ? Theme.Solid(Theme.Rgb(0x9F, 0xB1, 0xFF)) : Theme.Secondary), Ui.Label(s.Title, 13, on ? Theme.Primary : Theme.Secondary));
        if (errors > 0) content.Children.Add(Ui.Badge(errors.ToString(AppLanguages.Current.Culture()), Glyph.Error, Theme.Pink));
        var b = new Button
        {
            Content = content, CornerRadius = new CornerRadius(9), Padding = new Thickness(11, 5, 11, 5), Opacity = there || on ? 1 : 0.55,
            Background = on ? Theme.Solid(Theme.Accent, 0.24) : Theme.Solid(Colors.White, 0.04), BorderThickness = new Thickness(1),
            BorderBrush = on ? Theme.Solid(Theme.Accent, 0.5) : Theme.Hairline,
        };
        b.Tip(there ? s.File : L("Nog geen logbestand: dit onderdeel heeft nog niet gedraaid."));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, s.Title);
        b.Click += (_, _) => Open(s.Id);
        return b;
    }

    /// <summary>A log from its end again: another tab, Vernieuwen, or the engine starting anew.</summary>
    internal void Open(string id)
    {
        sourceId = id;
        var s = Current() ?? Sources()[0];
        runBefore.Show(File.Exists(Before(s)));
        follower = new LogFollower(Shown(s));
        lines.Clear();
        path.SetIfChanged(Shown(s));
        atEnd = true;
        tabKey = "";
        UpdateTabs();
        Follow();
        Render();
    }

    /// <summary>At every sample: what the file got since, added at the bottom.</summary>
    private void Follow()
    {
        if (follower == null) return;
        Count();
        // the engine writes its log anew at every start
        var status = app.EngineState.Status;
        if (sourceId == "engine" && status == EngineStatus.Starting && engineWas != EngineStatus.Starting) follower.Restart();
        engineWas = status;
        var (reset, added) = follower.Poll();
        if (!reset && added.Count == 0) return;
        if (reset) lines.Clear();
        lines.AddRange(added);
        if (lines.Count > 4 * MaxRows) lines.RemoveRange(0, lines.Count - 4 * MaxRows);
        if (reset) Render();
        else Append(added);
    }

    private IEnumerable<string> Visible() => (onlyProblems.IsChecked == true
        ? lines.Where(l => Kind(l) is LogKind.Error or LogKind.Warning) : lines).TakeLast(MaxRows);

    private void Render()
    {
        rows.Children.Clear();
        foreach (var l in Visible()) rows.Children.Add(Row(l));
        ShowCounts();
        ScrollToEnd();
    }

    private void Append(List<string> added)
    {
        foreach (var l in added)
            if (onlyProblems.IsChecked != true || Kind(l) is LogKind.Error or LogKind.Warning) rows.Children.Add(Row(l));
        while (rows.Children.Count > MaxRows) rows.Children.RemoveAt(0);
        ShowCounts();
        if (atEnd) ScrollToEnd();
    }

    private void ScrollToEnd()
    {
        scroller.UpdateLayout();
        scroller.ChangeView(null, scroller.ScrollableHeight, null, true);
        atEnd = true;
    }

    private void ShowCounts()
    {
        int errors = lines.Count(l => Kind(l) == LogKind.Error), warnings = lines.Count(l => Kind(l) == LogKind.Warning);
        var culture = AppLanguages.Current.Culture();
        counts.Children.Clear();
        counts.Children.Add(Ui.Badge(L($"Fouten: {errors.ToString(culture)}"), Glyph.Error, errors > 0 ? Theme.Pink : null));
        counts.Children.Add(Ui.Badge(L($"Waarschuwingen: {warnings.ToString(culture)}"), Glyph.Warning, warnings > 0 ? Theme.Amber : null));
        counts.Children.Add(Ui.Badge(L($"Regels: {lines.Count.ToString(culture)}"), Glyph.Bullets));
        var s = Current();
        bool there = s != null && File.Exists(s.File);
        nothing.SetIfChanged(!there ? L("Nog geen logbestand: dit onderdeel heeft nog niet gedraaid.")
            : rows.Children.Count == 0 ? (onlyProblems.IsChecked == true ? L("Geen fouten of waarschuwingen in dit logbestand.") : L("Het logbestand is leeg."))
            : lines.Count > MaxRows && onlyProblems.IsChecked != true ? L($"De laatste {MaxRows} regels. Het hele bestand opent met de knop rechtsboven.") : "");
        nothing.Show(nothing.Text.Length > 0);
    }

    /// <summary>A line: an icon per kind, errors on a red band, the rest dimmer the less it matters.</summary>
    private FrameworkElement Row(string line)
    {
        var kind = Kind(line);
        (string? icon, Color color) = kind switch
        {
            LogKind.Error => (Glyph.Error, Theme.Pink),
            LogKind.Warning => (Glyph.Warning, Theme.Amber),
            LogKind.Command => (Glyph.Terminal, Theme.Cyan),
            LogKind.App => (Glyph.Info, Theme.Accent),
            _ => ((string?)null, Colors.White),
        };
        Brush text = kind switch
        {
            LogKind.Error => Theme.Solid(Theme.Along(0.35, Theme.Pink, Colors.White)),
            LogKind.Warning => Theme.Solid(Theme.Along(0.25, Theme.Amber, Colors.White)),
            LogKind.Command => Theme.Solid(Theme.Cyan, 0.9),
            LogKind.App => Theme.Primary,
            LogKind.Detail => Theme.Tertiary,
            _ => Theme.Secondary,
        };
        FrameworkElement mark = icon != null
            ? Ui.Icon(icon, 12, Theme.Solid(color))
            : new Ellipse { Width = 4, Height = 4, Fill = Theme.Tertiary, HorizontalAlignment = HorizontalAlignment.Center };
        mark.VerticalAlignment = VerticalAlignment.Top;
        mark.Margin = new Thickness(0, icon != null ? 3 : 7, 0, 0);
        var label = new TextBlock
        {
            Text = line.Length == 0 ? " " : line, FontFamily = Theme.Mono, FontSize = 12, Foreground = text, TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true, FontWeight = kind == LogKind.Error ? FontWeights.SemiBold : FontWeights.Normal,
        };
        var row = Ui.Row("16,*", 8, mark, label);
        row.Padding = new Thickness(8, 2, 8, 2);
        if (kind is LogKind.Error or LogKind.Warning)
        {
            row.Background = Theme.Solid(color, kind == LogKind.Error ? 0.12 : 0.07);
            row.CornerRadius = new CornerRadius(6);
            row.Margin = new Thickness(0, 1, 0, 1);
        }
        return row;
    }
}
