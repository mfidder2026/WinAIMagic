using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using WinAIMagic.Chat.Share;
using WinAIMagic.Core.Support;
using static WinAIMagic.App.Views.SettingsDialog;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App.Views;

/// <summary>Instellingen → Delen: the model for colleagues (a chat page) and for programs such as VS Code (/v1) on the local network, and
/// the owner's own phone.</summary>
public sealed class SharePane
{
    private const double QrSize = 176;
    private const string TailscaleSite = "https://tailscale.com/download";
    private readonly AppState app;
    private readonly StackPanel root = Ui.V(14);
    private readonly TextBlock status = Ui.Label("", 14, wrap: true);
    private readonly Button again;
    private readonly StackPanel connected = Ui.V(3);
    private readonly Grid connectedRow;
    private readonly StackPanel phone = Ui.V(10), logo = Ui.V(6), colleagues = Ui.V(14);
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? clock;
    private IReadOnlyList<ShareNetwork.Own> own = ShareNetwork.OwnAddresses();
    private DateTime looked = DateTime.UtcNow;
    private string phoneShown = "?", colleaguesShown = "?", connectedShown = "?", qrFor = "";

    public FrameworkElement View => root;
    private ShareServer Share => app.Share;
    private static Settings S => Settings.Shared;

    public SharePane(AppState app)
    {
        this.app = app;
        again = Ui.Btn(L("Opnieuw proberen"), () => Share.Apply());
        connected.HorizontalAlignment = HorizontalAlignment.Right;
        connectedRow = Row(L("Nu verbonden"), connected);
        var port = new NumberBox { Value = S.SharePort, Minimum = 1, Maximum = 65535, Width = 200 };
        port.ValueChanged += (_, e) => { if (!double.IsNaN(e.NewValue)) S.SharePort = (int)e.NewValue; };
        var name = new TextBox { Text = S.ShareName, PlaceholderText = "WinAIMagic", MaxLength = 60, Width = 260 };
        name.TextChanged += (_, _) => S.ShareName = name.Text;

        root.Children.Add(Ui.Row("*,auto", 12,
            Note(L("Collega's en andere computers in je netwerk gebruiken het model van deze pc: in de browser met een chatpagina, of vanuit programma's zoals VS Code. Iedereen heeft de toegangscode nodig. Alles blijft in je eigen netwerk. De gesprekken van collega's staan op deze pc: jij ziet ze in je gesprekkenlijst, met een wereldbol; een collega ziet alleen de zijne.")),
            Ui.IconBtn(Glyph.Help, () => app.OpenHelp("sharing"), L("Hulp bij dit onderdeel"))));
        root.Children.Add(Section(L("Delen"),
            Toggle(L("Delen op het netwerk"), S.ShareEnabled, v => S.ShareEnabled = v),
            Ui.Row("auto,*,auto", 12, Ui.Label(L("Status"), 14), Right(status), again),
            connectedRow,
            Row(L("Poort"), port),
            Note(L("De eerste keer vraagt Windows eenmalig of WinAIMagic verbindingen mag ontvangen. Dat antwoord is aan jou: zonder Toestaan komt niemand op het netwerk erbij. Koos je eerder Annuleren, dan wijzig je het in Windows-beveiliging → Firewall en netwerkbeveiliging → Een app door de firewall toestaan.")),
            Note(L("Een pc die slaapt is niet te bereiken. Zolang het model geladen is, blijft de pc wakker; daarna gelden je energie-instellingen van Windows.")),
            Program.TestData ? Note(L("Een testkopie met een eigen gegevensmap luistert alleen op deze pc."), Theme.Solid(Theme.Amber)) : new Grid { Visibility = Visibility.Collapsed }));
        root.Children.Add(Section(L("Je eigen telefoon"), phone));
        root.Children.Add(Section(L("Naam en logo"),
            Row(L("Naam"), name),
            logo,
            Note(L("De chatpagina toont deze naam en dit logo, ook als tabblad in de browser. Collega's zien een wijziging als ze de pagina opnieuw laden."))));
        root.Children.Add(colleagues);
        ShowLogo(null);
        Refresh();
        root.Loaded += (_, _) =>
        {
            Share.Changed += OnChanged;
            S.PropertyChanged += OnSetting;
            clock = app.Ui.CreateTimer();
            clock.Interval = TimeSpan.FromSeconds(1);
            clock.Tick += (_, _) => Refresh();
            clock.Start();
        };
        root.Unloaded += (_, _) =>
        {
            Share.Changed -= OnChanged;
            S.PropertyChanged -= OnSetting;
            clock?.Stop();
        };
    }

    private void OnChanged() => app.Ui.TryEnqueue(Refresh);

    private void OnSetting(object? _, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName?.StartsWith("Share", StringComparison.Ordinal) == true) app.Ui.TryEnqueue(Refresh);
    }

    private void Refresh()
    {
        if (Share.Problem is { } problem) (status.Text, status.Foreground) = (problem, Theme.Solid(Theme.Pink));
        else if (Share.Running) (status.Text, status.Foreground) = (L($"Aan · {Share.Requests} verzoeken"), Theme.Solid(Theme.Mint));
        else (status.Text, status.Foreground) = (L("Uit"), Theme.Secondary);
        again.Show(Share.Problem != null);

        // Tailscale or the Wi-Fi may come or go while this is open
        if (DateTime.UtcNow - looked > TimeSpan.FromSeconds(5)) Look();
        var peers = Share.Activity.Connected.Where(p => p.Kind != PeerKind.Phone).ToList();
        var key = string.Join("|", peers.Select(p => p.Id + p.Name));
        if (key != connectedShown)
        {
            connectedShown = key;
            connected.Children.Clear();
            foreach (var p in peers) connected.Children.Add(Ui.H(6, Dot(), Ui.Label(AppState.PeerName(p), 13)));
        }
        connectedRow.Show(peers.Count > 0);
        RefreshPhone();
        RefreshColleagues();
    }

    private void Look() => (own, looked) = (ShareNetwork.OwnAddresses(), DateTime.UtcNow);

    // MARK: - the phone

    private void RefreshPhone()
    {
        var tailscale = ShareNetwork.TailscaleAddress(own);
        var addresses = S.SharePhone ? ShareNetwork.PhoneAddresses(S.SharePort, S.SharePhoneLan, own) : [];
        var offer = Share.Pairing;
        int left = offer == null ? 0 : (int)Math.Ceiling((offer.Until - DateTimeOffset.UtcNow).TotalMinutes);
        var now = Share.Activity.Connected.Select(p => p.Id).ToHashSet();
        var devices = Share.Devices;
        var key = $"{S.SharePhone}|{S.SharePhoneLan}|{tailscale}|{string.Join(",", addresses)}|{offer?.Code}|{left}|{qrFor}|"
            + string.Join(",", devices.Select(d => $"{d.Id}{now.Contains(Connections.PhoneId(d.Id))}{(d.LastSeen is { } t ? Sidebar.Ago(t) : "")}"));
        if (key == phoneShown) return;
        phoneShown = key;
        bool IsTailscale(string address) => tailscale != null && address.Contains($"//{tailscale}:", StringComparison.Ordinal);
        string Way(string address) => IsTailscale(address) ? "Tailscale" : L("Wi-Fi");

        phone.Children.Clear();
        phone.Children.Add(Note(L("Bedien al je gesprekken vanaf je telefoon, met hetzelfde gereedschap en dezelfde goedkeuringen als op de pc. Het veiligst gaat dat via Tailscale, een versleutelde verbinding tussen je eigen apparaten, thuis en onderweg: installeer Tailscale op deze pc en op je telefoon en meld je op beide aan met hetzelfde account.")));
        phone.Children.Add(Toggle(L("Bedienen vanaf je telefoon"), S.SharePhone, v => { Look(); S.SharePhone = v; }));
        if (!S.SharePhone) return;
        phone.Children.Add(Toggle(L("Ook via Wi-Fi, zonder Tailscale"), S.SharePhoneLan, v => { Look(); S.SharePhoneLan = v; }));
        phone.Children.Add(Note(L("Alleen op het netwerk waar deze pc op zit, nooit vanaf internet. Over Wi-Fi is de verbinding niet versleuteld: wie op hetzelfde netwerk meekijkt, kan de sleutel van je telefoon zien en daarmee alles wat deze app kan. Zet dit alleen aan op je eigen netwerk thuis, niet in een hotel, café of op kantoor."),
            S.SharePhoneLan ? Theme.Solid(Theme.Amber) : null));
        foreach (var a in addresses) phone.Children.Add(Address(a, Way(a)));
        if (tailscale == null)
            phone.Children.Add(Ui.Row("*,auto,auto", 8,
                Note(S.SharePhoneLan ? L("Tailscale staat niet aan: je telefoon werkt alleen thuis, via Wi-Fi.") : L("Tailscale staat niet aan op deze pc."), S.SharePhoneLan ? null : Theme.Solid(Theme.Amber)),
                Ui.Btn(L("Opnieuw kijken"), () => { Look(); Refresh(); }),
                Ui.Btn(L("Tailscale downloaden…"), () => Open(TailscaleSite))));
        if (offer != null && addresses.Count > 0) phone.Children.Add(PairingCard(offer, addresses, left, IsTailscale, Way));
        else
        {
            var pair = Ui.Btn(L("Koppel een telefoon…"), () => { Look(); Share.StartPairing(); }, Glyph.Phone);
            pair.HorizontalAlignment = HorizontalAlignment.Left;
            pair.IsEnabled = addresses.Count > 0;
            phone.Children.Add(pair);
        }
        foreach (var d in devices)
        {
            bool here = now.Contains(Connections.PhoneId(d.Id));
            var added = L($"Gekoppeld {d.Added.ToLocalTime().ToString("g", AppLanguages.Current.Culture())}");
            var line = here ? Ui.H(6, Ui.Caption(added + " ·"), Dot(), Ui.Caption(L("nu verbonden"), Theme.Solid(Theme.Mint)))
                : Ui.H(6, Ui.Caption(added + (d.LastSeen is { } t ? " · " + L($"laatst {Sidebar.Ago(t)}") : "")));
            phone.Children.Add(Ui.Row("auto,*,auto", 10, Ui.Icon(Glyph.Phone, 18, Theme.Secondary), Ui.V(1, Ui.Label(d.Name, 14), line), Ui.Btn(L("Ontkoppel"), () => Share.Unpair(d.Id))));
        }
    }

    private Border PairingCard(PairingOffer offer, IReadOnlyList<string> addresses, int left, Func<string, bool> tailscale, Func<string, string> way)
    {
        var address = addresses.Contains(qrFor) ? qrFor : addresses[0];
        var code = new TextBlock { Text = offer.Code, FontFamily = Theme.Mono, FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, IsTextSelectionEnabled = true };
        var pick = Pick(addresses.Select(a => (way(a) + " · " + a, a)), address, v => { qrFor = v; Refresh(); });
        pick.MaxWidth = 380;
        var cancel = Ui.Btn(L("Annuleer"), Share.CancelPairing);
        cancel.HorizontalAlignment = HorizontalAlignment.Left;
        var text = Ui.V(8,
            addresses.Count > 1 ? Ui.V(4, Ui.Caption(L("QR-code voor")), pick) : null,
            Ui.Label(tailscale(address)
                ? L("Zet Tailscale aan op je telefoon en scan deze code met de camera. Of open het adres hierboven op je telefoon, tik op “Koppel je telefoon” en vul deze code in:")
                : L("Zet je telefoon op hetzelfde Wi-Fi-netwerk als deze pc en scan deze code met de camera. Of open het Wi-Fi-adres hierboven op je telefoon, tik op “Koppel je telefoon” en vul deze code in:"), 13, wrap: true),
            code,
            Ui.Caption(L($"Nog {left} min geldig, één keer.")),
            addresses.Count > 1 ? Note(L("Je telefoon onthoudt de koppeling per adres. Kies Tailscale als je je telefoon ook onderweg wilt gebruiken: dat werkt thuis ook.")) : null,
            cancel);
        var picture = Picture(ShareServer.PairingUrl(address, offer.Code));
        if (picture != null) picture.VerticalAlignment = VerticalAlignment.Top;
        var card = Ui.Rounded(Theme.Solid(Colors.White, 0.04), 10, Ui.Row("auto,*", 16, picture, text));
        card.Padding = new Thickness(12);
        return card;
    }

    /// <summary>The QR code, black on white with the empty edge of four modules a camera needs.</summary>
    private static Border? Picture(string url)
    {
        if (QrCode.Of(url) is not { } qr) return null;
        const int Edge = 4, Scale = 8;
        int side = (qr.Size + 2 * Edge) * Scale;
        var pixels = new byte[side * side * 4];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                int row = y / Scale - Edge, column = x / Scale - Edge, at = (y * side + x) * 4;
                bool dark = row >= 0 && column >= 0 && row < qr.Size && column < qr.Size && qr.Dark[row, column];
                pixels[at] = pixels[at + 1] = pixels[at + 2] = dark ? (byte)0 : (byte)255;
                pixels[at + 3] = 255;
            }
        var bitmap = new WriteableBitmap(side, side);
        using (var stream = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsStream(bitmap.PixelBuffer)) stream.Write(pixels);
        bitmap.Invalidate();
        var image = new Image { Source = bitmap, Width = QrSize, Height = QrSize };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(image, L("QR-code om je telefoon te koppelen"));
        return Ui.Rounded(Theme.Solid(Colors.White), 8, image);
    }

    // MARK: - the name and the logo

    private void ShowLogo(string? problem)
    {
        logo.Children.Clear();
        var file = ShareServer.LogoFile;
        var picture = new Image { Width = 44, Height = 44, Stretch = Stretch.Uniform };
        if (file != null) _ = Load(picture, file);
        var remove = file == null ? null : Ui.Btn(L("Verwijder"), () => ShowLogo(ShareServer.SetLogo(null)));
        logo.Children.Add(Ui.Row("44,*,auto,auto", 12,
            file == null ? Ui.Icon(Glyph.Image, 24, Theme.Secondary) : picture,
            Ui.V(2, Ui.Label(file == null ? L("Geen eigen logo") : L("Eigen logo"), 14), Note(L("PNG, JPEG, SVG, WebP of GIF, hooguit 2 MB. Een vierkant beeld past het best."))),
            Ui.Btn(L("Kies logo…"), Choose), remove));
        if (problem != null) logo.Children.Add(Note(problem, Theme.Solid(Theme.Pink)));

        void Choose()
        {
            var picked = NativePickers.Files(WinRT.Interop.WindowNative.GetWindowHandle(app.Window), false, [".png", ".jpg", ".jpeg", ".svg", ".webp", ".gif"]);
            if (picked.Count > 0) ShowLogo(ShareServer.SetLogo(picked[0]));
        }
    }

    /// <summary>Read into memory: the next logo gets the same file name, and a file on screen stays locked.</summary>
    private static async Task Load(Image into, string file)
    {
        try
        {
            using var stream = new MemoryStream(await File.ReadAllBytesAsync(file));
            using var random = stream.AsRandomAccessStream();
            if (Path.GetExtension(file).Equals(".svg", StringComparison.OrdinalIgnoreCase))
            {
                var svg = new SvgImageSource { RasterizePixelWidth = 88, RasterizePixelHeight = 88 };
                into.Source = svg;
                await svg.SetSourceAsync(random);
            }
            else
            {
                var bitmap = new BitmapImage();
                into.Source = bitmap;
                await bitmap.SetSourceAsync(random);
            }
        }
        catch (Exception e) { App.Log(e); }   // not a picture after all: the page shows nothing either
    }

    // MARK: - colleagues and programs

    private void RefreshColleagues()
    {
        colleagues.Show(S.ShareEnabled);
        var addresses = ShareNetwork.Addresses(S.SharePort, own);
        var model = app.ChatModel?.Id ?? "default";
        var key = $"{S.ShareEnabled}|{string.Join(",", addresses)}|{S.ShareCode}|{S.ShareFolders}|{model}";
        if (key == colleaguesShown) return;
        colleaguesShown = key;
        colleagues.Children.Clear();
        if (!S.ShareEnabled) return;
        var main = addresses.Count > 0 ? addresses[0] : $"http://<pc>:{S.SharePort}";

        var page = new List<UIElement>();
        if (addresses.Count == 0) page.Add(Note(L("Deze pc zit nu niet op een netwerk."), Theme.Solid(Theme.Amber)));
        page.AddRange(addresses.Select(a => Address(a, null)));
        var code = Ui.Label(S.ShareCode, 18, null, Microsoft.UI.Text.FontWeights.SemiBold, mono: true, select: true);
        page.Add(Ui.Row("auto,*,auto,auto", 12, Ui.Label(L("Toegangscode"), 14, Theme.Secondary), code, CopyButton(S.ShareCode), NewCode()));
        page.Add(Note(L("Werkt een adres niet, probeer dan het andere. Een adres met cijfers kan veranderen als je router opnieuw start.")));
        page.Add(Note(L("De verbinding is niet versleuteld (http): deel alleen op een netwerk dat je vertrouwt.")));
        colleagues.Children.Add(Section(L("Chatpagina voor collega's"), [.. page]));

        var folders = new List<UIElement>
        {
            Note(L("Een gesprek op de chatpagina kan in een van deze mappen werken (of in een map erin): bestanden lezen en schrijven. Elke wijziging keurt de collega eerst goed in de browser, per keer of voor dat hele gesprek, ook als jij schrijven voor jezelf hebt toegestaan. Commando's uitvoeren kan daar niet.")),
            Note(L("Wie de code heeft, kan alles in deze mappen lezen en wijzigen. Geef de code daarom alleen aan mensen die je vertrouwt, deel alleen de mappen die nodig zijn, en kijk een script of programma uit zo'n map na voordat je het start. De mail, apps, systeeminstellingen, taken en connectors blijven van jou."), Theme.Solid(Theme.Amber)),
        };
        var list = S.ShareFolders.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        foreach (var f in list)
            folders.Add(Ui.Row("auto,*,auto", 10, Ui.Icon(Glyph.Folder, 14, Theme.Secondary), Ui.Label(f, 13, select: true).Tip(f),
                Ui.Btn(L("Verwijder"), () => S.ShareFolders = string.Join("\n", list.Where(x => x != f)))));
        var add = Ui.Btn(L("Voeg map toe…"), () =>
        {
            if (NativePickers.Folder(WinRT.Interop.WindowNative.GetWindowHandle(app.Window)) is { } picked && !list.Contains(picked, StringComparer.OrdinalIgnoreCase))
                S.ShareFolders = string.Join("\n", list.Append(picked));
        }, Glyph.Add);
        add.HorizontalAlignment = HorizontalAlignment.Left;
        folders.Add(add);
        colleagues.Children.Add(Section(L("Gedeelde mappen"), [.. folders]));

        var yaml = $"""
            name: WinAIMagic
            version: 1.0.0
            schema: v1
            models:
              - name: WinAIMagic
                provider: openai
                model: {model}
                apiBase: {main}/v1
                apiKey: {S.ShareCode}
                roles: [chat, edit, apply]
            """;
        var box = Ui.Rounded(Theme.Solid(Colors.Black, 0.25), 8, Ui.Label(yaml, 12, wrap: true, mono: true, select: true));
        box.Padding = new Thickness(10, 8, 10, 8);
        var copy = CopyButton(yaml);
        copy.VerticalAlignment = VerticalAlignment.Top;
        colleagues.Children.Add(Section(L("VS Code en andere programma's"),
            Note(L("Het adres is OpenAI-compatibel. Gebruik in VS Code de extensie Continue of Cline, of een ander programma dat een OpenAI-compatibele server kan gebruiken:")),
            Value(L("Basis-URL"), main + "/v1"), Value(L("API-sleutel"), S.ShareCode), Value(L("Model"), model),
            Note(L("Continue: zet dit in ~/.continue/config.yaml op de andere computer (op Windows: %USERPROFILE%\\.continue):")),
            Ui.Row("*,auto", 10, box, copy),
            Note(L("Cline: kies als API-provider \"OpenAI Compatible\" en vul de basis-URL, de API-sleutel en het model hierboven in."))));
    }

    /// <summary>A question under the button itself: the window has room for one dialog, and that is Instellingen.</summary>
    private static Button NewCode()
    {
        var b = new Button { Content = new TextBlock { Text = L("Nieuwe code…"), FontSize = 13, FontFamily = Theme.Text }, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 6), VerticalAlignment = VerticalAlignment.Center };
        var flyout = new Flyout();
        var yes = Ui.Btn(L("Nieuwe code"), () => { flyout.Hide(); S.ShareCode = ShareServer.NewCode(); }, null, Theme.Accent);
        yes.HorizontalAlignment = HorizontalAlignment.Left;
        var body = Ui.V(10, Ui.Bold(L("Een nieuwe toegangscode maken?")), Note(L("Wie de oude code gebruikt (collega's, VS Code), moet daarna de nieuwe invullen.")), yes);
        body.MaxWidth = 300;
        flyout.Content = body;
        b.Flyout = flyout;
        return b;
    }

    // MARK: - the parts

    private static TextBlock Right(TextBlock t)
    {
        t.HorizontalAlignment = HorizontalAlignment.Right;
        return t;
    }

    private static Microsoft.UI.Xaml.Shapes.Ellipse Dot() => new() { Width = 7, Height = 7, Fill = Theme.Solid(Theme.Mint), VerticalAlignment = VerticalAlignment.Center };

    private static void Open(string address) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(address));

    private static Grid Address(string address, string? way)
    {
        TextBlock text = Ui.Label(address, 14, mono: true, select: true);
        Button copy = CopyButton(address), open = Ui.Btn(L("Open"), () => Open(address));
        return way == null ? Ui.Row("*,auto,auto", 10, text, copy, open) : Ui.Row("70,*,auto,auto", 10, Ui.Label(way, 13, Theme.Secondary), text, copy, open);
    }

    private static Grid Value(string label, string value) => Ui.Row("110,*,auto", 10, Ui.Label(label, 14, Theme.Secondary), Ui.Label(value, 13, mono: true, select: true), CopyButton(value));

    private static Button CopyButton(string text)
    {
        Button b = null!;
        b = Ui.Btn(L("Kopieer"), async () =>
        {
            Ui.Copy(text);
            if (b.Content is not StackPanel { Children: [TextBlock label] }) return;
            label.Text = L("Gekopieerd");
            await Task.Delay(1500);
            label.Text = L("Kopieer");
        });
        b.MinWidth = 96;
        return b;
    }
}

/// <summary>Beside the app's name: somebody uses the shared page, /v1 or the phone now. A phone, or two people, with the number when there
/// are more; it names them, and a click opens Instellingen → Delen.</summary>
public sealed partial class ShareMark : Grid
{
    private readonly AppState app;
    private readonly FontIcon icon = Ui.Icon(Glyph.People, 12, Theme.Solid(Theme.Mint));
    private readonly TextBlock count = Ui.Label("", 12, Theme.Solid(Theme.Mint), Microsoft.UI.Text.FontWeights.SemiBold);
    private readonly Button button;

    public ShareMark(AppState app)
    {
        this.app = app;
        VerticalAlignment = VerticalAlignment.Top;
        button = new Button
        {
            Content = Ui.H(4, icon, count), Padding = new Thickness(7, 3, 7, 4), CornerRadius = new CornerRadius(11), MinWidth = 0, MinHeight = 0,
            BorderThickness = new Thickness(0), Background = Theme.Solid(Theme.Mint, 0.16),
        };
        button.Click += (_, _) => app.OpenShareSettings();
        Children.Add(button);
        app.Watch(this, Update);
    }

    private void Update()
    {
        var peers = app.Share.Activity.Connected;
        this.Show(peers.Count > 0);
        if (peers.Count == 0) return;
        icon.Glyph = peers.Any(p => p.Kind == PeerKind.Phone) ? Glyph.Phone : Glyph.People;
        count.SetIfChanged(peers.Count.ToString());
        count.Show(peers.Count > 1);
        var text = L($"Nu verbonden: {string.Join(", ", peers.Select(AppState.PeerName))}");
        button.Tip(text);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
    }
}
