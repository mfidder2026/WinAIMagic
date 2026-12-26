using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.UI;
using WinAIMagic.Core.Support;
using WinAIMagic.Engine;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App.Views;

/// <summary>Instellingen as Windows' own Settings shows them: a list of panes at the left with a coloured icon, and the pane beside it with
/// its title on top. Every switch says right below it what it does. A choice counts at once.</summary>
public static class SettingsDialog
{
    /// <param name="Id">For the setting that remembers the pane, and for --dialog=settings:id.</param>
    private sealed record Pane(string Id, string Title, string Subtitle, string Icon, Color Color, Func<FrameworkElement> Build);

    /// <summary>The panes in the order of the list: a new pane is one line here.</summary>
    private static Pane[] Panes(AppState app) =>
    [
        new("chat", L("Chat"), L("Taal, nadenken en hoe het model antwoordt"), Glyph.Chat, Theme.Accent, ChatTab),
        new("memory", L("Geheugen"), L("Wat het model over gesprekken heen onthoudt"), Glyph.Library, Theme.Rgb(0x2B, 0xB3, 0xA3), () => new MemoryPane(app).View),
        new("workspace", L("Werkmap"), L("Bestanden en commando's in een map op deze pc"), Glyph.Folder, Theme.Amber, () => WorkspaceTab(app)),
        new("engine", L("Engine"), L("Context, snelheid, geheugen en de server"), Glyph.Cpu, Theme.Violet, () => EngineTab(app)),
        new("system", L("Systeembeheer"), L("Skills, de app zelf en deze pc"), Glyph.Gears, Theme.Rgb(0x8E, 0x92, 0xA3), () => SystemTab(app)),
        new("connectors", L("Connectors"), L("Andere programma's als gereedschap (MCP)"), Glyph.Connect, Theme.Rgb(0x2F, 0xC9, 0x7F), () => new ConnectorsTab(app).View),
        new("tasks", L("Taken"), L("Heartbeat, taken en het systeemvak"), Glyph.Tasks, Theme.Rgb(0xFF, 0x8A, 0x2B), () => TasksTab(app)),
        new("agent", L("Agent"), L("Mail, de browser, programma's en spraak"), Glyph.Robot, Theme.Pink, () => new AgentTab(app).View),
        new("telegram", L("Telegram"), L("Met het model praten via Telegram"), Glyph.Send, Theme.Rgb(0x22, 0xB4, 0xD6), () => new TelegramTab(app).View),
        new("share", L("Delen"), L("Collega's en VS Code op het netwerk"), Glyph.Share, Theme.Rgb(0x2F, 0x6F, 0xE4), () => new SharePane(app).View),
    ];

    private static bool open;

    /// <summary>Opens at a pane (its id), or at the one that was open last.</summary>
    public static async void Show(AppState app, string? pane = null, double scrollTo = 0)
    {
        if (open) return;
        open = true;
        // as high as the window allows, up to what the longest pane is read well in
        var host = new Grid { Width = 880, Height = Math.Clamp(app.XamlRoot.Size.Height - 150, 500, 720) };
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        host.ColumnDefinitions.Add(new ColumnDefinition());
        var dialog = Ui.Dialog(app);
        dialog.CloseButtonText = L("Sluiten");
        dialog.Content = host;
        dialog.Resources["ContentDialogMaxWidth"] = 940.0;
        dialog.Resources["ContentDialogMaxHeight"] = 900.0;
        if (pane != null) Settings.Shared.SettingsPane = pane;
        Fill(host, app);
        // a new language shows here at once too
        void OnLanguage()
        {
            dialog.CloseButtonText = L("Sluiten");
            Fill(host, app);
        }
        app.LanguageChanged += OnLanguage;
        if (scrollTo > 0) host.Loaded += (_, _) => host.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<ScrollViewer>()).First().ChangeView(null, scrollTo, null, true);
        await dialog.ShowAsync();
        app.LanguageChanged -= OnLanguage;
        open = false;
    }

    private static void Fill(Grid host, AppState app)
    {
        host.Children.Clear();
        var panes = Panes(app);
        var list = new ListView { SelectionMode = ListViewSelectionMode.Single, Margin = new Thickness(-8, 0, 10, 0) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(list, L("Instellingen"));
        foreach (var p in panes)
        {
            var item = new ListViewItem { Content = Ui.H(10, PaneIcon(p.Icon, p.Color, 24), Ui.Label(p.Title, 14)), MinHeight = 38, Padding = new Thickness(10, 0, 8, 0) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, p.Title);
            list.Items.Add(item);
        }
        var title = Ui.Label("", 20, null, Microsoft.UI.Text.FontWeights.SemiBold, display: true);
        var subtitle = Ui.Label("", 13, Theme.Secondary);
        var icon = new Border();
        var head = Ui.Row("auto,*", 12, icon, Ui.V(0, title, subtitle));
        head.Margin = new Thickness(16, 0, 0, 16);
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(16, 0, 14, 0) }.At(1);
        var right = new Grid { BorderBrush = Theme.Hairline, BorderThickness = new Thickness(1, 0, 0, 0) }.At(0, 1);
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition());
        right.Children.Add(head);
        right.Children.Add(scroll);
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            var p = panes[list.SelectedIndex];
            Settings.Shared.SettingsPane = p.Id;
            icon.Child = PaneIcon(p.Icon, p.Color, 36);
            title.Text = p.Title;
            subtitle.Text = p.Subtitle;
            scroll.Content = p.Build();
            scroll.ChangeView(null, 0, null, true);
        };
        host.Children.Add(list);
        host.Children.Add(right);
        list.SelectedIndex = Math.Max(Array.FindIndex(panes, p => p.Id == Settings.Shared.SettingsPane), 0);
    }

    /// <summary>A rounded square in the pane's colour with a white sign.</summary>
    private static Border PaneIcon(string glyph, Color color, double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.27), VerticalAlignment = VerticalAlignment.Center,
        Background = Theme.Gradient(new Point(0, 0), new Point(0, 1), Theme.Alpha(color, 0.95), Theme.Alpha(color, 0.65)),
        Child = Ui.Icon(glyph, size * 0.52, new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White)),
    };

    // MARK: - the panes

    private static StackPanel ChatTab()
    {
        var s = Settings.Shared;
        var culture = AppLanguages.Current.Culture();
        var temperature = Ui.Label(s.Temperature.ToString("0.0", culture), 14);
        temperature.Width = 26;
        var slider = new Slider { Minimum = 0, Maximum = 1.5, StepFrequency = 0.1, Value = s.Temperature, Width = 170, VerticalAlignment = VerticalAlignment.Center, IsThumbToolTipEnabled = false };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, L("Temperatuur"));
        slider.ValueChanged += (_, e) =>
        {
            s.Temperature = Math.Round(e.NewValue, 1);
            temperature.Text = s.Temperature.ToString("0.0", culture);
        };
        var prompt = new TextBox { Text = s.SystemPrompt, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 72, MaxHeight = 170, PlaceholderText = L("Bijvoorbeeld: antwoord kort en zakelijk, en gebruik geen Engelse woorden.") };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(prompt, L("Systeemprompt"));
        ScrollViewer.SetVerticalScrollBarVisibility(prompt, ScrollBarVisibility.Auto);
        prompt.TextChanged += (_, _) => s.SystemPrompt = prompt.Text;
        var searchesWith = Note("");
        void SearchesWith() => searchesWith.Text = s.BraveKey.Length == 0 ? L("Zonder sleutel zoekt WinAIMagic via DuckDuckGo.") : L("Zoekt via Brave Search.");
        SearchesWith();

        return Tab(
            Section(L("Taal"),
                Row(L("Taal van de app"), Pick(Enum.GetValues<AppLanguage>().Select(l => (l.Name(), l.Code())), s.Language, v => s.Language = v)),
                Note(L("Ook het model krijgt zijn instructies in deze taal."))),
            Section(L("Antwoorden"),
                Row(L("Denkniveau"), Pick([(L("Laag"), "low"), (L("Gemiddeld"), "medium"), (L("Hoog"), "high"), (L("Maximaal"), "max")], s.ReasoningEffort, v => s.ReasoningEffort = v)),
                Row(L("Maximaal nadenken"), Pick(new[] { 4_000, 8_000, 16_000, 32_000 }.Select(n => (L($"{n:N0} tokens"), n)).Append((L("Onbeperkt"), 0)), s.ThinkingBudget, v => s.ThinkingBudget = v)),
                Note(L("Geldt voor Denken: hoog. Daarna schrijft het model zijn antwoord. Zonder grens kan een model bij een lastige vraag blijven twijfelen en nooit antwoorden. Laag is 2.000 tokens, normaal 8.000.")),
                Row(L("Temperatuur"), Ui.H(8, Ui.Caption(L("Precies")), slider, Ui.Caption(L("Creatief")), temperature))),
            Section(L("Systeemprompt"),
                prompt,
                Ui.Row("*,auto", 12,
                    Note(L("Algemene notities voor het model (WINAIMAGIC.md), in elk gesprek. Een werkmap kan er een eigen WINAIMAGIC.md bij hebben.")),
                    Ui.Btn(L("Open bestand"), OpenNotes))),
            Section(L("Web zoeken"),
                Secret(L("Brave Search API-sleutel (optioneel)"), s.BraveKey, v => { s.BraveKey = v; SearchesWith(); }),
                searchesWith));
    }

    /// <summary>The work folder: which one a new conversation starts in, and what the model may do there.</summary>
    private static StackPanel WorkspaceTab(AppState app)
    {
        var s = Settings.Shared;
        var warnWrite = Warning(L("Let op: het model kan dan zonder te vragen bestanden in de werkmap wijzigen of commando's uitvoeren."));
        void Warn() => warnWrite.Show(s.RightWrite == "allow" || s.RightRun == "allow");
        Warn();
        TextBlock name = Ui.Bold("", 15), path = Ui.Label("", 12, Theme.Secondary);
        var show = Ui.Btn(L("Toon in Verkenner"), () => Composer.OpenFolder(s.Workspace));
        void Folder()
        {
            bool none = s.Workspace.Length == 0;
            name.Text = none ? L("Nog geen werkmap") : Path.GetFileName(Path.TrimEndingDirectorySeparator(s.Workspace)) is { Length: > 0 } n ? n : s.Workspace;
            path.Text = s.Workspace;
            path.Show(!none);
            path.Tip(none ? null : s.Workspace);
            show.Show(!none);
        }
        Folder();
        var choose = Ui.Btn(L("Kies map…"), () =>
        {
            if (NativePickers.Folder(WinRT.Interop.WindowNative.GetWindowHandle(app.Window)) is not { } picked) return;
            s.Workspace = picked;
            Folder();
        });
        return Tab(
            Section(L("Map voor een nieuw gesprek"),
                Ui.Row("auto,*,auto,auto", 10, Ui.Icon(Glyph.Folder, 24, Theme.Solid(Theme.Amber)), Ui.V(1, name, path), show, choose),
                Note(L("Elk gesprek kan een eigen map hebben: kies hem met de mapknop in de chat."))),
            Section(L("Wat het model mag"),
                Toggle(L("Bestanden en commando's in de werkmap"), s.WorkspaceTools, v => s.WorkspaceTools = v),
                Row(L("Lezen (mappen en bestanden)"), Pick(Rights(), s.RightRead, v => s.RightRead = v)),
                Row(L("Schrijven (bestanden maken en aanpassen)"), Pick(Rights(), s.RightWrite, v => { s.RightWrite = v; Warn(); })),
                Row(L("Uitvoeren (commando's, scripts, apps)"), Pick(Rights(), s.RightRun, v => { s.RightRun = v; Warn(); })),
                warnWrite),
            SafetyRows.View(),
            Section(L("Lange taken"),
                Toggle(L("Bewaar wat het model leert in WINAIMAGIC.md, zodat het fouten niet twee keer maakt"), s.LearnFromChats, v => s.LearnFromChats = v),
                Toggle(L("Ga door zonder te pauzeren (niet na 200 stappen stoppen)"), s.NoStepLimit, v => s.NoStepLimit = v,
                    L("Het model werkt door tot het klaar is. Met de stopknop houd je het altijd tegen."))));
    }

    private static StackPanel EngineTab(AppState app)
    {
        var s = Settings.Shared;
        var address = Ui.Label("", 13, Theme.Secondary, mono: true, select: true);
        var openToAll = Warning(L("Gebruik 0.0.0.0 alleen met een API-sleutel: anders kan iedereen in het netwerk het model gebruiken. Voor collega's is Delen veiliger."));
        void Address()
        {
            address.Text = $"http://{(s.Host.Length == 0 ? "127.0.0.1" : s.Host)}:{s.Port}/v1";
            openToAll.Show(s.Host is "0.0.0.0" or "::" or "*" && s.ApiKey.Length == 0);
        }
        Address();
        var host = new TextBox { Text = s.Host, Width = 200 };
        host.TextChanged += (_, _) => { s.Host = host.Text.Trim(); Address(); };
        var port = new NumberBox { Value = s.Port, Minimum = 1, Maximum = 65535, Width = 200 };
        port.ValueChanged += (_, e) => { if (!double.IsNaN(e.NewValue)) s.Port = (int)e.NewValue; Address(); };

        ulong profile = app.Host.Backend.VramReserve(-1) >> 20;
        var reserves = new[] { 500, 700, 1000, 1500, 2000, 3000, 4000 }.Select(n => (L($"{n} MiB"), n)).Prepend((L($"Uit het profiel ({profile} MiB)"), -1));
        if (s.VramReserveMib >= 0 && !new[] { 500, 700, 1000, 1500, 2000, 3000, 4000 }.Contains(s.VramReserveMib))
            reserves = reserves.Append((L($"{s.VramReserveMib} MiB"), s.VramReserveMib));

        var sys = app.Host.System;
        bool shortPage = sys.RequiredPageFile > 0 && sys.PageFile < sys.RequiredPageFile;
        UIElement pageFile = Ui.Row("*,auto", 12,
            Note(shortPage
                ? L($"Het wisselbestand is {sys.PageFile.Gib()} GB; de engine heeft minstens {sys.RequiredPageFile.Gib()} GB nodig (VRAM + 9 GB), anders zet hij te weinig vast en wordt hij veel trager. Vraagt om toestemming en werkt na een herstart.")
                : L($"Het wisselbestand is {sys.PageFile.Gib()} GB, genoeg voor het vastzetten van het model.")),
            shortPage ? Ui.Btn(L("Stel in"), () => app.Perform(SystemCheck.CheckAction.SetPageFile), null, Theme.Accent) : null);

        // what the engine keeps of conversations on the SSD (SlotKeeper), with a button that frees it
        Button? clear = null;
        string ClearText() => L($"Wis ({Bytes(SlotKeeper.UsedBytes)})");
        clear = Ui.Btn(ClearText(), () => Ui.AskAt(clear!, L("Bewaarde gesprekken in de engine wissen?"), L("Je gesprekken zelf blijven; het model leest ze bij de volgende vraag opnieuw."), L("Wissen"), () =>
        {
            SlotKeeper.ClearAll();
            var text = ClearText();
            if (clear!.Content is StackPanel { Children: [.., TextBlock label] }) label.Text = text;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(clear, text);
        }));
        clear.HorizontalAlignment = HorizontalAlignment.Right;

        return Tab(
            Section(L("Model"),
                Row(L("Context"), Pick([("32K", 32_768), ("64K", 65_536), ("128K", 131_072), ("256K", 262_144), ("512K", 524_288), ("1M", 1_048_576)], s.ContextSize, v => s.ContextSize = v)),
                Note(L("Meer context kost geheugen (KV-cache): bij 1M ~6 GB voor DeepSeek, ~20 GB voor GLM. Qwen gaat tot 256K. Een vol gesprek wordt automatisch samengevat.")),
                Toggle(L("Afbeeldingen (vision, 1 GB extra)"), s.Vision, v => s.Vision = v)),
            Section(L("Snelheid"),
                Toggle(L("Sneller schrijven met MTP (GLM en Qwen)"), s.Mtp, v => s.Mtp = v),
                // also without MTP, for a model that fits whole in VRAM + RAM (the Mac's ffff5ba)
                Toggle(L("Herhaalde tekst sneller schrijven"), s.NgramMod, v => s.NgramMod = v,
                    L("Neemt het model tekst over die al in het gesprek staat, zoals code die het aanpast of een bestand dat het herschrijft, dan schrijft het die in grote stukken tegelijk. Het antwoord blijft hetzelfde. Werkt bij elk model dat helemaal in VRAM en RAM past, met of zonder MTP, en geldt na het herstarten van de engine.")),
                Row(SkipExpertsTitle, Pick(SkipExpertsOptions(), s.SkipExperts, v => s.SkipExperts = v)),
                Note(SkipExpertsNote),
                Toggle(L("Gesprekken in de engine bewaren"), s.KeepEngineMemory, v => s.KeepEngineMemory = v,
                    L("Wat de engine van een gesprek gelezen heeft, gaat naar de SSD als een ander gesprek of een taak het model krijgt, of als de engine stopt. Verder gaan leest het dan niet opnieuw: bij DeepSeek scheelt dat minuten. Hooguit 40 GB, de oudste gaan eerst.")),
                clear),
            Section(L("Opstarten"),
                Toggle(L("Engine starten bij openen app"), s.AutoStart, v => s.AutoStart = v),
                Toggle(L("Bewegende achtergrond"), s.AnimatedBackground, v => s.AnimatedBackground = v)),
            Section(L("Videokaart"),
                Row(L("VRAM-reserve"), Pick(reserves, s.VramReserveMib, v => s.VramReserveMib = v)),
                Note(L("Een volle kaart geeft op Windows geen fout, maar de snelheid zakt dan naar enkele tokens per seconde. Deze ruimte blijft vrij naast de engine.")),
                Stacked(L("Wisselbestand"), pageFile),
                Row(L("Engine-backend"), Pick([(L("Automatisch"), ""), .. Engine.GpuProfiles.Choices.Select(c => (c.Label, c.Id))], s.GpuBackendOverride, v => s.GpuBackendOverride = v)),
                Note(app.Host.Choice.Reason + " " + L("Een andere keuze geldt na het herstarten van de app."))),
            Section(L("Server"),
                Row(L("Adres"), host),
                Row(L("Poort"), port),
                Secret(L("API-sleutel (leeg = alleen deze pc)"), s.ApiKey, v => { s.ApiKey = v; Address(); }),
                Row(L("Adres van de engine"), address),
                openToAll,
                Note(L("Wijzigingen gelden na het herstarten van de engine. Gebruik 0.0.0.0 alleen met een API-sleutel."))));
    }

    internal static string Bytes(long b) => b < 1_000_000_000
        ? string.Format(AppLanguages.Current.Culture(), "{0:0} MB", b / 1e6)
        : string.Format(AppLanguages.Current.Culture(), "{0:0.0} GB", b / 1e9);

    /// <summary>Skills and system management: both on by default; off, the model gets the same tools and prompt as before.</summary>
    private static StackPanel SystemTab(AppState app)
    {
        var s = Settings.Shared;
        var warnChange = Warning(L("Let op: het model kan dan zonder te vragen instellingen van je gebruiker wijzigen."));
        ComboBox change = null!, read = Pick(Rights(), s.RightSystemRead, v => s.RightSystemRead = v);
        change = Pick(Rights(), s.RightSystemChange, v => { s.RightSystemChange = v; Now(); });
        void Now()
        {
            warnChange.Show(s.RightSystemChange == "allow");
            read.IsEnabled = change.IsEnabled = s.SystemManagement;
        }
        Now();
        var help = Ui.IconBtn(Glyph.Help, () => app.OpenHelp("sysadmin"), L("Hulp bij dit onderdeel"));
        return Tab(
            Ui.Row("*,auto", 12, Note(L("Het model kan deze pc voor je bekijken en instellen. Een wijziging keur je eerst goed, en het model kan hem weer ongedaan maken.")), help),
            Section(L("Skills"),
                Toggle(L("Skills: instructies per onderwerp, met geteste commando's"), s.Skills, v => s.Skills = v),
                Ui.Row("*,auto", 12,
                    Note(L("Eigen skills: een map met een SKILL.md erin. Een eigen skill met dezelfde naam vervangt de ingebouwde. Vraag het model in de chat om een skill te maken.")),
                    Ui.Btn(L("Open map"), () =>
                    {
                        Directory.CreateDirectory(Paths.UserSkills);
                        Process.Start(new ProcessStartInfo(Paths.UserSkills) { UseShellExecute = true });
                    }))),
            Section(L("De app"),
                Toggle(L("Het model kent de app en mag er dingen in doen"), s.AppTools, v => s.AppTools = v,
                    L("Het model leest de hulp en de stand van de app, en doet wat je vraagt: een model downloaden of kiezen, de engine starten, een instelling wijzigen, een scherm openen, een skill maken. Een wijziging komt eerst op een kaart; een model verwijderen vraagt altijd. Zijn eigen rechten en sleutels kan het niet wijzigen."))),
            Section(L("Deze pc"),
                Toggle(L("Het model mag deze pc bekijken en instellen"), s.SystemManagement, v => { s.SystemManagement = v; Now(); },
                    L("Wijzigingen met beheerdersrechten vragen altijd eerst, en daarna vraagt Windows om toestemming (UAC). Gevoelige instellingen krijgen een waarschuwing. Vraag het model om een wijziging ongedaan te maken.")),
                Row(L("Systeem lezen (diagnose)"), read),
                Row(L("Systeem wijzigen (een plan dat je goedkeurt)"), change),
                warnChange));
    }

    /// <summary>The heartbeat, staying in the notification area, and what the model does around tasks.</summary>
    private static StackPanel TasksTab(AppState app)
    {
        var s = Settings.Shared;
        var help = Ui.IconBtn(Glyph.Help, () => app.OpenHelp("tasks"), L("Hulp bij dit onderdeel"));
        var mayLoad = Note("");
        void Load() => mayLoad.Text = s.HeartbeatMayLoad
            ? L("Is het model niet geladen, dan laadt de heartbeat het en stopt het daarna weer. Dat kost bij een groot model elke keer een paar minuten en veel stroom.")
            : L("Is het model niet geladen, dan slaat de heartbeat over.");
        Load();
        var status = Note(app.HeartbeatStatus ?? "");
        var hours = Enumerable.Range(0, 24).Select(h => ($"{h:00}:00", h)).ToList();
        var checkNow = Ui.Btn(L("Nu controleren"), async () =>
        {
            status.Text = L("Bezig met controleren…");
            await app.RunHeartbeat(forced: true);
            status.Text = app.HeartbeatStatus ?? "";
        });
        checkNow.IsEnabled = app.EngineState.IsRunning || app.Host.CanStart;
        var openList = Ui.Btn(L("Open checklist"), () =>
        {
            Chat.Heartbeat.Checklist();
            Process.Start(new ProcessStartInfo(Paths.Heartbeat) { UseShellExecute = true });
        });
        UIElement login;
        if (Program.TestData) login = Note(L("Opstarten met Windows kan niet in een testkopie met een eigen gegevensmap."));
        else if (Paths.Portable) login = Note(L("Opstarten met Windows kan niet in WinAIMagic Portable: die laat niets achter op deze pc."));
        else
        {
            var problem = Note("", Theme.Solid(Theme.Amber));
            problem.Show(false);
            var grid = Toggle(L("Opstarten met Windows"), TrayIcon.StartsWithWindows, on =>
            {
                try { TrayIcon.StartsWithWindows = on; problem.Show(false); }
                catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
                {
                    problem.Text = L($"Dat lukte niet: {e.Message}");
                    problem.Show(true);
                }
            });
            login = Ui.V(4, grid, problem);
        }
        return Tab(
            Ui.Row("*,auto", 12, Note(L("De heartbeat laat het model af en toe een checklist nalopen, bijvoorbeeld je agenda of de schijf. Het meldt zich alleen als er iets is.")), help),
            Section(L("Heartbeat"),
                Toggle(L("Heartbeat"), s.Heartbeat, v => s.Heartbeat = v),
                Row(L("Hoe vaak"), Pick([(L("Elk half uur"), 30), (L("Elk uur"), 60), (L("Elke 2 uur"), 120), (L("Elke 4 uur"), 240)], s.HeartbeatMinutes, v => s.HeartbeatMinutes = v)),
                Row(L("Van"), Pick(hours, s.HeartbeatFrom, v => s.HeartbeatFrom = v)),
                Row(L("Tot"), Pick(hours, s.HeartbeatTo, v => s.HeartbeatTo = v)),
                Toggle(L("Het model mag hiervoor laden"), s.HeartbeatMayLoad, v => { s.HeartbeatMayLoad = v; Load(); }),
                mayLoad,
                Ui.Row("auto,auto,*", 8, openList, checkNow, status)),
            Section(L("Op de achtergrond"),
                Toggle(L("In het systeemvak blijven als het venster dicht is"), s.StayInTray, v => s.StayInTray = v,
                    L("Alleen als er taken, een heartbeat, Telegram of Delen aan staan. Dan kunnen ze doorgaan met het venster dicht; WinAIMagic staat dan rechtsonder in het systeemvak.")),
                Toggle(L("Het model stoppen als het venster dicht gaat"), s.StopModelOnClose, v => s.StopModelOnClose = v),
                login),
            Section(L("Taken"),
                Toggle(L("Het model na een taak weer stoppen"), s.TasksStopModel, v => s.TasksStopModel = v,
                    L("Als een taak het model laadde en jij het intussen niet gebruikte, stopt het weer als de taken klaar zijn, zodat het geheugen vrij is."))));
    }

    // the same choice stands beside the engine's Start button on the models page
    internal static string SkipExpertsTitle => L("Experts overslaan (GLM)");
    internal static string SkipExpertsNote => L("Laat experts weg die weinig meetellen. GLM schrijft dan sneller, vooral op een kaart met weinig VRAM, maar de antwoorden wijken iets af van het volledige model: bij Sterk meer dan bij Licht. Geldt na het herstarten van de engine.");
    internal static (string Label, string Value)[] SkipExpertsOptions() => [(L("Uit: het volledige model"), "off"), (L("Licht: sneller"), "light"), (L("Sterk: nog sneller"), "strong")];

    internal static (string, string)[] Rights() => [(L("Toestaan"), "allow"), (L("Eerst vragen"), "ask"), (L("Weigeren"), "deny")];

    private static void OpenNotes()
    {
        var file = Paths.GeneralNotes;
        if (!File.Exists(file)) File.WriteAllText(file, L("# Notities voor het model\n\nSchrijf hier wat het model in elk gesprek moet weten.\n"));
        Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
    }

    // MARK: - the parts of a form

    internal static StackPanel Tab(params UIElement[] sections) => Ui.V(14, sections);

    internal static StackPanel Section(string title, params UIElement[] rows)
    {
        var body = Ui.V(10, rows);
        var card = Ui.Rounded(Theme.Solid(Microsoft.UI.Colors.White, 0.05), 12, body);
        card.Padding = new Thickness(14);
        return Ui.V(6, Ui.Bold(title, 13, Theme.Secondary), card);
    }

    internal static Grid Row(string label, FrameworkElement control)
    {
        control.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Row("*,auto", 12, Ui.Label(label, 14, wrap: true), control);
    }

    private static StackPanel Stacked(string label, UIElement control) => Ui.V(5, Ui.Label(label, 14), control);

    internal static TextBlock Note(string text, Microsoft.UI.Xaml.Media.Brush? color = null) => Ui.Caption(text, color);

    /// <summary>A warning in a form: a card of its own with a sign, so it is not read as one more explanation.</summary>
    internal static Border Warning(string text)
    {
        var sign = Ui.Icon(Glyph.Warning, 13, Theme.Solid(Theme.Amber));
        sign.VerticalAlignment = VerticalAlignment.Top;
        sign.Margin = new Thickness(0, 2, 0, 0);
        var card = Ui.Rounded(Theme.Solid(Theme.Amber, 0.12), 8, Ui.Row("auto,*", 8, sign, Ui.Caption(text, Theme.Primary)));
        card.Padding = new Thickness(10, 8, 10, 8);
        return card;
    }

    /// <summary>A switch, with what it does right below its name.</summary>
    internal static Grid Toggle(string label, bool value, Action<bool> set, string? detail = null)
    {
        var t = new ToggleSwitch { IsOn = value, OnContent = "", OffContent = "", MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Right };
        t.Toggled += (_, _) => set(t.IsOn);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(t, label);
        var name = Ui.Label(label, 14, wrap: true);
        return Ui.Row("*,44", 12, detail == null ? name : Ui.V(2, name, Note(detail)), t);
    }

    private static Grid Secret(string label, string value, Action<string> set)
    {
        var p = new PasswordBox { Password = value, Width = 200 };
        p.PasswordChanged += (_, _) => set(p.Password);
        return Row(label, p);
    }

    internal static ComboBox Pick<T>(IEnumerable<(string Label, T Value)> options, T current, Action<T> set) where T : notnull
    {
        var list = options.ToList();
        var c = new ComboBox { MinWidth = 200, ItemsSource = list.Select(o => o.Label).ToList() };
        c.SelectedIndex = Math.Max(list.FindIndex(o => o.Value.Equals(current)), 0);
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) set(list[c.SelectedIndex].Value); };
        return c;
    }
}
