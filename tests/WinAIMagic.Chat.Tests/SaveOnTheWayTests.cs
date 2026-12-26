using WinAIMagic.Core.Support;
using Xunit;
using Xunit.Abstractions;

namespace WinAIMagic.Chat.Tests;

/// <summary>What is on disk is what the user has, or he hears that it is not.</summary>
public sealed class SaveOnTheWayTests(ITestOutputHelper output) : ChatTest
{
    [Fact]
    public void AFullDiskIsTold()
    {
        var store = new ConversationStore();
        // a folder in the file's place stands for a disk that takes nothing
        File.Delete(Paths.ConversationsFile);
        Directory.CreateDirectory(Paths.ConversationsFile);
        store.SaveNow();
        Assert.NotNull(store.SaveProblem);
        Directory.Delete(Paths.ConversationsFile);
        store.SaveNow();
        Assert.Null(store.SaveProblem);
        Assert.True(File.Exists(Paths.ConversationsFile));
    }

    /// <summary>The newest state wins, however fast the saves follow each other, and the caller does not wait for the disk.</summary>
    [Fact]
    public void ManySavesKeepTheLast()
    {
        var store = new ConversationStore();
        var c = new Conversation();
        for (int i = 0; i < 3000; i++) c.Messages.Add(new ChatMessage { Role = ChatRole.User, Text = string.Concat(Enumerable.Repeat($"woord {i} ", 300)) });
        store.Conversations = [c];
        store.SaveNow();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int n = 1; n <= 20; n++) { c.Title = $"stand {n}"; store.Save(); }
        var caller = watch.Elapsed;
        store.WaitForDisk();
        output.WriteLine($"SAVE {new FileInfo(Paths.ConversationsFile).Length / 1_000_000} MB: caller {caller.TotalMilliseconds:0} ms, on disk {watch.Elapsed.TotalMilliseconds:0} ms");
        Assert.Equal("stand 20", new ConversationStore().Conversations[0].Title);
        Assert.True(caller < watch.Elapsed);
    }

    /// <summary>What was saved does not change with the conversation while it is being written.</summary>
    [Fact]
    public void ACopyStandsOnItsOwn()
    {
        var m = new ChatMessage { Role = ChatRole.Assistant, Text = "een" };
        var c = new Conversation { Title = "t", Messages = [m] };
        var copy = c.Copy();
        m.Text = "twee";
        c.Messages.Add(new ChatMessage { Role = ChatRole.User, Text = "drie" });
        Assert.Equal(c.Id, copy.Id);
        Assert.Equal(["een"], copy.Messages.Select(x => x.Text));
        Assert.Equal(m.Id, copy.Messages[0].Id);
    }

    [Fact]
    public void AFileThatCannotBeReadIsKept()
    {
        for (int n = 1; n <= 2; n++)
        {
            File.WriteAllText(Paths.ConversationsFile, $"stuk {n}");
            Assert.NotNull(new ConversationStore().LoadProblem);
        }
        Assert.Equal("stuk 1", File.ReadAllText(Paths.ConversationsFile + ".bad"));
        Assert.Equal("stuk 2", File.ReadAllText(Paths.ConversationsFile + ".2.bad"));

        var tasks = Path.Combine(Root, "taken.json");
        File.WriteAllText(tasks, "[{ stuk");
        var store = new TaskStore(tasks);
        Assert.Contains("taken.json.bad", store.LoadProblem);
        store.Save();
        Assert.Equal("[{ stuk", File.ReadAllText(tasks + ".bad"));
        Assert.Null(new TaskStore(tasks).LoadProblem);
    }
}

/// <summary>What the chat screen decides without a screen.</summary>
public sealed class ChatScreenTests : ChatTest
{
    [Fact]
    public void TheChatLetsGoWhenTheUserScrollsUp()
    {
        var end = new ChatPlace(500, 400, 900);
        Assert.False(ChatPlace.Follows(true, end, end with { Top = 420 }));
        // the text grows: the end moves away, the user did nothing
        Assert.True(ChatPlace.Follows(true, end, end with { Height = 1300 }));
        Assert.False(ChatPlace.Follows(false, new(420, 400, 900), new(420, 400, 1300)));
        // a part that folds, or a window that changes, moves the place up by itself
        Assert.True(ChatPlace.Follows(true, new(500, 400, 940), new(440, 400, 880)));
        Assert.True(ChatPlace.Follows(true, end, new(440, 300, 900)));
        // back at the end: it follows again
        Assert.True(ChatPlace.Follows(false, new(420, 400, 900), new(495, 400, 900)));
    }

    [Fact]
    public void ADraftStaysWithItsConversation()
    {
        var store = new ConversationStore();
        Guid a = Guid.NewGuid(), b = store.Conversations[0].Id;
        ChatDraft.Of(a).Text = "half";
        ChatDraft.Of(b).Attachments.Add(new Attachment { Jpeg = [1] });
        Assert.Equal("half", ChatDraft.Of(a).Text);
        Assert.Empty(ChatDraft.Of(a).Attachments);
        Assert.Equal("", ChatDraft.Of(b).Text);
        Assert.False(ChatDraft.Of(b).IsEmpty);
        store.Delete(b);
        Assert.True(ChatDraft.Of(b).IsEmpty);
        ChatDraft.Forget(a);
        ChatDraft.Forget(b);
    }

    [Fact]
    public void TheTeamGoesWithItsDirector()
    {
        var store = new ConversationStore();
        var lead = new Conversation { Title = "regie" };
        var agent = new Conversation { Title = "agent", StudioLead = lead.Id };
        var other = new Conversation { Title = "ander", Messages = [new ChatMessage { Role = ChatRole.User, Text = "x" }] };
        store.Conversations = [lead, agent, other];
        store.Selection = agent.Id;
        Assert.Equal([lead.Id, agent.Id], store.Team(lead.Id));
        store.Delete(lead.Id);
        Assert.Equal([other.Id], store.Conversations.Select(c => c.Id));
        Assert.Equal(other.Id, store.Selection);      // it was on an agent that is gone
    }
}
