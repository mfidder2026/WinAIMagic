using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using WinAIMagic.Studio.Meetings;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App;

/// <summary>Windows notifications: a task is done, needs approval, or went wrong. A click opens its conversation. When Windows
/// will not take the app's notifications (an unusual setup), the tray icon shows a balloon instead.</summary>
public static class Notifier
{
    private static AppState? app;
    private static bool registered;

    public static void SetUp(AppState state)
    {
        app = state;
        // a portable copy registers nothing with Windows (it leaves no traces): its notices go through the tray icon
        if (registered || Program.TestData || WinAIMagic.Core.Support.Paths.Portable) return;
        try
        {
            AppNotificationManager.Default.NotificationInvoked += (_, e) =>
            {
                if (e.Arguments.TryGetValue("call", out var what))
                {
                    app?.Ui.TryEnqueue(() =>
                    {
                        if (Enum.TryParse<CallOffers.Answer>(what, out var answer)) { app.CallOffers.Reply(answer); return; }
                        // a click beside the buttons: the card on the page asks the same
                        app.Pane = new Pane(PaneKind.Meetings);
                        if (app.Window is ShellWindow shell) shell.ShowFromTray();
                    });
                    return;
                }
                var id = e.Arguments.TryGetValue("conversation", out var s) && Guid.TryParse(s, out var g) ? g : (Guid?)null;
                app?.Ui.TryEnqueue(() =>
                {
                    if (app.Window is ShellWindow w) w.ShowFromTray();
                    if (id is { } conversation) app.Open(conversation);
                });
            };
            AppNotificationManager.Default.Register();
            registered = true;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            App.Log(e);
        }
    }

    public static void Post(string title, string body, Guid? conversation)
    {
        body = body.Length > 240 ? body[..240] + "…" : body;
        if (registered)
        {
            try
            {
                var b = new AppNotificationBuilder().AddText(title).AddText(body);
                if (conversation is { } id) b.AddArgument("conversation", id.ToString());
                AppNotificationManager.Default.Show(b.BuildNotification());
                return;
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { App.Log(e); }
        }
        (app?.Window as ShellWindow)?.Tray.Balloon(title, body);
    }

    private const string CallTag = "call";

    /// <summary>A question about an online conversation: record it, or stop. Without a sound; the buttons answer it.</summary>
    public static void AskCall(bool start, string title, string body)
    {
        if (registered)
        {
            try
            {
                var b = new AppNotificationBuilder().AddText(title).AddText(body).AddArgument("call", "open").SetTag(CallTag).MuteAudio();
                void Button(string text, CallOffers.Answer a) => b.AddButton(new AppNotificationButton(text).AddArgument("call", a.ToString()));
                Button(start ? L("Opnemen") : L("Stop de opname"), CallOffers.Answer.Yes);
                Button(start ? L("Niet nu") : L("Ga door"), CallOffers.Answer.No);
                if (start) Button(L("Nooit voor deze app"), CallOffers.Answer.Never);
                AppNotificationManager.Default.Show(b.BuildNotification());
                return;
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { App.Log(e); }
        }
        // (a balloon has no buttons: the page Opnames asks the same)
        (app?.Window as ShellWindow)?.Tray.Balloon(title, body);
    }

    public static async void WithdrawCall()
    {
        if (!registered) return;
        try { await AppNotificationManager.Default.RemoveByTagAsync(CallTag); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { App.Log(e); }
    }

    public static void Shutdown()
    {
        if (!registered) return;
        try { AppNotificationManager.Default.Unregister(); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        registered = false;
    }
}
