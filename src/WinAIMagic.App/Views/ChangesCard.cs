using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using WinAIMagic.Chat;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App.Views;

/// <summary>Puts files of an answer back, after a question that names what would be lost. The rows of the chat know nothing of the
/// conversation they are in; this does.</summary>
internal sealed class FileRestorer(AppState app, Guid conversation)
{
    /// <summary>The answer a restore is noted in: the last message of the row.</summary>
    public Guid Answer { get; set; }

    /// <summary>A button that puts these back. Not while the model works in this conversation: it would change the files under it.</summary>
    public Button Button(string title, Func<IReadOnlyList<FileChange>> changes)
    {
        Button button = null!;
        button = Ui.Btn(title, async () =>
        {
            button.IsEnabled = false;
            try { await Ask(changes()); }
            finally { button.IsEnabled = true; }
        });
        app.Watch(button, () => button.Show(!app.Chat.IsBusy(conversation)));
        return button;
    }

    private async Task Ask(IReadOnlyList<FileChange> changes)
    {
        try
        {
            var later = new List<string>();
            foreach (var c in changes) later.AddRange(await FileSnapshots.Shared.PlanAsync(c));
            var names = changes.SelectMany(c => c.Files).Select(f => f.Path).ToList();
            var text = string.Join("\n", names.Take(8)) + (names.Count > 8 ? "\n" + L($"en nog {names.Count - 8}") : "");
            if (later.Count > 0) text += "\n\n" + L($"Daarna nog veranderd, dat gaat ook terug: {string.Join(", ", later.Take(8))}.");
            text += "\n\n" + L("Je kunt dit daarna weer ongedaan maken.");
            if (await Ui.Ask(app, L("Bestanden terugzetten?"), text, L("Zet terug")) != ContentDialogResult.Primary) return;

            var failed = new List<string>();
            foreach (var c in changes) failed.AddRange(await app.Store.RestoreAsync(c, Answer, conversation));
            if (failed.Count > 0) await Ui.Ask(app, L("Terugzetten"), L($"Niet teruggezet: {string.Join(", ", failed.Take(10))}"), null, close: "OK");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await Ui.Ask(app, L("Terugzetten"), e.Message, null, close: "OK");
        }
    }
}

/// <summary>What an answer changed in the work folder, under it: the files, their changes, and a button to put them back.</summary>
internal sealed partial class ChangesCard : Grid
{
    private readonly RowMemory memory;
    private string shown = "";

    public ChangesCard(RowMemory memory)
    {
        this.memory = memory;
#if DEBUG
        // for a picture of the app (--shot): the list and the first file open
        if (Environment.GetCommandLineArgs().Contains("--open-changes")) memory.Changes = true;
#endif
        CornerRadius = new CornerRadius(10);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Visibility = Visibility.Collapsed;
    }

    /// <summary>The steps of the answer, in order; cheap when nothing changed.</summary>
    public void Update(IReadOnlyList<ToolActivity> steps)
    {
        var changes = steps.Where(s => s.Change != null).ToList();
        var without = steps.Where(s => s.NoSnapshot != null).ToList();
        var key = string.Join(",", changes.Concat(without).Select(s => s.Id));
        if (key == shown) return;
        shown = key;
        this.Show(key.Length > 0);
        if (key.Length > 0) Fill([.. changes.Select(s => s.Change!)], without);
    }

    private void Fill(List<FileChange> steps, List<ToolActivity> without)
    {
        var total = FileChange.Total(steps);
        var undo = steps.Count > 0 && steps[^1].Restore == true ? steps[^1] : null;
        var body = Ui.V(6);
        if (total.Count > 0 || undo != null)
        {
            var buttons = Ui.H(8);
            if (memory.Files is { } files)
            {
                if (undo != null && undo.Files.Count > 0) buttons.Children.Add(files.Button(L("Maak ongedaan"), () => [undo]));
                if (total.Any(c => c.Files.Count > 0)) buttons.Children.Add(files.Button(L("Zet alles terug"), () => total));
            }
            int count = total.Sum(c => c.Files.Count + (c.Skipped?.Count ?? 0));
            var title = count == 0 ? L("Bestanden teruggezet") : count == 1 ? L("1 bestand gewijzigd") : L($"{count} bestanden gewijzigd");
            if (total.Count == 0) body.Children.Add(Ui.Row("*,auto", 12, Ui.H(6, Ui.Icon(Glyph.Refresh, 13, Theme.Secondary), Ui.Label(title, 13, Theme.Secondary, FontWeights.Medium)), buttons));
            else
            {
                var list = Ui.V(10);
                list.Margin = new Thickness(0, 4, 0, 0);
                list.Show(memory.Changes);
                void Open(bool on)
                {
                    memory.Changes = on;
                    if (on && list.Children.Count == 0) foreach (var c in total) list.Children.Add(new ChangedFiles(c));
                    list.Show(on);
                }
                var fold = new Disclosure(Glyph.Document, memory.Changes, Open);
                fold.SetTitle(title, false);
                fold.VerticalAlignment = VerticalAlignment.Center;
                body.Children.Add(Ui.Row("*,auto", 12, fold, buttons));
                body.Children.Add(list);
            }
        }
        if (without.Count > 0)
        {
            var why = without[0].NoSnapshot!;
            body.Children.Add(Ui.Caption(without.Count == 1 ? L($"Van 1 stap is geen momentopname: {why}.") : L($"Van {without.Count} stappen is geen momentopname: {why}."), Theme.Tertiary));
        }
        bool card = total.Count > 0 || undo != null;
        Padding = new Thickness(card ? 10 : 0);
        Background = Theme.Solid(Colors.White, card ? 0.05 : 0);
        Children.Clear();
        Children.Add(body);
    }
}

/// <summary>The files of a change, each with its text changes behind a click.</summary>
internal sealed partial class ChangedFiles : StackPanel
{
    private const int First = 30;
    private static readonly Brush Added = new SolidColorBrush(Theme.Mint), Gone = new SolidColorBrush(Theme.Pink), Other = new SolidColorBrush(Theme.Amber), Place = new SolidColorBrush(Theme.Accent);
    private readonly FileChange change;
    private (FileChange.Item File, Border View)? open;

    public ChangedFiles(FileChange change)
    {
        this.change = change;
        Spacing = 2;
        foreach (var f in change.Files.Take(First)) Children.Add(Row(f));
        if (change.Files.Count > First)
        {
            Button more = null!;
            more = ChatUi.Plain(Ui.Label(L($"Toon alle {change.Files.Count} bestanden"), 12, Place), () =>
            {
                int at = Children.IndexOf(more);
                Children.RemoveAt(at);
                foreach (var f in change.Files.Skip(First)) Children.Insert(at++, Row(f));
            });
            more.Padding = new Thickness(4, 2, 6, 3);
            Children.Add(more);
        }
        if (change.Skipped is { Count: > 0 } big) Children.Add(Ui.Caption(L($"Te groot om te bewaren, dus niet terug te zetten: {string.Join(", ", big.Take(5))}"), Other));
#if DEBUG
        if (Environment.GetCommandLineArgs().Contains("--open-changes") && Children[0] is StackPanel first) _ = Toggle(change.Files[0], first);
#endif
    }

    private StackPanel Row(FileChange.Item f)
    {
        var (mark, color, name) = f.Before == null ? ("+", Added, L("Nieuw")) : f.After == null ? ("−", Gone, L("Verwijderd")) : ("~", Other, L("Gewijzigd"));
        var sign = Ui.Label(mark, 13, color, FontWeights.Bold, mono: true);
        sign.Width = 12;
        var path = Ui.Label(f.Path, 13, Theme.Primary, mono: true);
        path.TextTrimming = TextTrimming.CharacterEllipsis;
        var counts = Ui.Label(f is { Added: { } a, Removed: { } r } ? $"+{a} −{r}" : "", 12, Theme.Tertiary);
        var panel = new StackPanel { Spacing = 2 };
        var button = ChatUi.Plain(Ui.Row("auto,*,auto", 6, sign, path, counts), () => _ = Toggle(f, panel), $"{name}: {f.Path}");
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new Thickness(4, 2, 6, 3);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"{name}: {f.Path}");
        panel.Children.Add(button);
        return panel;
    }

    private async Task Toggle(FileChange.Item f, StackPanel panel)
    {
        bool same = open?.File == f;
        if (open is { } was) (was.View.Parent as StackPanel)?.Children.Remove(was.View);
        open = null;
        if (same) return;
        var text = new TextBlock { FontFamily = Theme.Mono, FontSize = 12, IsTextSelectionEnabled = true, Margin = new Thickness(8), Text = "…" };
        var view = new Border
        {
            CornerRadius = new CornerRadius(8), Background = Theme.Solid(Colors.Black, 0.35),
            Child = new ScrollViewer
            {
                Content = text, MaxHeight = 260, ZoomMode = ZoomMode.Disabled, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            },
        };
        open = (f, view);
        panel.Children.Add(view);
        string diff;
        try { diff = await FileSnapshots.Shared.DiffAsync(f, change.Folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { diff = L("Deze momentopname is er niet meer (na 30 dagen worden ze opgeruimd)."); }
        if (open?.View != view) return;
        text.Inlines.Clear();
        foreach (var line in diff.Split('\n'))
        {
            if (text.Inlines.Count > 0) text.Inlines.Add(new LineBreak());
            var run = new Run { Text = line };
            if (line.StartsWith('+')) run.Foreground = Added;
            else if (line.StartsWith('-')) run.Foreground = Gone;
            else if (line.StartsWith("@@", StringComparison.Ordinal)) run.Foreground = Place;
            text.Inlines.Add(run);
        }
    }
}
