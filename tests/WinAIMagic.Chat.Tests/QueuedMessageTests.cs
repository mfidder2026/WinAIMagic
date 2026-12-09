using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Chat.Tests;

/// <summary>Typing while the model works, as in Claude (the Mac's 2f268fb, the owner's request): the message waits, goes to the
/// model with its next step or as the next question, "Nu sturen" stops the model for it, and a stop gives it back.</summary>
public class QueuedMessageTests : ChatTest
{
    private readonly ConversationStore store = new();
    private readonly SlowEngine engine = new();

    public QueuedMessageTests()
    {
        Settings.Shared.WorkspaceTools = true;
        Settings.Shared.RightWrite = "ask";
        Settings.Shared.LearnFromChats = false;
    }

    private (ChatClient Chat, Conversation C, string Dir) Start(bool folder)
    {
        var dir = NewFolder("wacht");
        var c = new Conversation { Workspace = folder ? dir : null };
        store.Conversations = [c];
        return (new ChatClient(new HttpClient(engine) { Timeout = Timeout.InfiniteTimeSpan }), c, dir);
    }

    private List<string> Visible(Guid id) => [.. store.Find(id)!.Messages
        .Where(m => m.Automatic != true && m.Role != ChatRole.Tool && m.Text.Length > 0)
        .Select(m => (m.Role == ChatRole.User ? "vraag: " : "antwoord: ") + m.Text)];

    /// <summary>Typed while a step waits: the model reads it with that step's result, in the same run.</summary>
    [Fact]
    public async Task AMessageGoesWithTheNextStep()
    {
        var (chat, c, _) = Start(folder: true);
        chat.Send("SCHRIJF een bestand", [], c.Id, store, Base);
        await Until(() => chat.ApprovalFor(c.Id) != null);
        chat.Queue("kun je er ook een titel boven zetten?", [], c.Id);
        Assert.Single(chat.Queued(c.Id));
        chat.Answer(chat.ApprovalFor(c.Id)!, true);
        await Until(() => !chat.IsBusy(c.Id));

        Assert.Empty(chat.Queued(c.Id));   // the model took it
        var messages = store.Find(c.Id)!.Messages;
        int tool = messages.FindIndex(m => m.Role == ChatRole.Tool);
        Assert.True(tool >= 0);
        Assert.Equal(ChatRole.User, messages[tool + 1].Role);   // right after the step's result
        Assert.Equal("kun je er ook een titel boven zetten?", messages[tool + 1].Text);
        Assert.Equal("antwoord: Antwoord op: kun je er ook een titel boven zetten?", Visible(c.Id)[^1]);
    }

    /// <summary>Typed while the last words were written: the next question, without the user sending again.</summary>
    [Fact]
    public async Task AMessageAfterTheAnswerIsTheNextQuestion()
    {
        var (chat, c, _) = Start(folder: false);
        chat.Send("hallo", [], c.Id, store, Base);
        chat.Queue("en nog iets", [], c.Id);
        chat.Queue("en dit", [], c.Id);
        await Until(() => !chat.IsBusy(c.Id));
        // two waiting messages go as one question
        Assert.Equal(["vraag: hallo", "antwoord: Antwoord op: hallo", "vraag: en nog iets\n\nen dit", "antwoord: Antwoord op: en nog iets\n\nen dit"], Visible(c.Id));
    }

    /// <summary>"Nu sturen" stops the model where it is and asks at once.</summary>
    [Fact]
    public async Task SendNowStopsTheModelAndSends()
    {
        var (chat, c, dir) = Start(folder: true);
        chat.Send("SCHRIJF een bestand", [], c.Id, store, Base);
        await Until(() => chat.ApprovalFor(c.Id) != null);
        chat.Queue("laat maar, wat is 2+2?", [], c.Id);
        chat.SendNow(c.Id);
        await Until(() => (store.Find(c.Id)!.Messages[^1].Text).Contains("2+2") && !chat.IsBusy(c.Id));
        Assert.Null(chat.ApprovalFor(c.Id));
        Assert.False(File.Exists(Path.Combine(dir, "x.txt")), "the step it waited for did not run");
        Assert.Equal(["vraag: laat maar, wat is 2+2?", "antwoord: Antwoord op: laat maar, wat is 2+2?"], Visible(c.Id)[^2..]);
        // the stopped call still has its answer for the model
        Assert.Single(store.Find(c.Id)!.Messages, m => m.Role == ChatRole.Tool);
    }

    /// <summary>Stop: nothing is sent, and what waited stays for the input field to take back.</summary>
    [Fact]
    public async Task AStopKeepsWhatWaits()
    {
        var (chat, c, _) = Start(folder: true);
        chat.Send("SCHRIJF een bestand", [], c.Id, store, Base);
        await Until(() => chat.ApprovalFor(c.Id) != null);
        chat.Queue("toch niet", [], c.Id);
        chat.Stop(c.Id);
        await Until(() => !chat.IsBusy(c.Id));
        await Task.Delay(600);
        Assert.False(chat.IsBusy(c.Id), "nothing was sent");
        Assert.DoesNotContain("vraag: toch niet", Visible(c.Id));
        Assert.Equal(["toch niet"], chat.TakeQueued(c.Id).Select(q => q.Text));
    }

    [Fact]
    public void TakingOneBack()
    {
        var chat = new ChatClient();
        var id = Guid.NewGuid();
        chat.Queue("een", [], id);
        chat.Queue("twee", [], id);
        Assert.Equal("een", chat.Unqueue(chat.Queued(id)[0].Id, id)?.Text);
        Assert.Equal(["twee"], chat.Queued(id).Select(q => q.Text));
        Assert.NotNull(chat.Unqueue(chat.Queued(id)[0].Id, id));
        Assert.Empty(chat.Queued(id));   // an empty queue is gone
    }

    /// <summary>The app's own nudge gives way to what the user typed: two questions in a row break some chat templates.</summary>
    [Fact]
    public async Task AWaitingMessageReplacesTheNudge()
    {
        var (chat, c, _) = Start(folder: true);
        // in a folder an answer with a call written as text looks unfinished: the app would tell the model to go on
        chat.Send("doe het <tool_call>", [], c.Id, store, Base);
        chat.Queue("en nu?", [], c.Id);
        await Until(() => !chat.IsBusy(c.Id));
        var messages = store.Find(c.Id)!.Messages;
        Assert.DoesNotContain(messages, m => m.Automatic == true);   // no nudge
        Assert.Equal(["vraag: doe het <tool_call>", "antwoord: Antwoord op: doe het <tool_call>", "vraag: en nu?", "antwoord: Antwoord op: en nu?"], Visible(c.Id));
    }
}
