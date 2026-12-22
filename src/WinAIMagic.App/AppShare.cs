using System.ComponentModel;
using WinAIMagic.App.Views;
using WinAIMagic.Chat.Agent;
using WinAIMagic.Chat.Share;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App;

/// <summary>Sharing (Instellingen → Delen): the chat page for colleagues, /v1 for programs and the owner's own phone.</summary>
public sealed partial class AppState
{
    private ShareServer? share;
    private BrowserWindow? guests;

    /// <summary>First asked for on the UI thread, where the conversations live. A copy with test data listens on this PC only.</summary>
    public ShareServer Share => share ??= new ShareServer(Chat, Store, () => BaseUrl, () => EngineState.IsRunning, EnsureModelForChat,
        () => ChatModel is { } m ? new ShareModel(m.Id, m.Name, Host.WhyNoImages == null) : null)
    {
        Owner = SynchronizationContext.Current, LoopbackOnly = Program.TestData, SendToTeam = SendToTeam,
    };

    /// <summary>With the tasks, once the window is there.</summary>
    private void StartShare()
    {
        BrowserTools.ForColleagues.Host ??= guests = new BrowserWindow(Ui, forColleagues: true);
        Share.Changed += Notify;
        // a conversation can now be deleted from the phone or the chat page while it is open here
        Store.Changed += id => { if (id == null) Ui.TryEnqueue(LeaveDeleted); };
        Settings.PropertyChanged += OnShareSetting;
        Share.Apply();
    }

    private void LeaveDeleted()
    {
        if (Pane is { Kind: PaneKind.Chat, Conversation: { } open } && Store.Find(open) == null && Store.Selection is { } next) Pane = new Pane(PaneKind.Chat, next);
    }

    /// <summary>Whoever changes a share setting, the server follows. Not for the paired phones: those it writes itself.</summary>
    private void OnShareSetting(object? _, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is { } name && name.StartsWith("Share", StringComparison.Ordinal) && name != nameof(Settings.ShareDevices))
            Ui.TryEnqueue(() => share?.Apply());
    }

    private void StopShare()
    {
        Settings.PropertyChanged -= OnShareSetting;
        share?.Dispose();
        guests?.Close();
    }

    /// <summary>Somebody can come in from the network: the app stays in the notification area for them.</summary>
    private bool ShareWanted => Settings.ShareEnabled || Settings.SharePhone;

    /// <summary>Somebody on the network has the model at work: it is not stopped under them.</summary>
    public bool ShareBusy => share?.Busy == true;

    public static string PeerName(Peer p) => p.Kind switch
    {
        PeerKind.Phone => p.Name,
        PeerKind.Colleague => L($"Chatpagina op {p.Name}"),
        _ => L($"Programma op {p.Name}"),
    };

    public void OpenShareSettings() => SettingsDialog.Show(this, "share");
}
