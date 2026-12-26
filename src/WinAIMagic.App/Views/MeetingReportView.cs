using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage.Streams;
using WinAIMagic.Core.Support;
using WinAIMagic.Studio.Meetings;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App.Views;

/// <summary>The report of a conversation: the picture first, then what was written, then every word. Everything can be changed in place; the times go
/// to the sound.</summary>
internal sealed class ReportView
{
    public ScrollViewer View { get; }

    private readonly MeetingDoc doc;
    private readonly MeetingPlayer player;
    private readonly PictureCard picture;
    private readonly StackPanel body = Ui.V(18), all;
    private readonly StackPanel words;
    private readonly Dictionary<string, FrameworkElement> places = [];

    public ReportView(AppState app, MeetingDoc doc, MeetingPlayer player, Func<Meeting?> meeting)
    {
        this.doc = doc;
        this.player = player;
        picture = new PictureCard(app, doc, meeting);
        var transcript = new TranscriptView(doc, player, () => meeting()?.Gaps ?? [], edit: false);
        words = Ui.V(10, Ui.Label(L("Volledig transcript"), 18, null, FontWeights.Bold, display: true), transcript.View);
        all = Ui.V(18, picture.View, body, words);
        all.Padding = new Thickness(0, 0, 12, 28);
        View = new ScrollViewer { Content = all, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        ((VirtualList)transcript.View).Shifted = d => View.ChangeView(null, View.VerticalOffset + d, null, true);
        doc.ReportChanged += Fill;
        doc.TranscriptChanged += Fill;
        Fill();
    }

    public void GoTo(string place)
    {
        if (!places.TryGetValue(place, out var e) || !e.IsLoaded) return;
        View.ChangeView(null, e.TransformToVisual(all).TransformPoint(new Point(0, 0)).Y, null);
    }

    private void Fill()
    {
        body.Children.Clear();
        places.Clear();
        places["picture"] = picture.View;
        places["transcript"] = words;
        words.Show(doc.Transcript != null);
        if (doc.Report is not { } r) return;
        T At<T>(string place, T e) where T : FrameworkElement { places[place] = e; body.Children.Add(e); return e; }
        if (doc.Transcript is { } t && t.Revision != r.Transcript)
            body.Children.Add(MeetingLook.Notice(L("De tekst is na dit verslag veranderd. Klik op Verwerk om het verslag bij te werken; wat je zelf aanpaste, blijft staan."), Glyph.Refresh, Theme.Amber));
        At("intro", Ui.Card(Ui.V(10,
            Editable.Make(r.Outcome, L("Uitkomst"), v => doc.Edit(x => { x.Outcome = v; x.EditedTexts.Add("outcome"); }), size: 17, weight: FontWeights.SemiBold),
            Editable.Make(r.Intro, L("Inleiding"), v => doc.Edit(x => { x.Intro = v; x.EditedTexts.Add("intro"); }))), r.Kind.Name(), Glyph.Document));
        foreach (var c in r.Chapters)
        {
            var card = Ui.V(10, Ui.Row("*,auto", 10, Editable.Make(c.Title, L("Titel"), v => doc.Edit(x =>
            {
                int i = x.Chapters.FindIndex(k => k.Id == c.Id);
                if (i >= 0) x.Chapters[i] = x.Chapters[i] with { Title = v, Edited = true };
            }), size: 17, weight: FontWeights.Bold), MeetingLook.Time(c.Start, () => player.Play(c.Start))));
            foreach (var p in c.Points) card.Children.Add(Point(p));
            At(c.Id.ToString(), Ui.Card(card));
        }
        void Points(string place, string title, string icon, Windows.UI.Color color, List<MeetingReport.Point> list)
        {
            if (list.Count > 0) At(place, Ui.Card(Ui.V(10, [.. list.Select(Point)]), title, icon, color));
        }
        Points("decisions", L("Besluiten"), Glyph.Done, Theme.Mint, r.Decisions);
        At("actions", Actions(r));
        Points("questions", L("Open vragen"), Glyph.Help, Theme.Amber, r.OpenQuestions);
    }

    private T Removable<T>(T e, Guid id) where T : FrameworkElement
    {
        var menu = new MenuFlyout();
        var delete = new MenuFlyoutItem { Text = L("Verwijderen"), Icon = Ui.Icon(Glyph.Trash) };
        delete.Click += (_, _) => doc.Edit(r => r.Remove(id));
        menu.Items.Add(delete);
        e.ContextFlyout = menu;
        return e;
    }

    private Grid Point(MeetingReport.Point p)
    {
        var dot = new Ellipse { Width = 5, Height = 5, Fill = Theme.Solid(Theme.Accent), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 9, 0, 0) };
        return Removable(Ui.Row("auto,*", 9, dot, Ui.V(1, Editable.Make(p.Text, "", v => doc.Edit(r => r.EditPoint(p.Id, v)), lead: p.Lead), Sources(p.Sources, p.IsUnfounded, doc.Transcript, player))), p.Id);
    }

    private Border Actions(MeetingReport r)
    {
        var card = Ui.V(10);
        if (r.Actions.Count == 0) card.Children.Add(Ui.Label(L("Geen acties afgesproken."), 14, Theme.Secondary));
        foreach (var (name, actions) in r.ActionsPerPerson(doc.Transcript))
        {
            card.Children.Add(Ui.Bold(name ?? L("Nog niemand"), 14, name == null ? Theme.Solid(Theme.Amber) : null));
            foreach (var a in actions) card.Children.Add(Todo(a));
        }
        var add = Ui.Btn(L("Actie toevoegen"), () => doc.Edit(x => x.Actions.Add(new MeetingReport.Action { Text = L("Nieuwe actie"), Edited = true })), Glyph.Add);
        add.HorizontalAlignment = HorizontalAlignment.Left;
        card.Children.Add(add);
        return Ui.Card(card, L("Acties"), Glyph.Tasks, Theme.Pink);
    }

    private Grid Todo(MeetingReport.Action a)
    {
        void Change(Action<MeetingReport.Action> how) => doc.Edit(r => r.EditAction(a.Id, x => { how(x); x.Edited = true; }));
        var done = new CheckBox { IsChecked = a.Done, MinWidth = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(done, a.Text);
        done.Click += (_, _) => doc.Edit(r => r.EditAction(a.Id, x => x.Done = done.IsChecked == true));
        var who = MeetingLook.Plain(Ui.H(5, Ui.Icon(Glyph.Person, 11, Theme.Secondary), Ui.Label(MeetingReport.OwnerOf(a, doc.Transcript) ?? L("Wie?"), 12, Theme.Secondary)), () => { }, L("Wie?"));
        var menu = new MenuFlyout();
        void Owner(string name, string? id)
        {
            var i = new MenuFlyoutItem { Text = name };
            i.Click += (_, _) => Change(x => x.Owner = id);
            menu.Items.Add(i);
        }
        foreach (var s in doc.Transcript?.Speakers ?? []) Owner(doc.Transcript!.Name(s.Id), s.Id);
        menu.Items.Add(new MenuFlyoutSeparator());
        Owner(L("Nog niemand"), null);
        who.Flyout = menu;
        who.Padding = new Thickness(0, 1, 4, 1);
        var due = Editable.Make(a.Due ?? "", L("Wanneer?"), v => Change(x => { x.Due = v.Length == 0 ? null : v; x.Day = MeetingDates.Day(v, doc.Date); }), size: 12, emptyToo: true);
        var line = new WrapPanel { Gap = 12, RowGap = 2 };
        line.Children.Add(who);
        line.Children.Add(Ui.H(5, Ui.Icon("\uE787", 11, Theme.Secondary), due, a.Day is { } day ? Ui.Label("(" + day.ToString("ddd d MMM", MeetingText.Culture) + ")", 12, Theme.Secondary) : null));
        line.Children.Add(Sources(a.Sources, a.IsUnfounded, doc.Transcript, player));
        return Removable(Ui.Row("auto,*", 10, done, Ui.V(1, Editable.Make(a.Text, L("Actie"), v => Change(x => x.Text = v), struck: a.Done), line)), a.Id);
    }

    /// <summary>Where in the conversation it was said; a warning when that is nowhere.</summary>
    internal static FrameworkElement Sources(IReadOnlyList<int> sources, bool unfounded, MeetingTranscript? t, MeetingPlayer player)
    {
        if (unfounded) return Ui.H(5, Ui.Icon(Glyph.Warning, 11, Theme.Solid(Theme.Amber)), Ui.Label(L("niet teruggevonden"), 12, Theme.Solid(Theme.Amber))).Tip(L("De app vond geen plek in het gesprek waar dit gezegd is. Controleer het."));
        var o = Ui.H(4);
        foreach (var s in sources.Take(4).Select(id => t?[id]).OfType<MeetingTranscript.Segment>())
        {
            var link = MeetingLook.Time(s.Start, () => player.Play(s.Start), s.Text, 12);
            if (o.Children.Count == 0) link.Margin = new Thickness(-4, 0, 0, 0);
            o.Children.Add(link);
        }
        return o;
    }
}

/// <summary>Text that turns into a field with a double click or the pencil.</summary>
internal static class Editable
{
    /// <param name="emptyToo">An empty text is a value too; else it changes nothing.</param>
    public static Grid Make(string text, string empty, Action<string> save, string lead = "", double size = 14, Windows.UI.Text.FontWeight? weight = null, bool struck = false, bool emptyToo = false)
    {
        var shown = Ui.Label("", size, struck ? Theme.Secondary : null, weight, wrap: true);
        if (lead.Length > 0) shown.Inlines.Add(new Run { Text = lead + ": ", FontWeight = FontWeights.SemiBold });
        var run = new Run { Text = text.Length == 0 ? empty : text };
        if (text.Length == 0) run.Foreground = Theme.Secondary;
        shown.Inlines.Add(run);
        if (struck) shown.TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough;
        shown.LineHeight = size * 1.5;
        var g = new Grid { Background = new SolidColorBrush(Colors.Transparent), ColumnSpacing = 6 };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bool open = false;
        Button pen = null!;
        pen = Ui.IconBtn("\uE70F", () => Open(), L("Pas deze tekst aan")).At(0, 1);
        pen.Height = 22;
        pen.Width = 26;
        pen.Opacity = 0;
        pen.VerticalAlignment = VerticalAlignment.Top;
        g.PointerEntered += (_, _) => pen.Opacity = 0.7;
        g.PointerExited += (_, _) => pen.Opacity = 0;
        // (with the keyboard it is there too)
        pen.GotFocus += (_, _) => pen.Opacity = 1;
        pen.LostFocus += (_, _) => pen.Opacity = 0;
        g.Children.Add(shown);
        g.Children.Add(pen);
        g.DoubleTapped += (_, e) => { e.Handled = true; Open(); };
        return g;

        void Open()
        {
            if (open) return;
            open = true;
            var box = new TextBox { Text = text, PlaceholderText = empty, TextWrapping = TextWrapping.Wrap, FontSize = size, MinWidth = 120 }.At(0, 0, 1, 2);
            AutomationProperties.SetName(box, L("Pas deze tekst aan"));
            void Close(bool keep)
            {
                if (!open) return;
                open = false;
                g.Children.Remove(box);
                shown.Show(true);
                pen.Show(true);
                var now = box.Text.Trim();
                if (keep && now != text && (now.Length > 0 || emptyToo)) save(now);
            }
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is not (Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Escape)) return;
                e.Handled = true;
                Close(e.Key == Windows.System.VirtualKey.Enter);
            };
            box.LostFocus += (_, _) => Close(true);
            box.Loaded += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectionStart = box.Text.Length; };
            shown.Show(false);
            pen.Show(false);
            g.Children.Add(box);
        }
    }
}

/// <summary>The picture on the report's page. The app draws it from the report; nothing is written until the user asks.</summary>
internal sealed class PictureCard
{
    public Border View { get; }

    private readonly AppState app;
    private readonly MeetingDoc doc;
    private readonly Func<Meeting?> meeting;
    private readonly Image image = new() { MaxWidth = 900, Stretch = Stretch.Uniform };
    private readonly TextBlock problem = Ui.Label("", 13, Theme.Solid(Theme.Amber), wrap: true).Show(false);
    private int turn;

    public PictureCard(AppState app, MeetingDoc doc, Func<Meeting?> meeting)
    {
        this.app = app;
        this.doc = doc;
        this.meeting = meeting;
        var show = MeetingLook.Plain(new Border { CornerRadius = new CornerRadius(12), Child = image }, Enlarge, L("Afbeelding van het verslag")).Tip(L("Vergroot"));
        show.Padding = new Thickness(0);
        show.MaxWidth = 900;
        var tools = new WrapPanel { Gap = 8 };
        foreach (var b in new[]
        {
            Ui.Btn(L("Vergroot"), Enlarge, Glyph.Search), Ui.Btn(L("Kopieer"), Copy, Glyph.Copy), Ui.Btn(L("Bewaar als PNG…"), () => Save("png"), Glyph.Image), Ui.Btn(L("Bewaar als PDF…"), () => Save("pdf"), Glyph.Pdf),
        }) tools.Children.Add(b);
        View = Ui.Card(Ui.V(12, show, tools, problem), L("Afbeelding"), Glyph.Image, Theme.Violet);
        // drawn again when anything in it changed, so it is never behind the report
        doc.ReportChanged += Draw;
        doc.TranscriptChanged += Draw;
        Draw();
    }

    private Infographic? Info => doc.Report is { } r && meeting() is { } m ? new Infographic(r, m, doc.Transcript) : null;

    private void Say(string? why)
    {
        problem.Text = why ?? "";
        problem.Show(why != null);
    }

    private async void Draw()
    {
        int mine = ++turn;
        await Task.Delay(50);   // a name changes the text and the report: once is enough
        if (mine != turn || Info is not { } info) return;
        try
        {
            var png = await Task.Run(() => info.Png(1.25));
            if (mine != turn) return;
            var b = new BitmapImage();
            using var stream = new MemoryStream(png).AsRandomAccessStream();
            await b.SetSourceAsync(stream);
            if (mine == turn) { image.Source = b; Say(null); }
        }
        catch (Exception e) { App.Log(e); Say(L("De afbeelding kon niet worden gemaakt.")); }
    }

    private async void Enlarge()
    {
        if (image.Source is not { } source) return;
        var d = Ui.Dialog(app);
        d.Resources["ContentDialogMaxWidth"] = 1200.0;
        d.Resources["ContentDialogMaxHeight"] = 2000.0;
        var size = app.XamlRoot.Size;
        d.Content = new ScrollViewer
        {
            Width = Math.Min(size.Width - 120, 1100), Height = Math.Max(size.Height - 180, 300), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = new Image { Source = source, Stretch = Stretch.Uniform },
        };
        d.CloseButtonText = L("Sluiten");
        try { await d.ShowAsync(); }
        catch (System.Runtime.InteropServices.COMException e) { App.Log(e); }
    }

    private async void Copy()
    {
        if (Info is not { } info) return;
        try
        {
            var png = await Task.Run(() => info.Png());
            var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(png));
            stream.Seek(0);
            var p = new DataPackage();
            p.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
            Clipboard.SetContent(p);
            Say(null);
        }
        catch (Exception e) { App.Log(e); Say(L("De afbeelding kon niet worden gemaakt.")); }
    }

    private async void Save(string kind)
    {
        if (Info is not { } info || meeting() is not { } m) return;
        try
        {
            if (await MeetingLook.Place(app, m.Title, kind) is not { } to) return;
            await Task.Run(() => File.WriteAllBytes(to, kind == "pdf" ? info.Pdf() : info.Png()));
            Say(null);
        }
        catch (Exception e) { Say(L($"Het bestand kon niet worden gemaakt: {e.Message}")); }
    }
}

/// <summary>Questions about this recording only.</summary>
internal sealed class AskView
{
    public ScrollViewer View { get; }

    private readonly AppState app;
    private readonly MeetingDoc doc;
    private readonly MeetingPlayer player;
    private readonly TextBox box = new() { PlaceholderText = L("Bijvoorbeeld: wat spraken we af over de planning?"), TextWrapping = TextWrapping.Wrap };
    private readonly Button go, stop;
    private readonly ProgressRing ring = new() { Width = 18, Height = 18 };
    private readonly TextBlock note = Ui.Caption(), problem = Ui.Label("", 13, Theme.Solid(Theme.Amber), wrap: true);
    private readonly StackPanel answers = Ui.V(16);
    private int shown;

    public AskView(AppState app, MeetingDoc doc, MeetingPlayer player)
    {
        this.app = app;
        this.doc = doc;
        this.player = player;
        AutomationProperties.SetName(box, L("Vraag over dit gesprek"));
        go = Ui.Btn(L("Vraag"), Ask, Glyph.Send, Theme.Accent);
        stop = Ui.Btn(L("Stop"), doc.StopAsking, Glyph.Stop);
        box.TextChanged += (_, _) => Refresh();
        box.PreviewKeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Ask(); } };
        var body = Ui.V(16, Ui.Card(Ui.V(10, Ui.Row("*,auto,auto,auto", 10, box, ring, go, stop), note, problem), L("Vraag over dit gesprek"), Glyph.Chat), answers);
        body.Padding = new Thickness(0, 0, 12, 24);
        View = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        doc.Asked += Refresh;
        Refresh();
    }

    private bool Can => app.MeetingCanWrite && !app.MeetingWork.Busy && !doc.Asking && box.Text.Trim().Length > 0;

    private void Ask()
    {
        if (!Can) return;
        var q = box.Text.Trim();
        box.Text = "";
        _ = doc.Ask(q, app.MeetingWriterAsync);
    }

    public void Refresh()
    {
        go.IsEnabled = Can;
        go.Show(!doc.Asking);
        stop.Show(doc.Asking);
        ring.Show(doc.Asking);
        ring.IsActive = doc.Asking;
        var name = app.Host.SelectedModel?.Name ?? "";
        note.SetIfChanged(!app.MeetingCanWrite ? L("Hiervoor is een taalmodel nodig: download er een onder Modellen.")
            : app.MeetingWork.Busy ? L("Er wordt nog een gesprek verwerkt. Daarna kun je een vraag stellen.")
            : (app.EngineState.IsRunning ? L($"{name} antwoordt alleen uit dit gesprek.") : L($"{name} wordt gestart en antwoordt alleen uit dit gesprek.")) + " " + L("Vragen en antwoorden worden niet bewaard."));
        problem.SetIfChanged(doc.AskProblem ?? "");
        problem.Show(doc.AskProblem != null);
        for (; shown < doc.Answers.Count; shown++)
        {
            var a = doc.Answers[shown];
            answers.Children.Insert(0, Ui.Card(Ui.V(8, Ui.Label(a.Question, 15, null, FontWeights.SemiBold, wrap: true), Ui.Label(a.Answer, 14, null, wrap: true, select: true),
                ReportView.Sources(a.Sources, a.Sources.Count == 0, doc.Transcript, player))));
        }
    }
}
