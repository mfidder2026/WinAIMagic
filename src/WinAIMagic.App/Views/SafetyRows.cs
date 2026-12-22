using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using static WinAIMagic.App.Views.SettingsDialog;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App.Views;

/// <summary>The settings of the work folder that guard the user's files: the fence around commands, and the snapshots.</summary>
internal static class SafetyRows
{
    public static StackPanel View() => Ui.V(14, Fence(), Snapshots());

    private static StackPanel Fence()
    {
        var s = Settings.Shared;
        var off = Note(L("Let op: een commando kan nu alles lezen en wijzigen wat jij ook kunt."), Theme.Solid(Theme.Amber));
        var why = s.Workspace.Length > 0 && Directory.Exists(s.Workspace) ? CommandSandbox.Refusal(s.Workspace) : null;
        var here = Note(why == null ? "" : L($"In de gekozen werkmap werkt dit niet: {why}. Commando's draaien daar zonder afscherming."), Theme.Solid(Theme.Amber));
        void Warn()
        {
            off.Show(!s.SandboxCommands);
            here.Show(s.SandboxCommands && why != null);
        }
        Warn();
        return Section(L("Afscherming van commando's"),
            Toggle(L("Voer commando's afgeschermd uit"), s.SandboxCommands, v => { s.SandboxCommands = v; Warn(); }),
            Note(L("Een commando van het model wijzigt dan alleen bestanden in de werkmap en in tijdelijke mappen van WinAIMagic. Windows bewaakt dit, ook in de Studio. WinAIMagic zet daarvoor een merkje op de bestanden in de werkmap. Zelf merk je daar niets van, en het gaat weg als je dit uitzet of de map een maand niet gebruikt.")),
            Note(L("Lezen en het internet kan Windows niet voor één programma dichtzetten. WinAIMagic weigert wel een commando dat een plek met sleutels, wachtwoorden, browserprofielen of mail noemt, maar een script kan daar omheen.")),
            off, here);
    }

    private static StackPanel Snapshots()
    {
        var s = Settings.Shared;
        var size = Note("");
        Button clear = null!;
        async void Measure()
        {
            var bytes = await Task.Run(FileSnapshots.Shared.SizeOnDisk);
            size.Text = L($"Momentopnamen op deze pc: {Bytes(bytes)}");
            clear.IsEnabled = bytes > 0;
        }
        // a question in a flyout: Windows shows one dialog at a time, and the settings are one
        Flyout ask = null!;
        var question = Ui.V(10, Ui.Bold(L("Alle momentopnamen verwijderen?")),
            Note(L("Je bestanden zelf blijven zoals ze zijn; eerdere wijzigingen kun je daarna niet meer terugzetten.")),
            Ui.Btn(L("Wis alles"), async () =>
            {
                ask.Hide();
                clear.IsEnabled = false;
                await Task.Run(FileSnapshots.Shared.Clear);
                Measure();
            }, Glyph.Trash));
        ask = ChatUi.Popover(question, 360);
        clear = Ui.Btn(L("Wis alles"), () => ask.ShowAt(clear));
        clear.IsEnabled = false;
        Measure();
        return Section(L("Bestanden terugzetten"),
            Toggle(L("Bewaar een momentopname voor elke stap die bestanden wijzigt"), s.FileSnapshots, v => s.FileSnapshots = v),
            Note(L("Onder een antwoord zie je dan wat er veranderde, en je zet het met een knop terug. De momentopnamen staan los van je eigen git, 30 dagen lang.")),
            Ui.Row("*,auto", 12, size, clear));
    }
}
