using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App;

/// <summary>What asks before work is cut off: quitting, stopping the model and starting another one.</summary>
public sealed partial class AppState
{
    /// <summary>What quitting would cut off, in a sentence; null when nothing works.</summary>
    public string? WorkInProgress => Recorder.IsActive ? L("Er wordt een gesprek opgenomen; wat er al is, blijft bewaard.")
        : MeetingWork.Busy ? MeetingLine
        : ModelWork;

    private static string MeetingLine => L("Er wordt nog aan een opname gewerkt; daarna kun je verder waar het gebleven was.");

    /// <summary>The same for the models only.</summary>
    private string? ModelWork => Chat.Busy ? L("Het model werkt nog aan een antwoord.")
        : studio?.Busy == true ? L("Er wordt nog aan een document geschreven.")
        : Host.Images.Busy ? L("Er wordt nog een afbeelding gemaakt.")
        : null;

    /// <summary>For a button that stops the model or starts another: asks when that cuts off work. (An image has an engine of its own.)</summary>
    public async Task<bool> MayStopModel()
    {
        var work = MeetingUsesModel ? MeetingLine : Chat.Busy || studio?.Busy == true ? ModelWork : null;
        if (work == null) return true;
        return await Views.Ui.Ask(this, L("Het model stoppen?"), L($"{work} Dat stopt dan ook."), L("Stoppen"), danger: true) == ContentDialogResult.Primary;
    }

    /// <summary>What the user clicked, once he agrees to what it cuts off.</summary>
    public async void WhenModelMayStop(Action then)
    {
        try { if (await MayStopModel()) then(); }
        catch (COMException e) { App.Log(e); }   // another dialog is open
    }

    /// <summary>Whether the app may quit now. Windows' own question: the window may be hidden, or show a dialog already.</summary>
    public bool MayQuit()
    {
        if (WorkInProgress is not { } work) return true;
        const uint yesNo = 0x4, warning = 0x30, noIsDefault = 0x100, inFront = 0x10000;
        const int yes = 6;
        return MessageBox(WinRT.Interop.WindowNative.GetWindowHandle(Window), L($"{work} Dat stopt dan ook."), L("WinAIMagic stoppen?"), yesNo | warning | noIsDefault | inFront) == yes;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    private static extern int MessageBox(IntPtr owner, string text, string title, uint type);
}
