using System.Text.Json;
using WinAIMagic.Core.Support;
using Xunit;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat.Tests;

/// <summary>An error the engine sends inside the stream is an error, not an empty answer: on the Mac the Studio's second engine ran out of
/// GPU memory and every answer read as "the model stopped without working".</summary>
public class StreamErrorTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    [Fact]
    public void LlamaServerErrorInTheStream() =>
        Assert.Equal("Compute error.", ChatClient.StreamError(Json("""{"error":{"code":500,"message":"Compute error.","type":"server_error"}}""")));

    [Fact]
    public void AnOrdinaryChunkIsNoError()
    {
        Assert.Null(ChatClient.StreamError(Json("""{"choices":[{"delta":{"content":"hoi"}}]}""")));
        Assert.Null(ChatClient.StreamError(Json("""{"timings":{"predicted_per_second":40.0}}""")));
    }

    [Fact]
    public void APlainErrorText() => Assert.Equal("engine is recovering", ChatClient.StreamError(Json("""{"error":"engine is recovering"}""")));
}

/// <summary>A long conversation the engine reads again shows how far it is, and only what the model writes takes that line away.</summary>
public class ReadingLineTests : ChatTest
{
    private static ChatClient.ReadingUpdate Update(string json, bool reading) => ChatClient.ReadingUpdateOf(JsonDocument.Parse(json).RootElement, reading);
    private static readonly ChatClient.ReadingUpdate None = default;
    private static readonly ChatClient.ReadingUpdate Clear = new(null, true);

    [Fact]
    public void ALongReadShowsHowFarItIs()
    {
        // 218,000 tokens to read, 131,000 done in 161 s: 60%, about 1 min to go
        var text = ChatClient.ReadingText(220_000, 2_000, 133_000, 161_000);
        Assert.Contains("60%", text);
        Assert.Contains("1 min", text);
        Assert.Null(ChatClient.ReadingText(220_000, 215_000, 216_000, 1_000));   // a short read shows nothing
        Assert.Null(ChatClient.ReadingText(220_000, 0, 220_000, 260_000));   // done: the line goes away
        Assert.NotNull(ChatClient.ReadingText(20_000, 0, 0, 0));   // 0% at the start
    }

    /// <summary>An engine sends chunks with nothing in them while it reads; when each took the line away, the chat's last line changed
    /// every second or two.</summary>
    [Fact]
    public void AKeepaliveWhileReadingKeepsTheLine()
    {
        Assert.Contains("24%", Update("""{"choices":[{"index":0,"delta":{}}],"prompt_progress":{"total":202073,"cache":0,"processed":50000,"time_ms":34000}}""", false).Text);
        // a keepalive, the first chunk with the role, and a progress chunk's empty list of choices
        Assert.Equal(None, Update("""{"choices":[{"index":0,"delta":{}}]}""", true));
        Assert.Equal(None, Update("""{"choices":[{"index":0,"delta":{"role":"assistant","content":""}}]}""", true));
        Assert.Equal(None, Update("""{"choices":[{"index":0,"delta":{"role":"assistant","content":null}}]}""", true));
        Assert.Equal(None, Update("""{"choices":[]}""", true));
        // the first thinking, text or tool call ends it
        Assert.Equal(Clear, Update("""{"choices":[{"index":0,"delta":{"reasoning_content":"De"}}]}""", true));
        Assert.Equal(Clear, Update("""{"choices":[{"index":0,"delta":{"content":"Het"}}]}""", true));
        Assert.Equal(Clear, Update("""{"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"name":"web_search"}}]}}]}""", true));
        Assert.Equal(Clear, Update("""{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}""", true));
        // all read: the line goes; and nothing to take away when nothing was shown
        Assert.Equal(Clear, Update("""{"choices":[],"prompt_progress":{"total":202073,"cache":0,"processed":202073,"time_ms":136000}}""", true));
        Assert.Equal(None, Update("""{"choices":[{"index":0,"delta":{"content":"Het"}}]}""", false));
    }
}

/// <summary>Another folder chosen while a conversation goes on changes only its end: the start of the prompt keeps the folder it had, so the
/// engine does not read the whole conversation again (242,000 tokens, five minutes, on the Mac).</summary>
public class PromptStartTests : ChatTest
{
    public override void Dispose()
    {
        ChatClient.TodayForTests = null;
        ChatClient.runConversation.Value = null;
        base.Dispose();
    }

    [Fact]
    public void AnotherFolderGoesAtTheEndNotAtTheStart()
    {
        Settings.Shared.WorkspaceTools = true;
        Settings.Shared.LearnFromChats = false;
        string a = NewFolder("folder-a"), b = NewFolder("folder-b");
        var store = new ConversationStore();
        var id = store.Conversations[0].Id;
        store.Update(id, c => c.Messages.Add(new ChatMessage { Role = ChatRole.User, Text = "Maak een spel." }));
        var chat = new ChatClient(new FakeEngine().Client) { runStore = store };
        List<string> Prompt(string folder)
        {
            ChatClient.runConversation.Value = id;
            WorkspaceTools.Current = folder;
            chat.NoteChanges(id, store);
            return [.. chat.RequestMessages(store.Find(id)!.Messages).Select(m => m!["content"]!.GetValue<string>())];
        }
        void Next(string answer, string question) => store.Update(id, c => c.Messages.AddRange(
            [new ChatMessage { Role = ChatRole.Assistant, Text = answer }, new ChatMessage { Role = ChatRole.User, Text = question }]));
        var system = Prompt(a)[0];
        Assert.Contains(a, system);

        // a step later, in another folder
        Next("Klaar met stap 1.", "ga door");
        var later = Prompt(b);
        Assert.Equal(system, later[0]);   // the start stays as the engine read it
        Assert.StartsWith("ga door", later[^1]);
        Assert.Contains(b, later[^1]);

        // said once: the next round adds nothing
        Next("Ok.", "verder");
        Assert.Equal("verder", Prompt(b)[^1]);

        // and midnight goes the same way
        ChatClient.TodayForTests = () => "donderdag 1 januari 2099";
        Next("Ok.", "en nu");
        later = Prompt(b);
        Assert.Equal(system, later[0]);
        Assert.Contains("1 januari 2099", later[^1]);
    }

    /// <summary>A conversation keeps the notes it first saw, but a change in the user's own part must reach it (the Studio's agents work for
    /// hours in one conversation); a new lesson must not.</summary>
    [Fact]
    public void OnlyTheUsersPartCountsAsAChange()
    {
        var f = NewFolder("notes");
        var file = WorkspaceNotes.PathIn(f);
        File.WriteAllText(file, "# Notities\n\nBouw met build.ps1.\n");
        var before = WorkspaceNotes.ForPrompt(f)!;
        WorkspaceNotes.Add(["- VICE staat in C:\\Tools"], f);
        var lesson = WorkspaceNotes.ForPrompt(f)!;
        Assert.NotEqual(before, lesson);
        Assert.Equal(WorkspaceNotes.UserPart(before), WorkspaceNotes.UserPart(lesson));   // a lesson is no change of the user's
        File.WriteAllText(file, File.ReadAllText(file).Replace("Bouw met build.ps1.", "Bouw met build.ps1. Rond nu af."));
        Assert.NotEqual(WorkspaceNotes.UserPart(lesson), WorkspaceNotes.UserPart(WorkspaceNotes.ForPrompt(f)!));
    }
}

/// <summary>"Ga door zonder te pauzeren": no pause after 200 steps in the app; the chat page keeps it, and web questions keep 20.</summary>
public class StepLimitTests
{
    [Fact]
    public void TheOwnerCanLetTheModelWorkOn()
    {
        Assert.Equal(200, ChatClient.Rounds(longWork: true, noLimit: false, web: false));
        Assert.Equal(ChatClient.NoLimit, ChatClient.Rounds(longWork: true, noLimit: true, web: false));
        Assert.Equal(200, ChatClient.Rounds(longWork: true, noLimit: true, web: true));   // a colleague on the chat page keeps the pause
        Assert.Equal(20, ChatClient.Rounds(longWork: false, noLimit: true, web: false));
    }
}

/// <summary>A summary made after the conversation itself instead of from a transcript.</summary>
public class SummaryTests : ChatTest
{
    /// <summary>A summary that reached its token limit keeps its whole lines; one without a line break stays as it is.</summary>
    [Fact]
    public void ACutOffSummaryLosesItsUnfinishedLine()
    {
        Assert.Equal("## Stand\n- Het doolhof tekent goed.\n## Fouten",
            ChatClient.WithoutCutOffLine("## Stand\n- Het doolhof tekent goed.\n## Fouten\n- `redrawTile` rekende `ty*80` met 8 bits (loopt over 255 bij rij"));
        Assert.Equal("Een zin zonder einde", ChatClient.WithoutCutOffLine("Een zin zonder einde"));
    }

    /// <summary>Kept when it is one; a tool call, a tool call in the model's own words, a continuation of the conversation or nothing sends
    /// the app back to the transcript.</summary>
    [Fact]
    public void ASummaryAfterTheConversationIsKeptOnlyWhenItIsOne()
    {
        Assert.Equal("## Stand\n- Het doolhof werkt.", ChatClient.InPlaceSummary("## Stand\n- Het doolhof werkt.", 0, "stop"));
        Assert.Equal("## Stand\n- Klaar.\n## Fouten", ChatClient.InPlaceSummary("## Stand\n- Klaar.\n## Fouten\n- Half", 0, "length"));
        Assert.Null(ChatClient.InPlaceSummary("", 1, "tool_calls"));
        Assert.Null(ChatClient.InPlaceSummary("Ik draai de test.\n<tool_call>{\"name\":\"run_command\"}", 0, "stop"));
        Assert.Null(ChatClient.InPlaceSummary(L("Resultaat:") + " Wrote 243 bytes", 0, "stop"));
        Assert.Null(ChatClient.InPlaceSummary("  \n", 0, "stop"));
    }
}
