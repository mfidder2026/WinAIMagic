using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using WinAIMagic.Core.Support;
using WinAIMagic.Engine;
using WinAIMagic.Studio.Meetings;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App.Views;

/// <summary>What the screens of Opnames share.</summary>
internal static class MeetingLook
{
    /// <summary>The red dot of a recording: in the sidebar and on the page; amber while it is paused.</summary>
    public static void Mark(Ellipse dot, MeetingRecorder r)
    {
        dot.Show(r.IsActive);
        if (!r.IsActive) return;
        bool paused = r.State == MeetingRecorder.Phase.Paused;
        dot.Fill = Theme.Solid(paused ? Theme.Amber : Theme.Red);
        var text = paused ? L("Opname gepauzeerd") : L("Er loopt een opname");
        dot.Tip(text);
        AutomationProperties.SetName(dot, text);
    }

    /// <summary>How far a recording is, in a few words.</summary>
    public static string State(Meeting m) => m.Stage switch
    {
        MeetingStage.Recording => L("Niet afgesloten"),
        MeetingStage.Recorded => L("Opgenomen"),
        MeetingStage.Transcribed => L("Tekst klaar"),
        _ => L("Verslag klaar"),
    };

    private static readonly Color[] Colors = [Theme.Cyan, Theme.Amber, Theme.Mint, Theme.Pink, Theme.Violet, Theme.Rgb(0x8C, 0xBF, 0xFF), Theme.Rgb(0xFF, 0x95, 0x00), Theme.Rgb(0x30, 0xB0, 0xC7)];
    /// <summary>Everybody's own colour, in the text and at the right.</summary>
    public static Color Speaker(string id, MeetingTranscript t) => Colors[Math.Max(t.Speakers.FindIndex(s => s.Id == id), 0) % Colors.Length];

    public static string Clock(double seconds) => MeetingText.Clock(seconds);

    /// <summary>A line with a sign before it that wraps.</summary>
    public static Grid Notice(string text, string icon, Color color, Action? close = null)
    {
        var sign = Ui.Icon(icon, 14, Theme.Solid(color));
        sign.VerticalAlignment = VerticalAlignment.Top;
        sign.Margin = new Thickness(0, 3, 0, 0);
        return Ui.Row("auto,*,auto", 10, sign, Ui.Label(text, 13, close == null ? Theme.Solid(color) : null, wrap: true), close == null ? null : Ui.IconBtn(Glyph.Close, close, L("Sluiten")));
    }

    public static Border NoticeCard(string text, string icon, Color color, Action close)
    {
        var b = Ui.Rounded(Theme.Solid(color, 0.12), 12, Notice(text, icon, color, close));
        b.Padding = new Thickness(12, 8, 8, 8);
        return b;
    }

    /// <summary>A button without a frame: a row of a list.</summary>
    public static Button Plain(UIElement content, Action click, string name)
    {
        var b = new Button
        {
            Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 4, 6, 4),
        };
        b.Click += (_, _) => click();
        AutomationProperties.SetName(b, name);
        return b;
    }

    /// <summary>A time that plays from there.</summary>
    public static HyperlinkButton Time(double seconds, Action go, string? tip = null, double size = 13)
    {
        var b = new HyperlinkButton { Content = Clock(seconds), FontSize = size, Padding = new Thickness(4, 1, 4, 1), VerticalAlignment = VerticalAlignment.Top };
        b.Click += (_, _) => go();
        AutomationProperties.SetName(b, L("Luister vanaf hier") + " " + Clock(seconds));
        return b.Tip(tip ?? L("Luister vanaf hier"));
    }

    /// <summary>Asks where, and warns when that place leaves this PC. Null: not now.</summary>
    public static async Task<string?> Place(AppState app, string title, string ending)
    {
        var to = NativePickers.Save(WinRT.Interop.WindowNative.GetWindowHandle(app.Window), MeetingExport.FileName(title) + "." + ending, "." + ending);
        if (to == null) return null;
        if (!await Task.Run(() => MeetingExport.IsCloud(to))) return to;
        return await Ui.Ask(app, L("Naar een map in de cloud?"), L("Deze map wordt gekopieerd naar OneDrive of een andere clouddienst. Het gesprek blijft dan niet alleen op deze pc."),
            L("Toch bewaren")) == ContentDialogResult.Primary ? to : null;
    }
}

/// <summary>The page Opnames: record a conversation, and find it back.</summary>
public sealed class MeetingsPage : IPage
{
    public FrameworkElement View => host;

    private readonly AppState app;
    private readonly Grid host = new() { AllowDrop = true, Background = new SolidColorBrush(Colors.Transparent) };
    private readonly ScrollViewer library;
    private readonly StackPanel notes = Ui.V(10), interrupted = Ui.V(10), rows = Ui.V(2);
    private readonly Border recording = new();
    private readonly TextBox search = new() { PlaceholderText = L("Zoek in titels, teksten en verslagen…"), MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 380 };
    private readonly TextBlock none = Ui.Label("", 13, Theme.Secondary, wrap: true);
    private readonly StackPanel bringing;
    private readonly Button start, import;
    private readonly Border offer = new();
    private CallWatch.Offer? shownOffer;
    private readonly Dictionary<Guid, (ProgressRing Ring, TextBlock State)> states = [];
    private IReadOnlyDictionary<Guid, IReadOnlyList<MeetingStore.Hit>> found = new Dictionary<Guid, IReadOnlyList<MeetingStore.Hit>>();
    private MeetingPage? open;
    private string shownList = "?", shownNotes = "?", shownInterrupted = "?";
    private string? problem;
    private bool unencrypted, bringingIn;
    private int typedLast;

    public MeetingsPage(AppState app)
    {
        this.app = app;
        var settings = Ui.IconBtn(Glyph.Settings, () => { }, L("Instellingen van Opnames"));
        settings.Click += (_, _) => ChatUi.Popover(SettingsPanel(), 420).ShowAt(settings);
        import = Ui.Btn(L("Importeer…"), Choose, Glyph.Download).Tip(L("Een opname uit een bestand: m4a, mp3 of wav"));
        start = Ui.Btn(L("Nieuwe opname"), () => { }, Glyph.Mic, Theme.Red).Tip(L("In de ruimte: je microfoon. Online gesprek: je microfoon en het geluid van Teams, Zoom of een andere app."));
        var kinds = new MenuFlyout();
        void Kind(string text, string icon, bool online)
        {
            var i = new MenuFlyoutItem { Text = text, Icon = Ui.Icon(icon) };
            i.Click += (_, _) => app.Recorder.Start(online);
            kinds.Items.Add(i);
        }
        Kind(L("In de ruimte"), Glyph.People, false);
        Kind(L("Online gesprek"), Glyph.Video, true);
        start.Flyout = kinds;
        search.TextChanged += (_, _) => Search();
        AutomationProperties.SetName(search, L("Zoek in titels, teksten en verslagen…"));
        var ring = new ProgressRing { Width = 16, Height = 16 };
        bringing = Ui.H(8, ring, Ui.Label(L("Het bestand wordt overgenomen…"), 13, Theme.Secondary)).Show(false);
        library = Ui.Page(
            Ui.PageHead(Ui.PageIcon(Glyph.Mic), L("Opnames"), Ui.Label(L("Neem een gesprek op en vind het terug. Alles blijft op deze pc."), 14, Theme.Secondary, wrap: true), settings, import, start),
            notes, offer, recording, interrupted,
            Ui.Card(Ui.V(10, search, none, rows, bringing), L("Alle opnames"), Glyph.Bullets, Theme.Violet));
        host.Children.Add(library);
        host.DragOver += (_, e) => e.AcceptedOperation = open == null && e.DataView.Contains(StandardDataFormats.StorageItems) ? DataPackageOperation.Copy : DataPackageOperation.None;
        host.Drop += async (_, e) =>
        {
            if (open != null || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var wait = e.GetDeferral();
            try { BringIn([.. (await e.DataView.GetStorageItemsAsync()).Select(i => i.Path).Where(p => p.Length > 0)]); }
            catch (System.Runtime.InteropServices.COMException x) { App.Log(x); }
            finally { wait.Complete(); }
        };
        app.Watch(host, Refresh);
        if (!Settings.Shared.MeetingsBitLockerSeen) _ = LookAtDisk();
    }

    /// <summary>Whether Windows says that the disk is not encrypted; not when it does not say.</summary>
    private async Task LookAtDisk()
    {
        try
        {
            const string name = "System.Volume.BitLockerProtection";
            var drive = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(System.IO.Path.GetPathRoot(app.Meetings.Root));
            var said = await drive.Properties.RetrievePropertiesAsync([name]);
            unencrypted = said.TryGetValue(name, out var v) && v != null && Convert.ToInt32(v) == 2;
            if (unencrypted) Refresh();
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or ArgumentException or InvalidCastException or FormatException) { }
    }

    // MARK: - what is there

    private void Refresh()
    {
        open?.Refresh();
        if (open != null) return;
        var r = app.Recorder;
        start.IsEnabled = !r.IsActive;
        import.IsEnabled = !bringingIn;
        bringing.Show(bringingIn);

        var why = problem ?? r.Problem;
        if (shownNotes != $"{why}|{unencrypted}")
        {
            shownNotes = $"{why}|{unencrypted}";
            notes.Children.Clear();
            if (why != null) notes.Children.Add(MeetingLook.NoticeCard(why, Glyph.Warning, Theme.Pink, () => { problem = null; r.Problem = null; Refresh(); }));
            if (unencrypted)
                notes.Children.Add(MeetingLook.NoticeCard(L("BitLocker staat uit op deze schijf. Wie de pc of de schijf in handen krijgt, kan je opnames dan lezen. Zet de versleuteling aan in Windows Instellingen → Privacy en beveiliging."),
                    Glyph.Lock, Theme.Amber, () => { unencrypted = false; Settings.Shared.MeetingsBitLockerSeen = true; Refresh(); }));
        }
        notes.Show(notes.Children.Count > 0);

        if (app.CallOffers.Offer != shownOffer)
        {
            shownOffer = app.CallOffers.Offer;
            offer.Child = shownOffer == null ? null : Offer(shownOffer);
        }
        offer.Show(shownOffer != null);

        if (r.IsActive && recording.Child == null) recording.Child = new RecordingCard(app, id => Open(id)).View;
        else if (!r.IsActive) recording.Child = null;
        recording.Show(r.IsActive);

        var broken = app.Meetings.Interrupted;
        var list = string.Join("|", broken.Select(m => m.Id + m.Title));
        if (list != shownInterrupted)
        {
            shownInterrupted = list;
            interrupted.Children.Clear();
            foreach (var m in broken) interrupted.Children.Add(Interrupted(m));
        }
        interrupted.Show(broken.Count > 0);
        ShowList();
    }

    /// <summary>The same question as the notification.</summary>
    private Border Offer(CallWatch.Offer o)
    {
        Button Answer(string text, CallOffers.Answer a, Color? tint = null) => Ui.Btn(text, () => app.CallOffers.Reply(a), null, tint);
        var tint = o.Start ? Theme.Accent : Theme.Amber;
        var b = Ui.Rounded(Theme.Solid(tint, 0.10), 14, Ui.Row("auto,*,auto,auto,auto", 12, Ui.Icon(o.Start ? Glyph.Video : Glyph.HangUp, 20, Theme.Solid(tint)),
            Ui.V(2, Ui.Bold(o.Start ? L($"{o.App.Name} gebruikt de microfoon") : L($"Is het gesprek in {o.App.Name} voorbij?")),
                Ui.Caption(o.Start ? L("Dit gesprek opnemen? Vertel het dan aan iedereen.") : L("De opname loopt nog."))),
            o.Start ? Answer(L("Nooit voor deze app"), CallOffers.Answer.Never) : null,
            Answer(o.Start ? L("Niet nu") : L("Ga door"), CallOffers.Answer.No),
            Answer(o.Start ? L("Opnemen") : L("Stop de opname"), CallOffers.Answer.Yes, Theme.Red)));
        b.Padding = new Thickness(14);
        return b;
    }

    private Border Interrupted(Meeting m)
    {
        var recover = Ui.Btn(L("Herstel"), () => { }, null, Theme.Amber);
        recover.Click += async (_, _) =>
        {
            recover.IsEnabled = false;
            try { await app.Meetings.Recover(m.Id); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or MeetingException) { problem = e.Message; recover.IsEnabled = true; Refresh(); }
        };
        var b = Ui.Rounded(Theme.Solid(Theme.Amber, 0.10), 14, Ui.Row("auto,*,auto,auto", 12, Ui.Icon(Glyph.Refresh, 18, Theme.Solid(Theme.Amber)),
            Ui.V(2, Ui.Bold(m.Title), Ui.Caption(L("Deze opname is niet afgesloten: de app stopte halverwege. Wat er was opgenomen, staat nog op de schijf."))),
            Ui.Btn(L("Verwijderen"), () => _ = AskDelete(m.Id)), recover));
        b.Padding = new Thickness(14);
        return b;
    }

    private void ShowList()
    {
        var done = app.Meetings.Meetings.Where(m => m.Stage != MeetingStage.Recording).ToList();
        var titles = MeetingStore.Matching(search.Text, done).Select(m => m.Id).ToHashSet();
        var shown = done.Where(m => titles.Contains(m.Id) || found.ContainsKey(m.Id)).ToList();
        search.Show(done.Count > 0);
        none.SetIfChanged(done.Count == 0 ? L("Nog geen opnames. Druk op Nieuwe opname, of sleep een geluidsbestand hierheen.") : L("Niets gevonden. Probeer een ander woord."));
        none.Show(shown.Count == 0);
        var now = string.Join("\n", shown.Select(m => $"{m.Id}{m.Title}{m.Duration}{string.Join("|", (found.GetValueOrDefault(m.Id) ?? []).Select(h => h.Segment + h.Snippet))}"));
        if (now != shownList)
        {
            shownList = now;
            rows.Children.Clear();
            states.Clear();
            foreach (var m in shown)
            {
                rows.Children.Add(Row(m));
                foreach (var h in found.GetValueOrDefault(m.Id) ?? []) rows.Children.Add(Hit(m.Id, h));
            }
        }
        foreach (var m in shown)
        {
            if (!states.TryGetValue(m.Id, out var s)) continue;
            bool busy = app.MeetingWork.IsBusy(m.Id);
            s.State.SetIfChanged(busy ? app.MeetingWork.Text(m.Id) : MeetingLook.State(m));
            s.Ring.Show(busy);
            s.Ring.IsActive = busy;
        }
    }

    private Button Row(Meeting m)
    {
        var ring = new ProgressRing { Width = 14, Height = 14, IsActive = false };
        var state = Ui.Label("", 12, Theme.Secondary);
        states[m.Id] = (ring, state);
        var time = Ui.Label(MeetingLook.Clock(m.Duration), 13, Theme.Secondary);
        time.TextAlignment = TextAlignment.Right;
        var b = MeetingLook.Plain(Ui.Row("22,*,auto,auto,64", 12, Ui.Icon(m.Imported == true ? Glyph.Download : m.Online == true ? Glyph.Video : Glyph.Sound, 15, Theme.Solid(Theme.Accent)),
            Ui.V(1, Ui.Label(m.Title, 14), Ui.Label(m.Date.ToString("f", MeetingText.Culture), 12, Theme.Secondary)), ring, state, time), () => Open(m.Id), m.Title);
        b.Padding = new Thickness(6, 8, 6, 8);
        var menu = new MenuFlyout();
        var delete = new MenuFlyoutItem { Text = L("Verwijderen"), Icon = Ui.Icon(Glyph.Trash) };
        delete.Click += (_, _) => _ = AskDelete(m.Id);
        menu.Items.Add(delete);
        b.ContextFlyout = menu;
        return b;
    }

    private Button Hit(Guid id, MeetingStore.Hit h)
    {
        // the words found stand out
        var text = Ui.Label("", 13, Theme.Secondary, wrap: true);
        text.MaxLines = 2;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        var parts = h.Snippet.Replace('\u0003', '\u0002').Split('\u0002');
        for (int i = 0; i < parts.Length; i++)
        {
            var run = new Run { Text = parts[i] };
            if (i % 2 == 1) { run.FontWeight = FontWeights.SemiBold; run.Foreground = Theme.Solid(Theme.Accent); }
            text.Inlines.Add(run);
        }
        var b = MeetingLook.Plain(Ui.Row("auto,*", 8, Ui.Icon(h.Segment == null ? Glyph.Document : Glyph.Chat, 12, Theme.Tertiary), text), () => Open(id, h.Segment), string.Concat(parts));
        b.Margin = new Thickness(34, 0, 0, 0);
        return b;
    }

    /// <summary>Not at every letter.</summary>
    private async void Search()
    {
        int mine = ++typedLast;
        await Task.Delay(200);
        if (mine != typedLast) return;
        var typed = search.Text;
        var hits = await app.Meetings.Find(typed);
        if (mine != typedLast) return;
        found = hits;
        Refresh();
    }

    // MARK: - open and delete

    /// <param name="segment">The paragraph a search led to.</param>
    internal MeetingPage? Open(Guid id, int? segment = null)
    {
        if (app.Meetings[id] == null) return null;
        Back();
        open = new MeetingPage(app, id, segment, () => { Back(); Refresh(); }, () => _ = AskDelete(id));
        library.Show(false);
        host.Children.Add(open.View);
        return open;
    }

    private void Back()
    {
        if (open == null) return;
        open.Close();
        host.Children.Remove(open.View);
        open = null;
        library.Show(true);
    }

    private async Task AskDelete(Guid id)
    {
        if (app.Meetings[id] is not { } m) return;
        try
        {
            if (await Ui.Ask(app, L("Deze opname verwijderen?"), L($"'{m.Title}' verdwijnt helemaal: het geluid, de tekst en het verslag. Dit kun je niet ongedaan maken."), L("Verwijderen"), danger: true) != ContentDialogResult.Primary) return;
        }
        catch (System.Runtime.InteropServices.COMException e) { App.Log(e); return; }   // another dialog is open
        app.MeetingWork.Cancel(id);
        if (open?.Id == id) Back();
        // the work and the player let go of the files a moment later
        for (int i = 0; ; i++)
        {
            try
            {
                if (!app.MeetingWork.IsBusy(id) || i >= 25) { app.Meetings.Delete(id); break; }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (i >= 25) { problem = e.Message; break; }
            }
            await Task.Delay(200);
        }
        Refresh();
    }

    // MARK: - files

    private void Choose() => BringIn(NativePickers.Files(WinRT.Interop.WindowNative.GetWindowHandle(app.Window), true, [.. MeetingStore.Importable]));

    private async void BringIn(IReadOnlyList<string> files)
    {
        if (files.Count == 0 || bringingIn) return;
        bringingIn = true;
        problem = null;
        Refresh();
        foreach (var f in files)
        {
            try { await app.Meetings.BringIn(f); }
            catch (Exception e) { problem = $"{System.IO.Path.GetFileName(f)}: {e.Message}"; }
        }
        bringingIn = false;
        Refresh();
    }

    private StackPanel SettingsPanel()
    {
        var s = Settings.Shared;
        var o = Ui.V(14, SettingsDialog.Toggle(L("Na het stoppen meteen verwerken"), s.MeetingsAuto, v => s.MeetingsAuto = v,
            L("Maakt na elke opname vanzelf het transcript en het verslag. Daarvoor start de app het gekozen taalmodel.")),
            SettingsDialog.Toggle(L("Vraag bij een online gesprek of ik wil opnemen"), s.MeetingsOffer, v => { s.MeetingsOffer = v; app.ApplyCallOffers(); },
                L("Zodra Teams, Zoom, Webex of een browser de microfoon gebruikt, krijg je een stille melding. Opnemen begint nooit vanzelf. De app leest geen venstertitels en blijft bij de klok staan.")));
        if (s.MeetingsNever.Length > 0)
        {
            var never = string.Join(", ", s.MeetingsNever.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(id => CallApp.All.FirstOrDefault(a => a.Id == id)?.Name ?? id).Distinct());
            var line = Ui.Row("*,auto", 8, Ui.Caption(L($"Nooit voor: {never}")));
            var clear = Ui.Btn(L("Wis"), () => { s.MeetingsNever = ""; line.Show(false); });
            Grid.SetColumn(clear, 1);
            line.Children.Add(clear);
            o.Children.Add(line);
        }
        o.Children.Add(KeepSound());
        o.Children.Add(Ui.Divider());
        o.Children.Add(new SpeechModelsRow(app).View);
        o.Width = 380;
        return o;
    }

    /// <summary>How long the sound stays. Sound that is too old already goes at once, so that is asked first.</summary>
    private StackPanel KeepSound()
    {
        var s = Settings.Shared;
        (string Text, int Days)[] times = [(L("Altijd"), -1), .. MeetingStore.SoundDays.Select(d => (d == 0 ? L("Tot de tekst klaar is") : L($"{d} dagen"), d))];
        ComboBox pick = null!;
        bool back = false;
        void Chosen(int days)
        {
            s.MeetingsKeepSound = days;
            _ = Task.Run(() => app.Meetings.DropOldSound(days, app.MeetingWork.IsBusy));
        }
        pick = SettingsDialog.Pick(times, s.MeetingsKeepSound, days =>
        {
            if (back || days == s.MeetingsKeepSound) return;
            int n = app.Meetings.SoundToDrop(days).Count;
            if (n == 0) { Chosen(days); return; }
            // the list shows what is still chosen, until there is a yes
            back = true;
            pick.SelectedIndex = Array.FindIndex(times, t => t.Days == s.MeetingsKeepSound);
            back = false;
            Ui.AskAt(pick, L("Geluid nu wissen?"), L($"Aantal opnames waarvan het geluid al ouder is: {n}. Dat geluid wordt meteen gewist en is niet terug te halen. De teksten en verslagen blijven."), L("Wis het geluid"), () =>
            {
                Chosen(days);
                back = true;
                pick.SelectedIndex = Array.FindIndex(times, t => t.Days == days);
                back = false;
            });
        });
        AutomationProperties.SetName(pick, L("Geluid bewaren"));
        return Ui.V(4, Ui.Row("*,auto", 10, Ui.Label(L("Geluid bewaren"), 14), pick),
            Ui.Caption(L("Daarna wist de app het geluid; de tekst en het verslag blijven. Een opname zonder tekst houdt altijd haar geluid.")));
    }
}

/// <summary>The recording being made: the time, the sound coming in, and the buttons.</summary>
internal sealed class RecordingCard
{
    public FrameworkElement View { get; }

    /// <summary>How loud it is, in bars that light up.</summary>
    private sealed class Meter
    {
        private const int Bars = 24;
        public StackPanel View { get; } = Ui.H(3);
        private readonly Border[] bars = new Border[Bars];
        private int lit = -1;

        public Meter(double height, string name)
        {
            View.VerticalAlignment = VerticalAlignment.Center;
            for (int i = 0; i < Bars; i++) View.Children.Add(bars[i] = new Border { Width = 5, Height = height, CornerRadius = new CornerRadius(2) });
            AutomationProperties.SetName(View, name);
        }

        public void Show(float level)
        {
            int now = (int)Math.Ceiling(Math.Clamp(level, 0, 1) * Bars);
            if (now == lit) return;
            lit = now;
            for (int i = 0; i < Bars; i++)
                bars[i].Background = i < now ? Theme.Solid(i > Bars * 9 / 10 ? Theme.Pink : i > Bars * 7 / 10 ? Theme.Amber : Theme.Mint) : Theme.Solid(Colors.White, 0.10);
        }
    }

    private readonly Meter meter;
    /// <summary>Of an online conversation: the sound of the others, whose it is, and what is wrong with it.</summary>
    private readonly Meter? theirMeter;
    private readonly DropDownButton? whose;
    private readonly TextBlock trouble = Ui.Label("", 13, Theme.Solid(Theme.Amber), wrap: true);
    private readonly AppState app;
    private readonly Ellipse dot = new() { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock clock = Ui.Label("0:00", 44, null, FontWeights.Bold, display: true), microphone = Ui.Label("", 12, Theme.Secondary), marks = Ui.Label("", 12, Theme.Secondary),
        gaps = Ui.Label("", 12, Theme.Secondary), warning = Ui.Label("", 13, Theme.Solid(Theme.Amber), wrap: true);
    private readonly Button pause;
    private bool? paused;

    public RecordingCard(AppState app, Action<Guid> stopped)
    {
        this.app = app;
        var r = app.Recorder;
        bool online = r.Meeting?.Online == true;
        meter = new Meter(online ? 14 : 34, L("Geluidsniveau"));
        FrameworkElement level = meter.View;
        if (online)
        {
            theirMeter = new Meter(14, L("Geluidsniveau van de anderen"));
            level = Ui.V(6, Ui.H(8, Ui.Icon(Glyph.Mic, 13, Theme.Secondary), meter.View), Ui.H(8, Ui.Icon(Glyph.Speaker, 13, Theme.Secondary), theirMeter.View));
            level.VerticalAlignment = VerticalAlignment.Center;
            whose = new DropDownButton { Padding = new Thickness(8, 2, 8, 2), FontSize = 12 };
            var menu = new MenuFlyout();
            menu.Opening += (_, _) =>
            {
                menu.Items.Clear();
                void Add(string name, CallApp? a)
                {
                    var i = new RadioMenuFlyoutItem { Text = name, IsChecked = r.App == a };
                    i.Click += (_, _) => r.Take(a);
                    menu.Items.Add(i);
                }
                Add(L("Alle apps"), null);
                menu.Items.Add(new MenuFlyoutSeparator());
                foreach (var a in AppSounds.Open()) Add(a.Name, a);
            };
            whose.Flyout = menu;
            whose.Tip(L("Kies van welke app het geluid wordt opgenomen"));
        }
        pause = Ui.Btn("", () => { if (r.State == MeetingRecorder.Phase.Paused) r.Resume(); else r.Pause(); });
        var title = new TextBox { Text = r.Meeting?.Title ?? "", PlaceholderText = L("Titel van het gesprek") };
        title.TextChanged += (_, _) => r.Rename(title.Text);
        AutomationProperties.SetName(title, L("Titel van het gesprek"));
        var informed = new CheckBox
        {
            IsChecked = r.Meeting?.Informed == true,
            Content = Ui.V(2, Ui.Label(L("Alle deelnemers weten dat ik opneem"), 14), Ui.Caption(online ? L("Zij zien in Teams of Zoom niet dat je opneemt: zeg het zelf, ook tegen wie later binnenkomt. Bij sommige bedrijven mag het niet.")
                : L("Vertel het voordat je begint. Bij sommige bedrijven mag opnemen niet."))),
        };
        informed.Click += (_, _) => r.SetInformed(informed.IsChecked == true);
        clock.MinWidth = 110;
        View = Ui.Card(Ui.V(12,
            Ui.Row("auto,auto,auto,*,auto,auto,auto", 14, dot, clock, level, null,
                Ui.Btn(L("Markeer"), r.Mark, Glyph.Star).Tip(L("Onthoudt dit moment, zodat je het terugvindt")), pause,
                Ui.Btn(L("Stop"), () => { if (r.Stop() is { } m) stopped(m.Id); }, Glyph.Stop, Theme.Red)),
            title, Ui.H(16, Ui.H(5, Ui.Icon(Glyph.Mic, 12, Theme.Secondary), microphone), whose, marks, gaps), warning, trouble,
            online ? Ui.Row("auto,*", 6, Ui.Icon(Glyph.Headphones, 12, Theme.Secondary), Ui.Caption(L("Met een koptelefoon hoort je microfoon de anderen niet; dan klopt beter wie wat zei."))) : null, informed), glow: Theme.Red);
        View.Loaded += (_, _) => app.RecordTick += Tick;
        View.Unloaded += (_, _) => app.RecordTick -= Tick;
        app.Watch(View, Refresh);
        Refresh();
    }

    private void Tick()
    {
        var r = app.Recorder;
        clock.SetIfChanged(MeetingLook.Clock(r.Seconds));
        meter.Show(r.Level);
        theirMeter?.Show(r.OthersLevel);
    }

    private void Refresh()
    {
        var r = app.Recorder;
        if (r.Meeting is not { } m) return;
        Tick();
        MeetingLook.Mark(dot, r);
        bool stopped = r.State == MeetingRecorder.Phase.Paused;
        if (paused != stopped)
        {
            paused = stopped;
            var text = stopped ? L("Ga verder") : L("Pauze");
            pause.Content = Ui.H(7, Ui.Icon(stopped ? Glyph.Play : Glyph.Pause, 13), Ui.Label(text, 13));
            AutomationProperties.SetName(pause, text);
        }
        microphone.SetIfChanged(r.Microphone);
        marks.SetIfChanged(m.Marks.Count > 0 ? L($"{m.Marks.Count} gemarkeerd") : "");
        gaps.SetIfChanged(m.Gaps.Count > 0 ? L($"{m.Gaps.Count} keer onderbroken") : "");
        warning.SetIfChanged(r.Warning ?? "");
        warning.Show(r.Warning != null);
        if (whose == null) return;
        var from = r.OthersFrom.Length > 0 ? r.OthersFrom : r.App?.Name ?? L("alle apps");
        var line = L($"Geluid van {from}");
        if (whose.Content as string != line) whose.Content = line;
        trouble.SetIfChanged(r.Trouble switch
        {
            null => "",
            { Failed: { } why } => L($"Het geluid van de anderen wordt niet opgenomen, je microfoon wel. {why}"),
            _ => L($"Er is geluid van {from}, maar het komt niet binnen. Kies hierboven een andere app, of 'Alle apps'."),
        });
        trouble.Show(r.Trouble != null);
    }
}

/// <summary>The download of the speech models, with what they are and under which licence.</summary>
internal sealed class SpeechModelsRow
{
    public StackPanel View { get; }

    // (what the catalog's files are; their pages come from the addresses the app downloads from)
    private static readonly (string Name, string Maker, string Licence)[] About =
    [
        ("Whisper large-v3-turbo", "OpenAI", "MIT"), ("Segmentation 3.0", "pyannote", "MIT"), ("ResNet34-LM", "WeSpeaker", "CC BY 4.0"), ("Silero VAD 6.2", "Silero", "MIT"),
    ];

    public SpeechModelsRow(AppState app)
    {
        var store = app.Host.Store;
        var models = store.Catalog.Speech;
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Width = 110, VerticalAlignment = VerticalAlignment.Center };
        var percent = Ui.Label("", 12, Theme.Secondary);
        long Left() => models.Where(m => !store.StatusOf(m.Id).IsComplete).Sum(m => (long)m.TotalSize);
        var download = Ui.Btn(L($"Download {(Left() + 500_000) / 1_000_000} MB"), () => { foreach (var m in models) if (!store.StatusOf(m.Id).IsComplete) store.StartDownload(m.Id); }, Glyph.Download, Theme.Violet);
        var stop = Ui.Btn(L("Stop"), () => { foreach (var m in models) store.StopDownload(m.Id); });
        var error = Ui.Label("", 12, Theme.Solid(Theme.Amber), wrap: true);
        Button remove = null!;
        remove = Ui.Btn(L("Verwijder"), () => Ui.AskAt(remove, L("De spraakmodellen verwijderen?"),
            L("Je opnames en teksten blijven. Voor een nieuw transcript, en om een vraag in te spreken, download je ze opnieuw."), L("Verwijder"), () =>
            {
                foreach (var m in models) if (store.DeleteModel(m.Id) is { } why) { error.Text = why; error.Show(true); }
                app.Notify();
            }));
        View = Ui.V(6, Ui.Row("*,auto", 10, Ui.Bold(L("Spraakmodellen")), Ui.H(8, bar, percent, stop, download, remove)),
            Ui.Caption(L("Eén keer nodig. Ze draaien op deze pc; je opnames gaan nergens heen.")));
        foreach (var (file, about) in models.SelectMany(m => m.Files).Zip(About))
        {
            var line = Ui.Caption();
            line.Inlines.Add(new Run { Text = $"{about.Name} · {about.Maker} · {about.Licence} " });
            var link = new Hyperlink { NavigateUri = new Uri(string.Join('/', file.Url.Split('/').Take(5))) };
            link.Inlines.Add(new Run { Text = L("bron") });
            line.Inlines.Add(link);
            View.Children.Add(line);
        }
        View.Children.Add(error);
        void Refresh()
        {
            var busy = models.Where(m => store.Downloading.Contains(m.Id)).ToList();
            bool ready = Left() == 0;
            double all = models.Sum(m => (double)m.TotalSize), part = all <= 0 ? 0 : models.Sum(m => Math.Clamp(store.StatusOf(m.Id).Fraction, 0, 1) * m.TotalSize) / all;
            bar.Value = part;
            percent.SetIfChanged($"{(int)(part * 100)}%");
            foreach (var e in new UIElement[] { bar, percent, stop }) e.Show(busy.Count > 0);
            download.Show(!ready && busy.Count == 0);
            remove.Show(ready);
            remove.IsEnabled = !app.MeetingWork.Busy;
            var why = models.Select(m => store.LastError.TryGetValue(m.Id, out var e) ? e : null).FirstOrDefault(e => e != null);
            if (why != null) error.SetIfChanged(why);
            error.Show(error.Text.Length > 0 && busy.Count == 0);
        }
        app.Watch(View, Refresh);
        Refresh();
    }
}
