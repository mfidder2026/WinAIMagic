using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using WinAIMagic.Studio;
using static WinAIMagic.App.Views.SettingsDialog;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App.Views;

/// <summary>Instellingen → Geheugen: the switch (off by default) and what is remembered, to change or to forget. The files stay the truth:
/// the list is read again when the user comes back from another program.</summary>
public sealed class MemoryPane
{
    private readonly AppState app;
    private readonly StackPanel list = Ui.V(12);
    /// <summary>The memory whose sentence is being changed.</summary>
    private string? editing;

    public FrameworkElement View { get; }

    public MemoryPane(AppState app)
    {
        this.app = app;
        var s = Settings.Shared;
        View = Tab(
            Section(L("Geheugen"),
                Toggle(L("Onthoud dingen over gesprekken heen"), s.Memory, v => { s.Memory = v; Refresh(); },
                    L("Vertel je het model iets dat ook later geldt, dan bewaart het dat in een leesbaar bestand op deze pc en geeft het mee aan nieuwe gesprekken. Een gesprek dat al loopt verandert niet. Niet in gedeelde chats, Telegram, taken en de Studio, en nooit in een beurt die het web las."))),
            Section(L("Wat het model onthield"), list));
        Refresh();
        void Back(object _, WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated && editing == null) Refresh();
        }
        View.Loaded += (_, _) => app.Window.Activated += Back;
        View.Unloaded += (_, _) => app.Window.Activated -= Back;
    }

    private void Refresh()
    {
        list.Children.Clear();
        var items = Memory.All();
        foreach (var item in items) list.Children.Add(item.Name == editing ? Editor(item) : Row(item));
        int fitting = Memory.Fitting(items).Count;
        if (fitting < items.Count)
            list.Children.Add(Note(L($"De nieuwste {fitting} van {items.Count} gaan mee met een gesprek; de rest past niet."), Theme.Solid(Theme.Amber)));
        list.Children.Add(Ui.Row("*,auto", 12,
            Note(items.Count == 0 ? L("Nog niets onthouden.") : L("Je mag de bestanden zelf aanpassen of toevoegen.")),
            Ui.Btn(L("Toon in Verkenner"), () =>
            {
                Directory.CreateDirectory(Memory.Folder);
                Composer.OpenFolder(Memory.Folder);
            })));
    }

    private Grid Row(Memory.Item item)
    {
        var text = Ui.Label(item.Text, 14, wrap: true, select: true);
        text.MaxLines = 4;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        var date = Ui.Caption(item.Date.ToLocalTime().ToString("d", AppLanguages.Current.Culture()), Theme.Tertiary, 11);
        var edit = Ui.IconBtn(Glyph.NewChat, () => { editing = item.Name; Refresh(); }, L("Bewerken"));
        // the question in a flyout: a second dialog cannot open over Instellingen
        var flyout = new Flyout();
        flyout.Content = Ui.V(10, Ui.Bold(L("Dit vergeten?")), Ui.Caption(L("Het bestand gaat naar de prullenbak.")),
            Ui.Btn(L("Vergeet dit"), () => { flyout.Hide(); Forget(item); }, Glyph.Trash, Theme.Red));
        var forget = Ui.IconBtn(Glyph.Trash, () => { }, L("Vergeet dit"));
        forget.Flyout = flyout;
        return Ui.Row("*,auto,auto", 4, Ui.V(1, text, date), edit, forget);
    }

    private StackPanel Editor(Memory.Item item)
    {
        var box = new TextBox { Text = item.Text, TextWrapping = TextWrapping.Wrap, MaxLength = Memory.MaxLength };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, L("Bewerken"));
        void Done() { editing = null; Refresh(); }
        var save = Ui.Btn(L("Bewaar"), () => { Guarded(() => Memory.Change(item, box.Text)); Done(); }, Glyph.Check, Theme.Accent);
        box.TextChanged += (_, _) => save.IsEnabled = box.Text.Trim().Length > 0;
        box.Loaded += (_, _) => box.Focus(FocusState.Programmatic);
        var buttons = Ui.H(8, Ui.Btn(L("Annuleren"), Done), save);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        return Ui.V(6, box, buttons);
    }

    private void Forget(Memory.Item item)
    {
        Guarded(() => RecycleBin.Move(item.File));
        Refresh();
    }

    private static void Guarded(Action change)
    {
        try { change(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Error("Geheugen", e.Message); }
    }
}
