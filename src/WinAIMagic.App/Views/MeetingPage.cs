using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using WinAIMagic.Core.Support;
using WinAIMagic.Studio.Meetings;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App.Views;

/// <summary>One recording: the sound at the top, the text below it, and who and where at the right.</summary>
internal sealed class MeetingPage
{
    internal enum Tab { Report, Text, Ask }

    public Guid Id { get; }
    public FrameworkElement View => root;

    private readonly AppState app;
    private readonly MeetingStore store;
    private readonly MeetingDoc doc;
    private readonly MeetingPlayer player = new();
    private readonly Action back, delete;
    private readonly Grid root = new() { MaxWidth = 1240, Padding = new Thickness(Theme.PagePadding, 4, Theme.PagePadding, 0), RowSpacing = 12 };
    private readonly ContentControl content = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly StackPanel side = Ui.V(16);
    private readonly SelectorBar tabs = new();
    private readonly TextBox title;
    private readonly TextBlock facts = Ui.Label("", 13, Theme.Secondary, wrap: true), gone = Ui.Label("", 13, Theme.Secondary, wrap: true), problem = Ui.Label("", 13, Theme.Solid(Theme.Amber), wrap: true);
    private readonly Button export, process;
    private readonly ProgressRing exportRing = new() { Width = 16, Height = 16, IsActive = false, Visibility = Visibility.Collapsed };
    private readonly Border sound;
    private readonly TranscriptView text;
    private readonly ReportView report;
    private readonly AskView ask;
    private readonly StartCard start;
    private Tab tab = Tab.Report;
    private int finished;
    private DateTime? soundGone;
    private string shownSide = "";
    private bool closed;

    public MeetingPage(AppState app, Guid id, int? segment, Action back, Action delete)
    {
        this.app = app;
        this.back = back;
        this.delete = delete;
        Id = id;
        store = app.Meetings;
        doc = new MeetingDoc(id, store);
        finished = app.MeetingWork.Finished;
        var m = store[id]!;

        title = new TextBox
        {
            Text = m.Title, PlaceholderText = L("Titel"), FontSize = 24, FontWeight = FontWeights.Bold, FontFamily = Theme.Display, BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), Padding = new Thickness(0, 2, 0, 2), HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(title, L("Titel"));
        title.LostFocus += (_, _) => KeepTitle();
        title.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; KeepTitle(); } };
        process = Ui.Btn(L("Verwerk"), () => app.MeetingWork.Process(Id), Glyph.Spark);
        export = Ui.IconBtn(Glyph.Share, () => { }, L("Exporteer"));
        export.Click += (_, _) => ExportMenu().ShowAt(export);
        var more = Ui.IconBtn(Glyph.More, () => { }, L("Meer"));
        more.Click += (_, _) => MoreMenu().ShowAt(more);
        var top = Ui.V(4, Ui.Row("auto,*,auto,auto,auto,auto", 6, Ui.Btn(L("Alle opnames"), back, "\uE76B"), null, process, exportRing, export, more), title, facts, gone, problem);

        sound = Ui.Card(new PlayerBar(player, m).View);
        text = new TranscriptView(doc, player, () => store[Id]?.Gaps ?? [], edit: true);
        report = new ReportView(app, doc, player, () => store[Id]);
        ask = new AskView(app, doc, player);
        start = new StartCard(app, Id, doc);

        foreach (var name in new[] { L("Verslag"), L("Transcript"), L("Vraag") }) tabs.Items.Add(new SelectorBarItem { Text = name });
        tabs.SelectedItem = tabs.Items[0];
        tabs.SelectionChanged += (_, _) => Show((Tab)tabs.Items.IndexOf(tabs.SelectedItem));

        foreach (var h in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) }) root.RowDefinitions.Add(new RowDefinition { Height = h });
        root.Children.Add(top.At(0));
        root.Children.Add(sound.At(1));
        var left = new Grid { RowSpacing = 8 };
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition());
        left.Children.Add(tabs);
        left.Children.Add(content.At(1));
        side.Padding = new Thickness(0, 0, 0, 24);
        var body = Ui.Row("*,264", 18, left, new ScrollViewer { Content = side, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        root.Children.Add(body.At(2));

        doc.TranscriptChanged += Refresh;
        doc.ReportChanged += Refresh;
        // another page of the app, or another language: the sound stops and lets go of its file
        root.Unloaded += (_, _) => { doc.StopAsking(); KeepTitle(); start.KeepTerms(); player.Close(); };
        root.Loaded += (_, _) => { if (!closed) player.Open(store.Audio(Id), store.Others(Id)); };
        player.Open(store.Audio(id), store.Others(id));
        if (segment is { } s) { Show(Tab.Text); _ = GoTo(s); }
        Refresh();
    }

    private async Task GoTo(int segment)
    {
        await Task.Delay(250);   // the list has to be there first
        if (closed) return;
        if (doc.Transcript?[segment] is { } s) player.Seek(s.Start);
        text.GoTo(segment);
    }

    public void Close()
    {
        closed = true;
        KeepTitle();
        start.KeepTerms();
        doc.StopAsking();
        player.Close();
    }

    private void KeepTitle()
    {
        if (store[Id] is not { } m) return;
        store.Rename(Id, title.Text);
        if (string.IsNullOrWhiteSpace(title.Text)) title.Text = m.Title;
    }

    internal void Show(Tab next)
    {
        tab = next;
        var item = tabs.Items[(int)next];
        if (tabs.SelectedItem != item) tabs.SelectedItem = item;
        shownSide = "";
        Refresh();
    }

    /// <summary>For the screenshots: to a place in the report, to a paragraph, play, or process it with the real models.</summary>
    internal void Scroll(string place) { if (place == "play") player.Play(100); else if (place == "process") app.MeetingWork.Process(Id); else if (int.TryParse(place, out int n)) text.GoTo(n); else report.GoTo(place); }

    public void Refresh()
    {
        if (closed || store[Id] is not { } m) return;
        var work = app.MeetingWork;
        if (work.Finished != finished)
        {
            // the text, the report or the sound file is another one now
            finished = work.Finished;
            if (title.FocusState == FocusState.Unfocused) title.Text = m.Title;
            player.Open(store.Audio(Id), store.Others(Id));
            doc.Load();
            return;
        }
        if (m.SoundGone != soundGone)
        {
            // the sound was deleted while the page was open
            soundGone = m.SoundGone;
            player.Open(store.Audio(Id), store.Others(Id));
        }
        // the large file is about to go: do not hold it
        if (work.Now is { Step: MeetingWork.Step.Saving } now && now.Id == Id && !player.Playing) player.Close();
        bool busy = work.IsBusy(Id), hasText = doc.Transcript != null, hasReport = doc.Report != null;
        var line = new List<string> { m.Date.ToString("f", MeetingText.Culture), MeetingLook.Clock(m.Duration) };
        if (m.Microphone is { Length: > 0 } mic) line.Add(mic);
        if (m.Online == true && m.SoundGone == null)
            line.Add(store.Others(Id) != null ? L($"geluid van {m.App ?? L("alle apps")}") : L("alleen je microfoon: van de anderen kwam geen geluid binnen"));
        if (m.Informed == true) line.Add(L("deelnemers geïnformeerd"));
        facts.SetIfChanged(string.Join(" · ", line));
        var why = doc.Problem ?? (hasReport && !busy ? m.Problem : null);
        problem.SetIfChanged(why ?? "");
        problem.Show(why != null);
        process.Show(hasReport && !busy);
        process.IsEnabled = app.MeetingCanWrite;
        process.Tip(L($"Maakt het verslag opnieuw met {app.Host.SelectedModel?.Name ?? L("het taalmodel")}; wat je zelf aanpaste, blijft staan"));
        process.Foreground = hasReport && doc.Report!.Transcript != doc.Transcript?.Revision ? Theme.Solid(Theme.Amber) : Theme.Primary;
        export.Show(hasText || hasReport || store.Audio(Id) != null);
        sound.Show(store.Audio(Id) != null);
        gone.SetIfChanged(m.SoundGone is { } day ? L($"Het geluid is op {MeetingText.LongDay(day)} gewist, na de bewaartijd die je koos.") : "");
        gone.Show(m.SoundGone != null && store.Audio(Id) == null);
        tabs.Show(hasText);

        UIElement next = !hasText || (tab == Tab.Report && (!hasReport || busy)) ? start.View : tab == Tab.Text ? text.View : tab == Tab.Ask ? ask.View : report.View;
        if (!ReferenceEquals(content.Content, next)) content.Content = next;
        start.Refresh();
        ask.Refresh();
        ShowSide(m);
    }

    // MARK: - menus

    private MenuFlyout ExportMenu()
    {
        var menu = new MenuFlyout();
        foreach (var f in Enum.GetValues<MeetingExport.Format>().Where(f => f.Fits(doc.Report != null, doc.Transcript != null, store.Audio(Id) != null)))
        {
            var item = new MenuFlyoutItem { Text = f.Name() };
            item.Click += (_, _) => Export(f);
            menu.Items.Add(item);
        }
        return menu;
    }

    private async void Export(MeetingExport.Format f)
    {
        if (store[Id] is not { } m) return;
        KeepTitle();
        m = store[Id] ?? m;
        string? from = store.Audio(Id), others = store.Others(Id);
        var kept = System.IO.Path.GetExtension(from ?? "").TrimStart('.').ToLowerInvariant();
        try
        {
            if (await MeetingLook.Place(app, m.Title, f == MeetingExport.Format.Sound && others == null && kept is not ("" or "wav") ? kept : f.Ending()) is not { } to) return;
            export.IsEnabled = false;
            exportRing.Show(true).IsActive = true;
            var (r, t) = (doc.Report, doc.Transcript);
            await Task.Run(() => MeetingExport.Write(f, m, r, t, from, to, others: others));
            doc.Problem = null;
        }
        catch (Exception e) { doc.Problem = L($"Het bestand kon niet worden gemaakt: {e.Message}"); }
        exportRing.Show(false).IsActive = false;
        export.IsEnabled = true;
        Refresh();
    }

    private MenuFlyout MoreMenu()
    {
        var menu = new MenuFlyout();
        if (store[Id] is { } m && doc.Transcript != null)
        {
            var kinds = new MenuFlyoutSubItem { Text = L("Soort gesprek") };
            foreach (var (name, kind) in StartCard.Kinds) kinds.Items.Add(Choice(name, m.Kind == kind, () => store.Update(Id, x => x.Kind = kind)));
            var people = new MenuFlyoutSubItem { Text = m.Online == true ? L("Aantal anderen") : L("Aantal sprekers") };
            foreach (var (name, n) in StartCard.People) people.Items.Add(Choice(name, (m.People ?? 0) == n, () => store.Update(Id, x => x.People = n == 0 ? null : n)));
            var again = new MenuFlyoutItem { Text = L("Opnieuw een transcript maken…"), IsEnabled = !app.MeetingWork.IsBusy(Id) && store.Audio(Id) != null && app.MeetingModelsReady };
            again.Click += async (_, _) =>
            {
                if (await Ui.Ask(app, L("Opnieuw een transcript maken?"), L("De tekst wordt opnieuw gemaakt. Je verbeteringen en de namen van de sprekers gaan verloren."), L("Opnieuw maken"), danger: true) == ContentDialogResult.Primary)
                    app.MeetingWork.Transcribe(Id, again: true);
            };
            menu.Items.Add(kinds);
            menu.Items.Add(people);
            if (store.Others(Id) != null)
            {
                var crowd = new ToggleMenuFlyoutItem { Text = L("Meer mensen aan deze kant"), IsChecked = m.Crowd == true };
                crowd.Click += (_, _) => store.Update(Id, x => x.Crowd = crowd.IsChecked ? true : null);
                menu.Items.Add(crowd);
            }
            menu.Items.Add(again);
            menu.Items.Add(new MenuFlyoutSeparator());
        }
        var remove = new MenuFlyoutItem { Text = L("Verwijderen"), Icon = Ui.Icon(Glyph.Trash) };
        remove.Click += (_, _) => delete();
        menu.Items.Add(remove);
        return menu;
    }

    private static RadioMenuFlyoutItem Choice(string name, bool chosen, Action set)
    {
        var i = new RadioMenuFlyoutItem { Text = name, IsChecked = chosen };
        i.Click += (_, _) => set();
        return i;
    }

    // MARK: - at the right

    private void Listen(double at)
    {
        player.Play(at);
        if (tab == Tab.Text && doc.Transcript?.SegmentAt(at) is { } s) text.GoTo(s.Id);
    }

    private void ShowSide(Meeting m)
    {
        var (r, t) = (doc.Report, doc.Transcript);
        var now = $"{tab}|{r?.Revision}|{r?.Transcript}|{t?.Revision}|{string.Join(",", m.Marks)}|{m.Gaps.Count}|{finished}|{app.MeetingWork.IsBusy(Id)}";
        if (now == shownSide) return;
        shownSide = now;
        side.Children.Clear();
        if (r != null && !app.MeetingWork.IsBusy(Id) && tab != Tab.Ask)
        {
            var list = Ui.V(0);
            void Go(string name, string place) => list.Children.Add(MeetingLook.Plain(Ui.Label(name, 13, null, wrap: true), () => report.GoTo(place), name));
            if (tab == Tab.Report) { Go(L("Afbeelding"), "picture"); Go(L("Inleiding"), "intro"); }
            foreach (var c in r.Chapters)
            {
                var time = Ui.Label(MeetingLook.Clock(c.Start), 12, Theme.Secondary);
                time.VerticalAlignment = VerticalAlignment.Top;
                list.Children.Add(MeetingLook.Plain(Ui.Row("*,auto", 6, Ui.Label(c.Title, 13, null, wrap: true), time), () => { if (tab == Tab.Text) Listen(c.Start); else report.GoTo(c.Id.ToString()); }, c.Title));
            }
            if (tab == Tab.Report)
            {
                if (r.Decisions.Count > 0) Go(L("Besluiten"), "decisions");
                Go(L("Acties"), "actions");
                if (r.OpenQuestions.Count > 0) Go(L("Open vragen"), "questions");
                if (t != null) Go(L("Volledig transcript"), "transcript");
            }
            side.Children.Add(Ui.Card(list, L("Inhoud"), Glyph.Bullets));
        }
        if (t != null)
        {
            var people = Ui.V(6);
            foreach (var (who, seconds) in t.Talking) people.Children.Add(SpeakerRow(who, seconds, t));
            side.Children.Add(Ui.Card(people, L("Sprekers"), Glyph.People, Theme.Cyan));
        }
        if (m.Marks.Count + m.Gaps.Count > 0)
        {
            var marks = Ui.V(4);
            foreach (var at in m.Marks) marks.Children.Add(MeetingLook.Time(at, () => Listen(at)));
            foreach (var g in m.Gaps) marks.Children.Add(Ui.Caption(g.Words, Theme.Solid(Theme.Amber)));
            side.Children.Add(Ui.Card(marks, L("Gemarkeerd"), Glyph.Star, Theme.Amber));
        }
    }

    private Grid SpeakerRow(MeetingTranscript.Voice who, double seconds, MeetingTranscript t)
    {
        var name = new TextBox
        {
            Text = who.Name ?? "", PlaceholderText = t.Name(who.Id), FontSize = 13, MinWidth = 0, BorderThickness = new Thickness(0, 0, 0, 1), Background = new SolidColorBrush(Colors.Transparent),
        };
        name.Tip(L("Typ de naam van deze spreker"));
        AutomationProperties.SetName(name, L("Typ de naam van deze spreker"));
        void Keep() { if (name.Text.Trim() != (who.Name ?? "")) doc.Rename(who.Id, name.Text); }
        name.LostFocus += (_, _) => Keep();
        name.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Keep(); } };
        Button? merge = null;
        if (t.Speakers.Count > 1)
        {
            merge = Ui.IconBtn(Glyph.Connect, () => { }, L("Samenvoegen met een andere spreker"));
            merge.Width = 28;
            var menu = new MenuFlyout();
            foreach (var other in t.Speakers.Where(s => s.Id != who.Id))
            {
                var i = new MenuFlyoutItem { Text = L($"Is dezelfde als {t.Name(other.Id)}") };
                i.Click += (_, _) => doc.Change(x => x.Merge(who.Id, other.Id));
                menu.Items.Add(i);
            }
            merge.Flyout = menu;
        }
        return Ui.Row("auto,*,auto,auto", 6, new Ellipse { Width = 9, Height = 9, Fill = Theme.Solid(MeetingLook.Speaker(who.Id, t)), VerticalAlignment = VerticalAlignment.Center }, name,
            Ui.Label(MeetingLook.Clock(seconds), 12, Theme.Secondary), merge);
    }
}

/// <summary>The player at the top of a recording, with the sound as a drawing: a click goes there.</summary>
internal sealed class PlayerBar
{
    public StackPanel View { get; }

    private readonly MeetingPlayer player;
    private readonly Meeting meeting;
    private readonly Canvas wave = new() { Height = 44, Background = new SolidColorBrush(Colors.Transparent) };
    private readonly List<Rectangle> bars = [];
    private readonly Button play;
    private readonly TextBlock at = Ui.Label("0:00", 13), length = Ui.Label("", 13), problem = Ui.Label("", 12, Theme.Solid(Theme.Pink), wrap: true);
    private static readonly Brush Heard = Theme.Solid(Theme.Accent), ToCome = Theme.Solid(Colors.White, 0.28);
    private int lit;
    private bool? playing;

    public PlayerBar(MeetingPlayer player, Meeting meeting)
    {
        this.player = player;
        this.meeting = meeting;
        play = Ui.IconBtn(Glyph.Play, player.Toggle);
        play.Width = play.Height = 42;
        play.CornerRadius = new CornerRadius(21);
        play.Background = Theme.Solid(Theme.Accent, 0.35);
        at.MinWidth = length.MinWidth = 52;
        at.TextAlignment = TextAlignment.Right;
        View = Ui.V(6, Ui.Row("auto,auto,auto,auto,*,auto", 10, Ui.Btn("−15", () => player.Skip(-15)).Tip(L("15 seconden terug")), play, Ui.Btn("+15", () => player.Skip(15)).Tip(L("15 seconden vooruit")), at, wave, length), problem);
        wave.SizeChanged += (_, _) => Draw();
        wave.PointerPressed += (_, e) => { wave.CapturePointer(e.Pointer); Go(e); };
        wave.PointerMoved += (_, e) => { if (e.GetCurrentPoint(wave).Properties.IsLeftButtonPressed) Go(e); };
        player.Changed += Refresh;
        Refresh();
    }

    private double Length => player.Duration > 0 ? player.Duration : meeting.Duration;

    private void Go(PointerRoutedEventArgs e) => player.Seek(Math.Clamp(e.GetCurrentPoint(wave).Position.X / Math.Max(wave.ActualWidth, 1), 0, 1) * Length);

    private void Draw()
    {
        wave.Children.Clear();
        bars.Clear();
        lit = 0;
        double w = wave.ActualWidth, h = wave.Height;
        var peaks = meeting.Peaks ?? [];
        if (w <= 0) return;
        double step = w / Math.Max(peaks.Count, 1);
        for (int i = 0; i < peaks.Count; i++)
        {
            double high = Math.Max(2, Math.Clamp(peaks[i], 0, 1) * h);
            var r = new Rectangle { Width = Math.Max(step * 0.6, 1), Height = high, RadiusX = 1, RadiusY = 1, Fill = ToCome };
            Canvas.SetLeft(r, i * step);
            Canvas.SetTop(r, (h - high) / 2);
            wave.Children.Add(r);
            bars.Add(r);
        }
        if (meeting.Duration > 0)
            foreach (var m in meeting.Marks)
            {
                var line = new Rectangle { Width = 2, Height = h, Fill = Theme.Solid(Theme.Amber) };
                Canvas.SetLeft(line, w * m / meeting.Duration - 1);
                wave.Children.Add(line);
            }
        Refresh();
    }

    private void Refresh()
    {
        at.SetIfChanged(MeetingLook.Clock(player.Time));
        length.SetIfChanged(MeetingLook.Clock(Length));
        if (playing != player.Playing)
        {
            playing = player.Playing;
            var name = player.Playing ? L("Pauze") : L("Speel af");
            play.Content = Ui.Icon(player.Playing ? Glyph.Pause : Glyph.Play, 17);
            play.Tip(name);
            AutomationProperties.SetName(play, name);
        }
        int now = Length > 0 ? (int)Math.Ceiling(player.Time / Length * bars.Count) : 0;
        for (; lit < now && lit < bars.Count; lit++) bars[lit].Fill = Heard;
        for (; lit > now && lit > 0; lit--) bars[lit - 1].Fill = ToCome;
        problem.SetIfChanged(player.Problem is { } p ? L($"Het geluid kan niet worden afgespeeld: {p}") : "");
        problem.Show(player.Problem != null);
    }
}

/// <summary>A recording without a text or a report yet: what is needed for it, and the button.</summary>
internal sealed class StartCard
{
    public ScrollViewer View { get; }

    /// <summary>The languages the page offers: those of the app.</summary>
    private static readonly string[] Languages = ["nl", "en", "de", "fr"];
    internal static IEnumerable<(string Name, MeetingKind? Kind)> Kinds => [(L("Automatisch"), null), .. Enum.GetValues<MeetingKind>().Select(k => (k.Name(), (MeetingKind?)k))];
    internal static IEnumerable<(string Name, int People)> People => [(L("Automatisch"), 0), .. Enumerable.Range(1, 10).Select(n => (n.ToString(), n))];

    private readonly AppState app;
    private readonly Guid id;
    private readonly MeetingDoc doc;
    private readonly StackPanel body = Ui.V(12);
    private readonly TextBox terms;
    private readonly ProgressBar bar = new() { Minimum = 0, Maximum = 1, Width = 260, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock doing = Ui.Label("", 13, Theme.Secondary), modelLine = Ui.Caption();
    private string shown = "";

    public StartCard(AppState app, Guid id, MeetingDoc doc)
    {
        this.app = app;
        this.id = id;
        this.doc = doc;
        terms = new TextBox { Text = app.Meetings[id]?.Terms ?? "", PlaceholderText = L("Namen en vaktermen, bijvoorbeeld: Jansen, Zwolle, stellingen") };
        terms.Tip(L("Zo schrijft het verslag namen goed die de app verkeerd verstond."));
        AutomationProperties.SetName(terms, L("Namen en vaktermen, bijvoorbeeld: Jansen, Zwolle, stellingen"));
        terms.LostFocus += (_, _) => KeepTerms();
        View = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    public void KeepTerms()
    {
        var t = terms.Text.Trim();
        if (app.Meetings[id] is { } m && t != (m.Terms ?? "")) app.Meetings.Update(id, x => x.Terms = t.Length == 0 ? null : t);
    }

    public void Refresh()
    {
        if (app.Meetings[id] is not { } m) return;
        var work = app.MeetingWork;
        bool busy = work.IsBusy(id), hasText = doc.Transcript != null, models = app.MeetingModelsReady, can = app.MeetingCanWrite;
        var part = work.Now is { } n && n.Id == id ? n.Part : null;
        bar.IsIndeterminate = part == null;
        if (part is { } p) bar.Value = p;
        doing.SetIfChanged(work.Text(id));
        var name = app.Host.SelectedModel?.Name ?? "";
        modelLine.SetIfChanged(!can ? L("Voor het verslag is een taalmodel nodig: download er een onder Modellen.")
            : app.EngineState.IsRunning ? L($"Het verslag schrijft {name}, dat al draait.") : L($"Het verslag schrijft {name}. Dat model wordt daarvoor gestart."));
        var now = $"{busy}{hasText}{models}{can}{m.Problem}";
        if (now == shown) return;
        shown = now;
        // (a control has one parent at a time)
        foreach (var c in new FrameworkElement[] { terms, bar, doing, modelLine }) (c.Parent as Panel)?.Children.Remove(c);
        body.Children.Clear();
        var card = Ui.V(12);
        if (busy) card.Children.Add(Ui.Row("auto,*,auto", 12, bar, doing, Ui.Btn(L("Stop"), () => work.Cancel(id), Glyph.Stop)));
        else
        {
            if (m.Problem is { } why) card.Children.Add(MeetingLook.Notice(why, Glyph.Warning, Theme.Amber));
            card.Children.Add(Ui.Label(hasText ? L("Van de tekst komt een verslag met hoofdstukken, besluiten, acties en open vragen. Dat gebeurt op deze pc.")
                : L("De spraak wordt tekst met tijden en sprekers. Dat gebeurt op deze pc; er gaat niets naar internet."), 14, Theme.Secondary, wrap: true));
            if (hasText || models) Choices(card, m, hasText, can);
            else card.Children.Add(new SpeechModelsRow(app).View);
        }
        body.Children.Add(Ui.Card(card, hasText ? L("Verslag") : L("Transcript en verslag"), Glyph.Document));
    }

    private void Choices(StackPanel card, Meeting m, bool hasText, bool can)
    {
        var picks = new WrapPanel { Gap = 18, RowGap = 10 };
        void Add(string label, ComboBox box)
        {
            box.MinWidth = 150;
            AutomationProperties.SetName(box, label);
            picks.Children.Add(Ui.V(4, Ui.Caption(label), box));
        }
        if (!hasText)
        {
            var spoken = m.Language ?? AppLanguages.Current.Code();
            Add(L("Taal"), SettingsDialog.Pick(Languages.Select(c => (LanguageName(c), c)), spoken, v => app.Meetings.Update(id, x => x.Language = v)));
            Add(app.Meetings.Others(id) != null ? L("Aantal anderen") : L("Aantal sprekers"), SettingsDialog.Pick(People, m.People ?? 0, v => app.Meetings.Update(id, x => x.People = v == 0 ? null : v))
                .Tip(L("Weet je hoeveel mensen er praten, kies het dan: dat houdt ze beter uit elkaar.")));
        }
        Add(L("Soort gesprek"), SettingsDialog.Pick(Kinds.Select(k => (k.Name, (int?)k.Kind ?? -1)), (int?)m.Kind ?? -1, v => app.Meetings.Update(id, x => x.Kind = v < 0 ? null : (MeetingKind)v)));
        card.Children.Add(picks);
        if (!hasText && app.Meetings.Others(id) != null)
        {
            var crowd = new CheckBox { Content = L("Meer mensen aan deze kant"), IsChecked = m.Crowd == true };
            crowd.Click += (_, _) => app.Meetings.Update(id, x => x.Crowd = crowd.IsChecked == true ? true : null);
            card.Children.Add(crowd.Tip(L("Uit: wat de microfoon hoorde, ben jij (\"Ik\"). Aan: ook aan jouw kant worden de stemmen uit elkaar gehouden.")));
        }
        card.Children.Add(terms);
        var go = Ui.Btn(L("Verwerk"), () => { KeepTerms(); app.MeetingWork.Process(id); }, Glyph.Spark, Theme.Accent);
        go.IsEnabled = can;
        card.Children.Add(Ui.H(12, go, hasText ? null : Ui.Btn(L("Alleen transcript"), () => { KeepTerms(); app.MeetingWork.Transcribe(id); }, Glyph.Document)));
        card.Children.Add(modelLine);
    }

    /// <summary>A language in the language of the app.</summary>
    private static string LanguageName(string code)
    {
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = MeetingText.Culture;
            var name = new System.Globalization.CultureInfo(code).DisplayName;
            return name.Length == 0 ? code : char.ToUpper(name[0], MeetingText.Culture) + name[1..];
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = before; }
    }
}

/// <summary>What was said, paragraph after paragraph, each with its time and its speaker. Only what is on screen exists, so two hours scroll as
/// smoothly as two minutes. With <c>edit</c> on its own tab, to follow the sound, to search and to correct; without under the report, to read.</summary>
internal sealed class TranscriptView
{
    /// <summary>A paragraph as it is shown: one that changes is another row.</summary>
    private sealed record Row(int Index, MeetingTranscript.Place Place, string Who, Color Tint);

    public FrameworkElement View { get; }

    private readonly MeetingDoc doc;
    private readonly MeetingPlayer player;
    private readonly Func<IReadOnlyList<MeetingGap>> gaps;
    private readonly bool edit;
    private readonly VirtualList list;
    private readonly ScrollViewer? scroller;
    private readonly CheckBox follow = new() { Content = L("Volg het geluid"), IsChecked = true, MinWidth = 0 };
    private readonly TextBox find = new() { PlaceholderText = L("Zoek een woord") }, with = new() { PlaceholderText = L("Vervang door") };
    private readonly TextBlock count = Ui.Label("", 12, Theme.Secondary);
    private readonly Button? replace;
    private readonly Dictionary<int, Border> live = [];
    private List<Row> rows = [];
    private int? current, editing;
    private bool searching;

    public TranscriptView(MeetingDoc doc, MeetingPlayer player, Func<IReadOnlyList<MeetingGap>> gaps, bool edit)
    {
        this.doc = doc;
        this.player = player;
        this.gaps = gaps;
        this.edit = edit;
        list = new VirtualList(k => Build((Row)k), (k, w) => 56 + 22 * Math.Ceiling(((Row)k).Place.Said is { } s ? s.Text.Length * 7.0 / Math.Max(w - 100, 200) : 0), 4);
        if (edit)
        {
            scroller = new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            list.Shifted = d => scroller.ChangeView(null, scroller.VerticalOffset + d, null, true);
            replace = Ui.Btn(L("Vervang alles"), () =>
            {
                int n = 0;
                doc.Change(t => n = t.Replace(find.Text, with.Text.Trim()));
                count.Text = L($"{n} vervangen");
            });
            var bar = Ui.Row("*,*,auto,90", 8, find, with, replace, count).Show(false);
            var look = Ui.IconBtn(Glyph.Search, () =>
            {
                searching = !searching;
                bar.Show(searching);
                if (searching) find.Focus(FocusState.Programmatic);
                Light();
            }, L("Zoek en vervang in deze tekst"));
            find.TextChanged += (_, _) => Light();
            with.TextChanged += (_, _) => Light();
            var g = new Grid { RowSpacing = 8 };
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.Children.Add(Ui.V(8, Ui.Row("*,auto,auto", 10, null, follow, look), bar));
            g.Children.Add(scroller.At(1));
            View = g;
        }
        else View = list;
        player.Changed += Follow;
        doc.TranscriptChanged += Fill;
        Fill();
    }

    private void Fill()
    {
        if (doc.Transcript is not { } t) { rows = []; list.SetKeys([]); return; }
        rows = [.. t.Places(gaps()).Select((p, i) => new Row(i, p, p.Said is { } s ? t.Name(s.Speaker) : "", p.Said is { } x ? MeetingLook.Speaker(x.Speaker, t) : Theme.Amber))];
        list.SetKeys([.. rows]);
        Light();
    }

    private void Follow()
    {
        var now = player.Playing || player.Time > 0 ? doc.Transcript?.SegmentAt(player.Time)?.Id : null;
        if (now == current) return;
        foreach (var id in new[] { current, now })
            if (id is { } i && live.TryGetValue(i, out var b)) b.Background = id == now ? Theme.Solid(((Row)b.Tag).Tint, 0.13) : null;
        current = now;
        if (edit && follow.IsChecked == true && editing == null && player.Playing && now is { } to && scroller is { IsLoaded: true }) GoTo(to, middle: true);
    }

    public async void GoTo(int segment, bool middle = false)
    {
        if (scroller == null || rows.Find(r => r.Place.Said?.Id == segment) is not { } row) return;
        // the heights above it are estimates until they were on screen: a second look puts it right
        for (int i = 0; i < 3; i++)
        {
            double y = list.OffsetOf(row) - (middle ? scroller.ViewportHeight / 3 : 0);
            if (Math.Abs(scroller.VerticalOffset - y) > 2) scroller.ChangeView(null, Math.Max(y, 0), null, true);
            await Task.Delay(40);
        }
    }

    /// <summary>What is searched for, marked in the text.</summary>
    private void Light()
    {
        if (!edit) return;
        int n = searching ? doc.Transcript?.Count(find.Text) ?? 0 : 0;
        count.Text = find.Text.Trim().Length == 0 ? "" : L($"{n} gevonden");
        replace!.IsEnabled = n > 0 && with.Text.Trim().Length > 0;
        foreach (var b in live.Values) if (b.Child is Grid g) foreach (var t in Texts(g)) Mark(t);
    }

    private static IEnumerable<TextBlock> Texts(Grid row) => row.Children.OfType<StackPanel>().SelectMany(p => p.Children).OfType<TextBlock>().Where(t => t.IsTextSelectionEnabled);

    private void Mark(TextBlock t)
    {
        t.TextHighlighters.Clear();
        if (!searching || MeetingTranscript.Pattern(find.Text) is not { } p) return;
        var h = new Microsoft.UI.Xaml.Documents.TextHighlighter { Background = Theme.Solid(Theme.Amber, 0.45), Foreground = Theme.Primary };
        foreach (System.Text.RegularExpressions.Match m in p.Matches(t.Text)) h.Ranges.Add(new Microsoft.UI.Xaml.Documents.TextRange { StartIndex = m.Index, Length = m.Length });
        if (h.Ranges.Count > 0) t.TextHighlighters.Add(h);
    }

    private FrameworkElement Build(Row row)
    {
        var time = MeetingLook.Time(row.Place.Start, () => player.Play(row.Place.Start));
        time.HorizontalAlignment = HorizontalAlignment.Right;
        if (row.Place.Said is not { } s)
        {
            var note = Ui.Label(row.Place.Note ?? "", 13, Theme.Solid(Theme.Amber), wrap: true);
            return new Border { Padding = new Thickness(10), Child = Ui.Row("62,*", 12, time, note) };
        }
        var name = Ui.Bold(row.Who, 13, Theme.Solid(row.Tint));
        FrameworkElement head = name;
        if (edit)
        {
            var who = MeetingLook.Plain(name, () => { }, row.Who).Tip(L("Iemand anders zei dit"));
            who.HorizontalAlignment = HorizontalAlignment.Left;
            who.Padding = new Thickness(0, 0, 6, 0);
            who.Click += (_, _) => WhoMenu(s.Id).ShowAt(who);
            Button? undo = null;
            if (s.Heard is { } heard)
            {
                undo = MeetingLook.Plain(Ui.Label("↶ " + L("aangepast"), 12, Theme.Secondary), () => doc.Change(t => t.Restore(s.Id)), L("aangepast")).Tip(L($"Zet terug wat er gehoord was: {heard}"));
                undo.Padding = new Thickness(4, 0, 4, 0);
            }
            var pen = Ui.IconBtn("\uE70F", () => { editing = s.Id; Again(row); }, L("Verbeter deze tekst"));
            pen.Height = 24;
            pen.Opacity = 0.6;
            head = Ui.Row("auto,auto,*,auto", 8, who, undo, null, editing == s.Id ? null : pen);
        }
        var words = Ui.V(3, head);
        if (editing == s.Id && edit) words.Children.Add(Editor(s));
        else
        {
            var text = Ui.Label(s.Text, 14, null, wrap: true, select: true);
            text.LineHeight = 21;
            Mark(text);
            words.Children.Add(text);
        }
        var b = new Border { Padding = new Thickness(10), CornerRadius = new CornerRadius(10), Child = Ui.Row("62,*", 12, time, words), Tag = row, Background = current == s.Id ? Theme.Solid(row.Tint, 0.13) : null };
        live[s.Id] = b;
        b.Unloaded += (_, _) => { if (live.TryGetValue(s.Id, out var x) && x == b) live.Remove(s.Id); };
        return b;
    }

    /// <summary>One row anew: it opens for a correction, or closes.</summary>
    private void Again(Row row)
    {
        int i = rows.IndexOf(row);
        if (i < 0) return;
        // another key at the same place
        rows[i] = row with { Index = row.Index >= 1_000_000 ? row.Index - 1_000_000 : row.Index + 1_000_000 };
        list.SetKeys([.. rows]);
    }

    private StackPanel Editor(MeetingTranscript.Segment s)
    {
        var box = new TextBox { Text = s.Text, TextWrapping = TextWrapping.Wrap, FontSize = 14 };
        AutomationProperties.SetName(box, L("Verbeter deze tekst"));
        void Done(bool keep)
        {
            if (editing != s.Id) return;
            editing = null;
            var before = doc.Transcript?.Revision;
            if (keep) doc.Change(t => t.Correct(s.Id, box.Text));
            if (doc.Transcript?.Revision == before && rows.Find(r => r.Place.Said?.Id == s.Id) is { } row) Again(row);
        }
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Escape)) return;
            e.Handled = true;
            Done(e.Key == Windows.System.VirtualKey.Enter);
        };
        box.Loaded += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectionStart = box.Text.Length; };
        return Ui.V(6, box, Ui.H(8, Ui.Btn(L("Bewaar"), () => Done(true), null, Theme.Accent), Ui.Btn(L("Annuleer"), () => Done(false))));
    }

    private MenuFlyout WhoMenu(int segment)
    {
        var menu = new MenuFlyout();
        foreach (var p in doc.Transcript?.Speakers ?? [])
        {
            var i = new MenuFlyoutItem { Text = doc.Transcript!.Name(p.Id) };
            i.Click += (_, _) => doc.Change(t => t.Assign(segment, p.Id));
            menu.Items.Add(i);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        var one = new MenuFlyoutItem { Text = L("Nieuwe spreker") };
        one.Click += (_, _) => doc.Change(t => t.Assign(segment, t.NewSpeaker()));
        menu.Items.Add(one);
        return menu;
    }
}
