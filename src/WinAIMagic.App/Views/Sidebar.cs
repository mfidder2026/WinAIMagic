using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using WinAIMagic.Engine;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App.Views;

/// <summary>Logo, name and chosen model; the screens; the conversations; the mini dashboard.</summary>
public sealed partial class Sidebar : Grid
{
    private readonly AppState app;
    private readonly BrandMark mark = new(30);
    private readonly TextBlock modelName = Ui.Label("", 12, Theme.Secondary);
    private readonly StackPanel chats = new() { Spacing = 2 };
    private readonly Dictionary<PaneKind, (Button Button, FontIcon Icon)> nav = new();
    private readonly Dictionary<Guid, (Button Button, TextBlock Title, TextBlock Time, ProgressRing Busy, Microsoft.UI.Xaml.Shapes.Ellipse Waiting)> chatRows = new();
    /// <summary>An agent of a director in the list, under it: who it is and what it does now.</summary>
    private readonly Dictionary<Guid, (Button Button, TextBlock Task, ProgressRing Busy, Microsoft.UI.Xaml.Shapes.Ellipse Dot)> agentRows = new();
    private string chatOrder = "";
    private Pane pane;
    private readonly Microsoft.UI.Xaml.Shapes.Ellipse recording = new() { Width = 8, Height = 8, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    private bool failing;

    public SidebarSearch Search { get; }

    public Sidebar(AppState app)
    {
        this.app = app;
        Background = Theme.Solid(Theme.Night, 0.42);
        BorderBrush = Theme.Hairline;
        BorderThickness = new Thickness(0, 0, 1, 0);
        foreach (var h in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            RowDefinitions.Add(new RowDefinition { Height = h });

        var name = Ui.Label("WinAIMagic", 15, null, FontWeights.Bold, display: true);
        var version = Ui.Label("v" + Paths.AppVersion, 11, Theme.Secondary);
        version.VerticalAlignment = VerticalAlignment.Bottom;
        version.Margin = new Thickness(0, 0, 0, 2);
        var heading = Ui.V(0, Ui.H(6, name, version), modelName);
        // WinAIMagic Portable: from which drive, green; orange when that drive could not be written and the data is on this pc
        if (Paths.Portable)
        {
            var drive = Ui.Label(L($"USB · {Portable.Drive(Paths.AppRoot)}"), 11, new SolidColorBrush(Paths.PortableOnDrive ? Theme.Mint : Theme.Amber));
            if (!Paths.PortableOnDrive) drive.Tip(L("De USB-schijf kon niet beschreven worden: de gegevens staan nu op deze pc, in WinAIMagic Portable onder AppData."));
            heading.Children.Insert(1, drive);
        }
        var head = Ui.Row("auto,*,auto", 10, mark, heading, new ShareMark(app));
        head.Margin = new Thickness(18, 10, 12, 10);
        Children.Add(head.At(0));

        var list = Ui.V(2);
        list.Margin = new Thickness(10, 2, 10, 8);
        foreach (var (kind, title, glyph) in new[]
        {
            // the owner's order (as on the Mac)
            (PaneKind.Live, L("Live"), Glyph.Live), (PaneKind.Models, L("Modellen"), Glyph.Models), (PaneKind.Documents, L("Documenten"), Glyph.Document),
            (PaneKind.Images, L("Beeld"), Glyph.Image), (PaneKind.Meetings, L("Opnames"), Glyph.Mic), (PaneKind.Tasks, L("Taken"), Glyph.Tasks), (PaneKind.Studio, L("Studio"), Glyph.Team), (PaneKind.Cluster, L("Cluster"), Glyph.Cluster),
            (PaneKind.Compare, L("Vergelijken"), Glyph.Compare), (PaneKind.System, L("Systeem"), Glyph.System), (PaneKind.Log, L("Logboek"), Glyph.Log), (PaneKind.Help, L("Hulp"), Glyph.Help),
        })
        {
            var icon = Ui.Icon(glyph, 15, Theme.Secondary);
            var b = Row(Ui.H(11, icon, Ui.Label(title, 14), kind == PaneKind.Meetings ? recording : null), () => app.Pane = new Pane(kind));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, title);
            nav[kind] = (b, icon);
            list.Children.Add(b);
        }
        Children.Add(list.At(1));

        var header = Ui.Label(L("Gesprekken"), 12, Theme.Tertiary, FontWeights.SemiBold);
        header.Margin = new Thickness(20, 6, 8, 6);
        chats.Margin = new Thickness(10, 0, 10, 8);
        var chatList = new ScrollViewer { Content = chats, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Search = new SidebarSearch(app, chatList);
        Children.Add(Ui.V(0, Search.Field, header).At(2));
        Children.Add(chatList.At(3));
        Children.Add(Search.Results.At(3));

        var dashboard = new MiniDashboard(app);
        dashboard.Margin = new Thickness(10, 4, 10, 10);
        Children.Add(dashboard.At(4));

        app.Watch(this, Update);
        app.WatchSamples(this, () => mark.Active = app.TokensPerSec > 0);
    }

    private static Button Row(UIElement content, Action click)
    {
        var b = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 7, 10, 7),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
        };
        b.Click += (_, _) => click();
        return b;
    }

    private void Update()
    {
        modelName.SetIfChanged(app.Host.SelectedModel?.Name ?? "");
        MeetingLook.Mark(recording, app.Recorder);
        // a model that did not start: Logboek in pink, where the reason is
        bool failing = app.FailedEngines().Count > 0;
        if (failing != this.failing)
        {
            this.failing = failing;
            Mark(pane);
        }
        // a heartbeat check with nothing to report yet is not shown; a Studio's agents stand under their director, not between the
        // conversations: eleven programmers in an hour made the list unreadable
        var shown = app.Store.Conversations.Where(c => c.Hidden != true).ToList();
        var list = shown.Where(c => c.StudioLead == null).ToList();
        // the working ones first, then the newest (the store's order: a time that moves with every word would shuffle them)
        var teams = shown.Where(c => c.StudioLead != null).GroupBy(c => c.StudioLead!.Value).ToDictionary(g => g.Key, g => g.OrderBy(a => app.Chat.IsBusy(a.Id) ? 0 : 1).ToList());
        var order = string.Join(",", list.Select(c => c.Id + (teams.TryGetValue(c.Id, out var t) ? "+" + string.Join("+", t.Select(a => a.Id)) : "")));
        if (order != chatOrder)
        {
            chatOrder = order;
            chats.Children.Clear();
            chatRows.Clear();
            agentRows.Clear();
            // the first row: a new conversation, where the list is (the pencil at the top does the same)
            var add = Row(Ui.H(11, Ui.Icon(Glyph.NewChat, 14, Theme.Secondary), Ui.Label(L("Nieuw gesprek"), 13, Theme.Secondary)), app.NewConversation);
            add.Tip(L("Nieuw gesprek (Ctrl+N)"));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(add, L("Nieuw gesprek"));
            chats.Children.Add(add);
            foreach (var c in list)
            {
                var id = c.Id;
                TextBlock title = Ui.Label("", 13), time = Ui.Label("", 11, Theme.Tertiary);
                // at work, or waiting for the user's approval
                var busy = new ProgressRing { Width = 12, Height = 12, IsActive = false, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
                busy.Tip(L("Bezig"));
                var waiting = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 7, Height = 7, Fill = Theme.Solid(Theme.Amber), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
                waiting.Tip(L("Wacht op jouw goedkeuring"));
                var texts = Ui.V(1, title, c.Web == null ? time : Ui.H(5, Ui.Icon(Glyph.Globe, 11, Theme.Tertiary).Tip(L("Van de gedeelde chatpagina")), time));
                // on hover, unless it is busy or waits: then the ring or the dot stays
                var trash = ChatUi.Plain(Ui.Icon(Glyph.Trash, 12, Theme.Secondary), () => _ = AskDelete(id), L("Verwijder dit gesprek"));
                trash.Visibility = Visibility.Collapsed;
                trash.VerticalAlignment = VerticalAlignment.Center;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(trash, L("Verwijder dit gesprek"));
                var role = c.StudioRole == null ? null : Ui.Icon(StudioLook.Icon(c.StudioRole), 13, Theme.Solid(StudioLook.Tint(c.StudioRole))).Tip(L("Studio: de regisseur"));
                var content = Ui.Row("auto,*,auto", role == null ? 0 : 7, role, texts, new Grid { Margin = new Thickness(6, 0, 0, 0), Children = { busy, waiting, trash } });
                content.Width = 210;
                var row = Row(content, () => app.Pane = new Pane(PaneKind.Chat, id));
                void Hover(bool inside) => trash.Visibility = inside && !TeamBusy(id) && app.Chat.ApprovalFor(id) == null ? Visibility.Visible : Visibility.Collapsed;
                row.PointerEntered += (_, _) => Hover(true);
                row.PointerExited += (_, _) => Hover(false);
                // the Delete key on the conversation that has the focus
                row.KeyDown += (_, e) =>
                {
                    if (e.Key != Windows.System.VirtualKey.Delete || TeamBusy(id)) return;
                    e.Handled = true;
                    _ = AskDelete(id);
                };
                var menu = new MenuFlyout();
                var stop = new MenuFlyoutItem { Text = L("Stoppen"), Icon = Ui.Icon(Glyph.Stop) };
                stop.Click += (_, _) => app.Chat.Stop(id);
                var delete = new MenuFlyoutItem { Text = L("Verwijderen"), Icon = Ui.Icon(Glyph.Trash) };
                delete.Click += (_, _) => _ = AskDelete(id);
                menu.Items.Add(stop);
                menu.Items.Add(delete);
                menu.Opening += (_, _) =>
                {
                    bool working = app.Chat.IsBusy(id);
                    stop.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
                    delete.IsEnabled = !TeamBusy(id);
                };
                row.ContextFlyout = menu;
                chatRows[id] = (row, title, time, busy, waiting);
                chats.Children.Add(row);
                foreach (var a in teams.GetValueOrDefault(id) ?? []) chats.Children.Add(AgentRow(a));
            }
            Mark(pane);
        }
        foreach (var c in list)
        {
            if (!chatRows.TryGetValue(c.Id, out var row)) continue;
            if (row.Title.Text != c.DisplayTitle) Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row.Button, c.DisplayTitle);
            row.Title.SetIfChanged(c.DisplayTitle);
            var team = teams.GetValueOrDefault(c.Id) ?? [];
            int atWork = team.Count(a => app.Chat.IsBusy(a.Id));
            row.Time.SetIfChanged(team.Count == 0 ? Ago(c.Updated) : atWork > 0 ? L($"{team.Count} agents, {atWork} bezig") : L($"{team.Count} agents"));
            bool asks = app.Chat.ApprovalFor(c.Id) != null, working = !asks && (app.Chat.IsBusy(c.Id) || atWork > 0);
            row.Waiting.Visibility = asks ? Visibility.Visible : Visibility.Collapsed;
            row.Busy.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
            if (row.Busy.IsActive != working) row.Busy.IsActive = working;
            foreach (var a in team) UpdateAgent(a);
        }
    }

    private Button AgentRow(Conversation a)
    {
        var id = a.Id;
        var name = Ui.Label(a.StudioAgent ?? a.DisplayTitle, 12);
        var task = Ui.Label("", 11, Theme.Tertiary);
        task.TextTrimming = name.TextTrimming = TextTrimming.CharacterEllipsis;
        var busy = new ProgressRing { Width = 11, Height = 11, IsActive = false, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        busy.Tip(L("Bezig"));
        var dot = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 6, Height = 6, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        var content = Ui.Row("auto,*,auto", 7, Ui.Icon(StudioLook.Icon(a.StudioRole), 11, Theme.Solid(StudioLook.Tint(a.StudioRole))).Tip(L("Studio: een agent van de regisseur")),
            Ui.V(0, name, task), new Grid { Children = { busy, dot } });
        content.Width = 192;
        var row = Row(content, () => app.Pane = new Pane(PaneKind.Chat, id));
        row.Padding = new Thickness(28, 4, 10, 4);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, name.Text);
        // an agent goes with its director; here it can only be stopped
        var menu = new MenuFlyout();
        var stop = new MenuFlyoutItem { Text = L("Stoppen"), Icon = Ui.Icon(Glyph.Stop) };
        stop.Click += (_, _) => app.Chat.Stop(id);
        menu.Items.Add(stop);
        menu.Opening += (_, _) => stop.IsEnabled = app.Chat.IsBusy(id);
        row.ContextFlyout = menu;
        agentRows[id] = (row, task, busy, dot);
        return row;
    }

    private void UpdateAgent(Conversation a)
    {
        if (!agentRows.TryGetValue(a.Id, out var row)) return;
        bool asks = app.Chat.ApprovalFor(a.Id) != null, working = app.Chat.IsBusy(a.Id), failed = !working && a.Messages.LastOrDefault()?.Error != null;
        row.Task.SetIfChanged(TeamStudio.TaskOf(a));
        row.Button.Opacity = working || a.StudioOutcome == "chosen" ? 1 : 0.7;
        row.Busy.Visibility = working && !asks ? Visibility.Visible : Visibility.Collapsed;
        if (row.Busy.IsActive != (working && !asks)) row.Busy.IsActive = working && !asks;
        row.Dot.Visibility = asks || failed ? Visibility.Visible : Visibility.Collapsed;
        if (asks || failed)
        {
            row.Dot.Fill = Theme.Solid(asks ? Theme.Amber : Theme.Red);
            row.Dot.Tip(asks ? L("Wacht op jouw goedkeuring") : a.Messages[^1].Error);
        }
    }

    /// <summary>The model works in this conversation, or in one of its Studio agents: then it cannot be deleted.</summary>
    private bool TeamBusy(Guid id) => app.Store.Team(id).Any(app.Chat.IsBusy);

    /// <summary>Every way of deleting asks first: it cannot be undone.</summary>
    private async Task AskDelete(Guid id)
    {
        if (TeamBusy(id) || app.Store.Find(id) is not { } c) return;
        var text = L($"'{c.DisplayTitle}' verdwijnt met alle berichten. Dit kun je niet ongedaan maken.");
        int agents = app.Store.Team(id).Count - 1;
        if (agents > 0) text += "\n\n" + L($"Ook de gesprekken van de {agents} agents van dit project gaan weg; de bestanden in de projectmap blijven.");
        var answer = await Ui.Ask(app, L("Dit gesprek verwijderen?"), text, L("Verwijderen"), danger: true);
        if (answer == ContentDialogResult.Primary && !TeamBusy(id)) Delete(id);
    }

    private void Delete(Guid id)
    {
        bool open = pane.Conversation == id;
        app.Store.Delete(id);
        if (open && app.Store.Selection is { } next) app.Pane = new Pane(PaneKind.Chat, next);
    }

    /// <summary>Which row is lit.</summary>
    public void Mark(Pane now)
    {
        pane = now;
        Brush on = Theme.Solid(Theme.Accent, 0.24), off = new SolidColorBrush(Colors.Transparent);
        foreach (var (kind, (button, icon)) in nav)
        {
            bool lit = now.Kind == kind;
            button.Background = lit ? on : off;
            icon.Foreground = lit ? new SolidColorBrush(Theme.Rgb(0x9F, 0xB1, 0xFF)) : kind == PaneKind.Log && failing ? Theme.Solid(Theme.Pink) : Theme.Secondary;
        }
        foreach (var (id, button) in chatRows.Select(r => (r.Key, r.Value.Button)).Concat(agentRows.Select(r => (r.Key, r.Value.Button))))
            button.Background = now.Kind == PaneKind.Chat && now.Conversation == id ? on : off;
    }

    internal static string Ago(DateTimeOffset t)
    {
        var d = DateTimeOffset.UtcNow - t;
        if (d.TotalMinutes < 1) return L("zojuist");
        if (d.TotalHours < 1) return L($"{(int)d.TotalMinutes} min geleden");
        if (d.TotalDays < 1) return L($"{(int)d.TotalHours} uur geleden");
        if (d.TotalDays < 2) return L("gisteren");
        return d.TotalDays < 30 ? L($"{(int)d.TotalDays} dagen geleden") : t.LocalDateTime.ToString("d", AppLanguages.Current.Culture());
    }
}

/// <summary>The live dashboard in miniature: speed gauge and a sparkline of every metric.</summary>
public sealed partial class MiniDashboard : Grid
{
    private readonly AppState app;
    private readonly GaugeRing gauge = new(60, "", "tok/s", 54);
    private readonly MiniSpark speed = new(Theme.Violet, 36);
    private readonly (MiniSpark Spark, TextBlock Value)[] rows;

    public MiniDashboard(AppState app)
    {
        this.app = app;
        Padding = new Thickness(10);
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1);
        Brush rest = Ui.CardEdge(Theme.Violet), hover = Theme.Solid(Theme.Violet, 0.8);
        BorderBrush = rest;
        Background = Theme.Solid(Colors.White, 0.05);
        (string Label, Color C)[] metrics = [("GPU", Theme.Accent), ("VRAM", Theme.Violet), ("CPU", Theme.Cyan), ("RAM", Theme.Pink), ("SSD", Theme.Amber)];
        var body = Ui.V(5, Ui.Row("auto,*", 10, gauge, speed));
        rows = metrics.Select(m =>
        {
            var spark = new MiniSpark(m.C, 15);
            var value = Ui.Label("", 10, Theme.Primary, FontWeights.SemiBold);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            value.TextAlignment = TextAlignment.Right;
            value.FontFamily = Theme.Display;
            body.Children.Add(Ui.Row("30,*,48", 6, Ui.Label(m.Label, 9, Theme.Solid(m.C, 0.9), FontWeights.Bold), spark, value));
            return (spark, value);
        }).ToArray();
        speed.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(body);
        this.Tip(L("Klik voor het volledige live dashboard"));
        Tapped += (_, _) => app.Pane = new Pane(PaneKind.Live);
        PointerEntered += (_, _) => BorderBrush = hover;
        PointerExited += (_, _) => BorderBrush = rest;
        app.WatchSamples(this, Update);
    }

    private void Update()
    {
        var all = app.Host.Metrics.Samples;
        var recent = all.Skip(Math.Max(all.Count - 80, 0)).ToList();
        var now = recent.LastOrDefault();
        gauge.Maximum = app.Host.Metrics.Scale(60);
        gauge.Set(now?.TokensPerSec ?? 0);
        speed.Set(recent.Select(s => s.TokensPerSec).ToList(), null);
        Row(0, recent.Select(s => s.Gpu), 100, $"{now?.Gpu ?? 0:0}%");
        double k = ByteFormat.GibPerGb;
        Row(1, recent.Select(s => s.VramUsedGB), now?.VramTotalGB is > 0 ? now.VramTotalGB : null, $"{(now?.VramUsedGB ?? 0) * k:0} GB");
        Row(2, recent.Select(s => s.Cpu), 100, $"{now?.Cpu ?? 0:0}%");
        Row(3, recent.Select(s => s.RamUsedGB), now?.RamTotalGB is > 0 ? now.RamTotalGB : null, $"{(now?.RamUsedGB ?? 0) * k:0} GB");
        Row(4, recent.Select(s => s.SsdMBs), null, Disk(now?.SsdMBs ?? 0));
    }

    private void Row(int i, IEnumerable<double> values, double? max, string text)
    {
        rows[i].Spark.Set(values.ToList(), max);
        rows[i].Value.SetIfChanged(text);
    }

    public static string Disk(double mbs) => mbs >= 1000 ? $"{mbs / 1000:0.0} GB/s" : $"{mbs:0} MB/s";
}
