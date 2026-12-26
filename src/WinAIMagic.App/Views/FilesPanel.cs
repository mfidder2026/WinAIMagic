using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;
using IOPath = System.IO.Path;

namespace WinAIMagic.App.Views;

/// <summary>The working folder beside the chat: its files as a tree, and the one clicked below it, read only: code with its colours, a
/// picture as a picture. A developer view the owner asked for, to see the source the model writes; a button in the chat's top bar turns
/// it on and off. It follows the folder: what the model writes shows up within a second, also in the file that is open, and a file it
/// just changed carries a dot for a while.</summary>
public sealed partial class FilesPanel : Grid
{
    private readonly TextBlock title = Ui.Label("", 14, null, FontWeights.SemiBold), parent = Ui.Caption("", Theme.Tertiary, 11);
    private readonly Button collapse;
    private readonly StackPanel tree = new();
    private readonly ScrollViewer treeScroll;
    private readonly RowDefinition treeRow = new() { Height = new GridLength(1, GridUnitType.Star) }, viewerRow = new() { Height = new GridLength(0) };
    private readonly Border splitter;
    // the open file
    private readonly Grid viewer = new();
    private readonly Border fileIcon = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock fileName = Ui.Label("", 13, null, FontWeights.SemiBold), fileDetails = Ui.Caption("", Theme.Tertiary, 11), fileNote = Ui.Caption("", null, 12);
    private readonly Button copy, openFile, openInstead;
    private readonly CodeLines code = new(WorkspaceFiles.MaxBytes);
    private readonly ScrollViewer codeScroll;
    private readonly PicturePreview picture = new();
    private readonly StackPanel nothing;
    private string? fileText;
    private (DateTime, long) fileStamp;
    /// <summary>The dots of files changed a short while ago, with the moment.</summary>
    private readonly List<(UIElement Dot, DateTime Changed)> dots = [];
    private readonly HashSet<string> open = new(StringComparer.OrdinalIgnoreCase);
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer settle, clock;
    private FileSystemWatcher? watcher;
    private string? folder, shownFile;
    /// <summary>What the tree shows, as it was read from the disk; a read that is under way, and whether another must follow it.</summary>
    private WorkspaceFiles.Snapshot? shownTree;
    private bool reading, readAgain, redraw = true;
    /// <summary>Where the pointer and the panel (its width, or the tree's height) were when a drag began.</summary>
    private (double Pointer, double Size)? drag;
    private FrameworkElement? around;

    /// <summary>The panel never leaves the chat less than this.</summary>
    private const double Narrowest = 240, ChatKeeps = 440;
    private const double LowestTree = 100, LowestViewer = 140;
    /// <summary>A file changed within this time carries a dot: what the model is working on.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(90);

    public FilesPanel()
    {
        Width = Math.Max(Settings.Shared.FilesPanelWidth, Narrowest);
        Background = Theme.Solid(Colors.Black, 0.12);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        ColumnDefinitions.Add(new ColumnDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(treeRow);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(viewerRow);

        // the edge on the left: drag it to make the panel wider or narrower
        var edge = new Border { Background = new SolidColorBrush(Colors.Transparent), BorderBrush = Theme.Hairline, BorderThickness = new Thickness(1, 0, 0, 0) };
        Drags(edge, InputSystemCursorShape.SizeWestEast, p => p.X, () => ActualWidth, moved => Width = Math.Clamp(moved(-1), Narrowest, Widest()),
            () => Settings.Shared.FilesPanelWidth = Width);
        Grid.SetRowSpan(edge, 5);
        Children.Add(edge);

        parent.TextTrimming = title.TextTrimming = TextTrimming.CharacterEllipsis;
        parent.TextWrapping = TextWrapping.NoWrap;
        collapse = Ui.IconBtn(Glyph.Compress, () => { open.Clear(); Redraw(); }, L("Alles inklappen"));
        var head = Ui.Row("auto,*,auto,auto,auto,auto", 6, Ui.Icon(Glyph.Folder, 16, new SolidColorBrush(Theme.Amber)), Ui.V(0, title, parent),
            collapse,
            Ui.IconBtn(Glyph.Refresh, Redraw, L("Vernieuwen")),
            Ui.IconBtn(Glyph.Search, () => { if (folder != null) Composer.OpenFolder(folder); }, L("Open in de Verkenner")),
            Ui.IconBtn(Glyph.Terminal, OpenTerminal, L("Open in Terminal")));
        head.ColumnSpacing = 4;
        head.Padding = new Thickness(10, 6, 6, 6);
        Add(head, 0);
        Add(Ui.Divider(), 1);

        tree.Padding = new Thickness(4, 4, 4, 12);
        treeScroll = new ScrollViewer { Content = tree, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Add(treeScroll, 2);

        // the line between the tree and the open file: drag it up or down
        splitter = new Border { Height = 7, Background = new SolidColorBrush(Colors.Transparent), Child = new Border { Height = 1, Background = Theme.Hairline, VerticalAlignment = VerticalAlignment.Center } };
        Drags(splitter, InputSystemCursorShape.SizeNorthSouth, p => p.Y, () => treeRow.ActualHeight, moved => { Settings.Shared.FilesPanelTree = moved(1); Divide(); });
        splitter.Show(false);
        Add(splitter, 3);

        fileName.TextTrimming = TextTrimming.CharacterEllipsis;
        fileNote.Margin = new Thickness(12, 0, 12, 6);
        copy = Ui.IconBtn(Glyph.Copy, () => { if (fileText != null) Ui.Copy(fileText); }, L("Kopieer"));
        openFile = Ui.IconBtn(Glyph.Open, OpenShown, L("Openen"));
        var fileHead = Ui.Row("auto,*,auto,auto,auto,auto", 4, fileIcon, Ui.V(0, fileName, fileDetails), copy, openFile,
            Ui.IconBtn(Glyph.Folder, () => { if (shownFile != null) DocUi.Reveal(shownFile); }, L("Toon in Verkenner")),
            Ui.IconBtn(Glyph.Close, CloseFile, L("Sluiten")));
        fileHead.Padding = new Thickness(12, 2, 6, 4);
        code.Margin = new Thickness(12, 8, 12, 12);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(code, L("Inhoud van het bestand"));
        codeScroll = new ScrollViewer
        {
            Content = code, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Auto, HorizontalContentAlignment = HorizontalAlignment.Left, Background = Theme.Solid(Colors.Black, 0.18),
        };
        openInstead = Ui.Btn(L("Open met de standaardapp"), OpenShown);
        openInstead.HorizontalAlignment = HorizontalAlignment.Center;
        var nothingText = Ui.Label(L("Hier valt niets te tonen."), 13, Theme.Secondary);
        nothingText.HorizontalAlignment = HorizontalAlignment.Center;
        nothing = Ui.V(10, Ui.Icon(Glyph.Document, 24, Theme.Tertiary), nothingText, openInstead);
        nothing.VerticalAlignment = VerticalAlignment.Center;
        viewer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        viewer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        viewer.RowDefinitions.Add(new RowDefinition());
        viewer.Children.Add(fileHead);
        viewer.Children.Add(fileNote.At(1));
        foreach (var body in new FrameworkElement[] { codeScroll, picture, nothing }) viewer.Children.Add(body.At(2));
        viewer.Show(false);
        Add(viewer, 4);

        settle = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        settle.Interval = TimeSpan.FromMilliseconds(400);
        settle.IsRepeating = false;
        settle.Tick += (_, _) => Reload();
        // a dot goes away once its file is no longer new, and the age of the open file moves on
        clock = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        clock.Interval = TimeSpan.FromSeconds(10);
        clock.Tick += (_, _) =>
        {
            foreach (var (dot, changed) in dots) dot.Visibility = DateTime.UtcNow - changed < Fresh ? Visibility.Visible : Visibility.Collapsed;
            if (shownFile != null) Details(shownFile);
        };
        Loaded += (_, _) =>
        {
            Watch();
            clock.Start();
            around = Parent as FrameworkElement;
            if (around != null) around.SizeChanged += Fit;
            Fit(this, null);
        };
        Unloaded += (_, _) =>
        {
            StopWatching();
            clock.Stop();
            if (around != null) around.SizeChanged -= Fit;
        };
        SizeChanged += (_, _) => Divide();
    }

    private void Add(FrameworkElement e, int row)
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, 1);
        Children.Add(e);
    }

    /// <summary>A line that drags: `size` is what it changes, `set` gets the new size for a direction, `done` runs at the end.</summary>
    private void Drags(FrameworkElement line, InputSystemCursorShape cursor, Func<Windows.Foundation.Point, double> along, Func<double> size, Action<Func<int, double>> set, Action? done = null)
    {
        void End()
        {
            if (drag == null) return;
            drag = null;
            ProtectedCursor = null;
            done?.Invoke();
        }
        line.PointerPressed += (_, e) => { if (line.CapturePointer(e.Pointer)) drag = (along(e.GetCurrentPoint(null).Position), size()); };
        line.PointerMoved += (_, e) => { if (drag is { } d) set(way => d.Size + way * (along(e.GetCurrentPoint(null).Position) - d.Pointer)); };
        line.PointerReleased += (_, e) => { End(); line.ReleasePointerCapture(e.Pointer); };
        line.PointerCaptureLost += (_, _) => End();
        line.PointerEntered += (_, _) => ProtectedCursor = InputSystemCursor.Create(cursor);
        line.PointerExited += (_, _) => { if (drag == null) ProtectedCursor = null; };
    }

    private double Widest() => Math.Max((around?.ActualWidth ?? 1200) - ChatKeeps, Narrowest);

    /// <summary>In a smaller window the panel gives way, so the chat keeps its place; the chosen width comes back with the room.</summary>
    private void Fit(object sender, SizeChangedEventArgs? e)
    {
        if (drag == null) Width = Math.Clamp(Settings.Shared.FilesPanelWidth, Narrowest, Widest());
    }

    /// <summary>The height of the tree: all of it without an open file, else what the user chose, or two fifths.</summary>
    private void Divide()
    {
        bool two = shownFile != null;
        double chosen = Settings.Shared.FilesPanelTree;
        viewerRow.Height = new GridLength(two ? 1.4 : 0, GridUnitType.Star);
        treeRow.Height = two && chosen > 0
            ? new GridLength(Math.Clamp(chosen, LowestTree, Math.Max(ActualHeight - RowDefinitions[0].ActualHeight - LowestViewer, LowestTree)))
            : new GridLength(1, GridUnitType.Star);
    }

    private void OpenTerminal()
    {
        if (folder == null) return;
        foreach (var program in new[] { "wt.exe", "powershell.exe" })
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program) { WorkingDirectory = folder, UseShellExecute = true });
                return;
            }
            catch (System.ComponentModel.Win32Exception e) { App.Log(e); }
    }

    private void OpenShown()
    {
        if (shownFile != null && !WorkspaceFiles.Runs(shownFile)) DocUi.Open(shownFile);
    }

    /// <summary>The folder of the conversation on screen; another folder starts with all closed.</summary>
    public void SetFolder(string? path)
    {
        if (string.Equals(path, folder, StringComparison.OrdinalIgnoreCase)) return;
        folder = path;
        open.Clear();
        CloseFile();
        title.Text = path == null ? "" : IOPath.GetFileName(IOPath.TrimEndingDirectorySeparator(path));
        parent.Text = path == null ? "" : IOPath.GetDirectoryName(IOPath.TrimEndingDirectorySeparator(path)) ?? "";
        ToolTipService.SetToolTip(title, path);
        shownTree = null;
        Watch();
        Redraw();
    }

    private void Watch()
    {
        StopWatching();
        if (folder == null || !IsLoaded || !Directory.Exists(folder)) return;
        try
        {
            watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            FileSystemEventHandler changed = (_, e) => Changed(e.FullPath);
            watcher.Changed += changed;
            watcher.Created += changed;
            watcher.Deleted += changed;
            watcher.Renamed += (_, e) => Changed(e.FullPath);
            watcher.Error += (_, _) => DispatcherQueue.TryEnqueue(Restart);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { App.Log(e); }
    }

    private void StopWatching()
    {
        watcher?.Dispose();
        watcher = null;
    }

    private void Changed(string path)
    {
        if (path.Contains(@"\.git\", StringComparison.OrdinalIgnoreCase) || path.EndsWith(@"\.git", StringComparison.OrdinalIgnoreCase)) return;
        // many changes in a row (a build, a write in pieces) are one redraw
        DispatcherQueue.TryEnqueue(() => { if (!settle.IsRunning) settle.Start(); });
    }

    private void Restart()
    {
        Watch();
        Reload();
    }

    /// <summary>Also when the disk still says the same: another folder opened, another file chosen.</summary>
    private void Redraw()
    {
        redraw = true;
        Reload();
    }

    /// <summary>Reads the open folders off this thread (a network drive or a sleeping disk can take seconds), then draws what differs.</summary>
    private async void Reload()
    {
        if (reading) { readAgain = true; return; }
        reading = true;
        try
        {
            do
            {
                readAgain = false;
                if (folder is not { } root)
                {
                    Draw(null);
                    continue;
                }
                var folders = open.ToList();
                var now = await Task.Run(() => WorkspaceFiles.Look(root, folders));
                if (folder != root) { readAgain = true; continue; }
                // something was clicked meanwhile: read once more before drawing
                if (readAgain) continue;
                if (redraw || !now.Same(shownTree)) Draw(now);
                if (shownFile != null)
                {
                    if (File.Exists(shownFile)) ShowFile(shownFile, again: true);
                    else CloseFile();
                }
            }
            while (readAgain);
        }
        catch (Exception e) { App.Log(e); }
        finally { reading = false; }
    }

    private void Draw(WorkspaceFiles.Snapshot? now)
    {
        var took = System.Diagnostics.Stopwatch.StartNew();
        double at = shownTree == null ? 0 : treeScroll.VerticalOffset;
        redraw = false;
        shownTree = now;
        tree.Children.Clear();
        dots.Clear();
        if (now == null) { collapse.Show(false); return; }
        if (!now.Folders.TryGetValue(now.Root, out _))
        {
            collapse.Show(false);
            tree.Children.Add(Note(L("Deze map bestaat niet meer."), 0));
            return;
        }
        open.RemoveWhere(p => !now.Folders.ContainsKey(p));
        collapse.Show(open.Count > 0);
        int rows = 0;
        AddFolder(now, now.Root, 0, ref rows);
        if (rows == 0) tree.Children.Add(Empty());
        treeScroll.UpdateLayout();
        treeScroll.ChangeView(null, at, null, true);
        // a tree of thousands of files that keeps changing may not keep the chat busy
        settle.Interval = TimeSpan.FromMilliseconds(Math.Clamp(took.ElapsedMilliseconds * 10, 400, 4000));
    }

    private static StackPanel Empty()
    {
        var o = Ui.V(6, Ui.Icon(Glyph.Folder, 24, Theme.Tertiary), Ui.Label(L("Deze map is nog leeg."), 14, Theme.Secondary), Ui.Caption(L("Wat het model hier maakt, zie je meteen."), Theme.Tertiary));
        foreach (var part in o.Children.OfType<FrameworkElement>()) part.HorizontalAlignment = HorizontalAlignment.Center;
        o.Margin = new Thickness(12, 40, 12, 0);
        return o;
    }

    private void AddFolder(WorkspaceFiles.Snapshot now, string path, int depth, ref int rows)
    {
        if (!now.Folders.TryGetValue(path, out var listing)) return;
        var (entries, more) = listing;
        foreach (var e in entries)
        {
            if (rows >= 3000) return;   // a folder with a tree of node_modules: the rest stays out
            tree.Children.Add(Row(e, depth));
            rows++;
            if (e.IsFolder && open.Contains(e.Path)) AddFolder(now, e.Path, depth + 1, ref rows);
        }
        if (more > 0) tree.Children.Add(Note(L($"en nog {more}"), depth));
    }

    private Button Row(WorkspaceFiles.Entry e, int depth)
    {
        bool isOpen = e.IsFolder && open.Contains(e.Path);
        bool chosen = !e.IsFolder && string.Equals(e.Path, shownFile, StringComparison.OrdinalIgnoreCase);
        var chevron = Ui.Icon(e.IsFolder ? (isOpen ? Glyph.ChevronDown : Glyph.ChevronRight) : "", 10, Theme.Secondary);
        var name = Ui.Label(e.Name, 13);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        FrameworkElement label = name;
        if (!e.IsFolder && DateTime.UtcNow - e.Modified < Fresh)
        {
            var dot = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 6, Height = 6, Fill = Theme.Solid(Theme.Mint), VerticalAlignment = VerticalAlignment.Center };
            dot.Tip(L("Net gewijzigd"));
            dots.Add((dot, e.Modified));
            label = Ui.Row("auto,auto", 6, name, dot);
            label.HorizontalAlignment = HorizontalAlignment.Left;
        }
        var line = Ui.Row("14,18,*,auto", 4, chevron, FileIcon(e.Name, e.IsFolder, 13), label, e.IsFolder ? null : Ui.Caption(WorkspaceFiles.Size(e.Size), Theme.Tertiary, 11));
        line.Margin = new Thickness(depth * 14, 0, 0, 0);
        var b = ChatUi.Plain(line, () =>
        {
            if (e.IsFolder)
            {
                if (!open.Remove(e.Path)) open.Add(e.Path);
                Redraw();
            }
            else ShowFile(e.Path, again: false);
        });
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.Padding = new Thickness(6, 3, 8, 3);
        if (chosen) b.Background = Theme.Solid(Theme.Accent, 0.28);
        // made when asked for: a tree can have thousands of rows
        b.ContextRequested += (_, a) =>
        {
            a.Handled = true;
            var menu = Menu(e);
            if (a.TryGetPosition(b, out var at)) menu.ShowAt(b, at);
            else menu.ShowAt(b);
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, e.Name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(b, !e.IsFolder ? WorkspaceFiles.Size(e.Size) : isOpen ? L("Uitgeklapte map") : L("Ingeklapte map"));
        return b;
    }

    private static MenuFlyout Menu(WorkspaceFiles.Entry e)
    {
        var menu = new MenuFlyout();
        void Item(string text, Action run)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        if (!e.IsFolder && !WorkspaceFiles.Runs(e.Name)) Item(L("Openen"), () => DocUi.Open(e.Path));
        Item(L("Toon in Verkenner"), () => DocUi.Reveal(e.Path));
        Item(L("Kopieer pad"), () => Ui.Copy(e.Path));
        return menu;
    }

    /// <summary>An icon and a colour per kind of file, so a folder of code, pictures and builds reads at a glance.</summary>
    private static FrameworkElement FileIcon(string name, bool isFolder, double size)
    {
        (string Glyph, Windows.UI.Color? Tint) i = isFolder ? (Glyph.Folder, Theme.Amber) : WorkspaceFiles.IsImage(name) ? (Glyph.Image, Theme.Pink) : IOPath.GetExtension(name).ToLowerInvariant() switch
        {
            ".cs" or ".py" or ".js" or ".ts" or ".tsx" or ".jsx" or ".swift" or ".c" or ".h" or ".cpp" or ".hpp" or ".java" or ".kt" or ".go" or ".rs" or ".rb" or ".php" or ".lua" or ".bas" or ".vb" or ".sql"
                => (Glyph.Code, Theme.Accent),
            ".asm" or ".s" or ".inc" or ".a65" or ".sym" or ".lst" => (Glyph.Cpu, Theme.Violet),
            ".ps1" or ".psm1" or ".sh" or ".bat" or ".cmd" => (Glyph.Terminal, Theme.Mint),
            ".json" or ".yaml" or ".yml" or ".xml" or ".toml" or ".ini" or ".csv" or ".xaml" or ".csproj" or ".sln" or ".slnx" => (Glyph.Gears, Theme.Amber),
            ".html" or ".htm" or ".css" or ".svg" => (Glyph.Globe, Theme.Cyan),
            ".prg" or ".d64" or ".t64" or ".crt" or ".bin" or ".raw" or ".exe" or ".dll" or ".msi" or ".o" or ".obj" => (Glyph.Box, Theme.Amber),
            ".zip" or ".gz" or ".tar" or ".7z" or ".rar" => (Glyph.Zip, null),
            ".pdf" => (Glyph.Pdf, Theme.Pink),
            ".wav" or ".mp3" or ".sid" or ".mod" or ".flac" or ".m4a" => (Glyph.Sound, Theme.Cyan),
            ".log" => (Glyph.Log, null),
            _ => (Glyph.Document, null),
        };
        return Ui.Icon(i.Glyph, size, i.Tint is { } t ? Theme.Solid(t) : Theme.Secondary);
    }

    private static TextBlock Note(string s, int depth)
    {
        var t = Ui.Label(s, 12, Theme.Secondary);
        t.Margin = new Thickness(depth * 14 + 30, 4, 6, 4);
        return t;
    }

    private void ShowFile(string path, bool again)
    {
        bool same = string.Equals(path, shownFile, StringComparison.OrdinalIgnoreCase);
        var stamp = Stamp(path);
        // something else in the folder changed
        if (again && same && stamp == fileStamp) return;
        (shownFile, fileStamp) = (path, stamp);
        fileIcon.Child = FileIcon(path, false, 14);
        fileName.Text = IOPath.GetFileName(path);
        ToolTipService.SetToolTip(fileName, IOPath.GetRelativePath(folder ?? "", path));
        openFile.Show(!WorkspaceFiles.Runs(path));
        openInstead.Show(!WorkspaceFiles.Runs(path));
        bool image = WorkspaceFiles.IsImage(path);
        var content = image ? new WorkspaceFiles.Content(null, null) : WorkspaceFiles.Read(path);
        fileText = content.Text;
        copy.Show(fileText != null);
        fileNote.Text = content.Note ?? "";
        fileNote.Show(content.Note != null);
        codeScroll.Show(fileText != null);
        picture.Show(image);
        nothing.Show(fileText == null && !image);
        if (fileText != null)
        {
            // the model writes on in the file that is open: stay where the reader is, or follow the end of a log
            bool atEnd = same && codeScroll.VerticalOffset > 0 && codeScroll.VerticalOffset >= codeScroll.ScrollableHeight - 4;
            code.Set(fileText, CodeColors.TagFor(path));
            codeScroll.UpdateLayout();
            if (!same) codeScroll.ChangeView(0, 0, null, true);
            else if (atEnd) codeScroll.ChangeView(null, codeScroll.ScrollableHeight, null, true);
        }
        else code.Set("", "");
        if (image) ShowPicture(path);
        else picture.Clear();
        viewer.Show(true);
        splitter.Show(true);
        Divide();
        Details(path);
        if (!again) Redraw();
    }

    private async void ShowPicture(string path)
    {
        bool shown = await picture.Show(path);
        if (path != shownFile) return;
        picture.Show(shown);
        nothing.Show(!shown);
        Details(path);
    }

    private static (DateTime, long) Stamp(string path)
    {
        try { return new FileInfo(path) is { Exists: true } f ? (f.LastWriteTimeUtc, f.Length) : default; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; }
    }

    /// <summary>Its size, how long ago it changed, and of a picture its pixels.</summary>
    private void Details(string path)
    {
        var (changed, size) = fileStamp;
        var parts = new List<string> { WorkspaceFiles.Size(size) };
        if (changed != default) parts.Add(Sidebar.Ago(changed));
        if (WorkspaceFiles.IsImage(path) && picture.PixelWidth > 0) parts.Add($"{picture.PixelWidth} × {picture.PixelHeight}");
        fileDetails.SetIfChanged(string.Join(" · ", parts));
    }

    private void CloseFile()
    {
        if (shownFile == null) return;
        (shownFile, fileText, fileStamp) = (null, null, default);
        code.Set("", "");
        picture.Clear();
        viewer.Show(false);
        splitter.Show(false);
        Divide();
        Redraw();
    }

    /// <summary>For --file=path (debug): opens it as a click does.</summary>
    public void Open(string path)
    {
        for (var up = IOPath.GetDirectoryName(path); up != null && up != folder; up = IOPath.GetDirectoryName(up)) open.Add(up);
        if (File.Exists(path)) ShowFile(path, again: false);
        else { open.Add(path); Redraw(); }
    }
}
