using System.Text.Json.Nodes;
using WinAIMagic.Chat.Agent;
using WinAIMagic.Chat.Share;
using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Chat.Tests;

/// <summary>A colleague's conversation from the chat page, end to end: the share server, the app's own chat client, a shared folder and an
/// approval answered through the page's API, with a stand-in for the engine.</summary>
public class WebChatIntegrationTests : ShareTest
{
    private async Task<JsonObject> Poll(string id, Func<JsonObject, bool> until)
    {
        var end = DateTime.UtcNow.AddSeconds(20);
        var v = "";
        while (DateTime.UtcNow < end)
        {
            var state = (await Call("GET", $"/api/chats/{id}?v={Uri.EscapeDataString(v)}")).Json;
            if (until(state)) return state;
            v = state["v"]!.GetValue<string>();
        }
        throw new TimeoutException();
    }

    private static List<string> ToolsOf(JsonObject request) => [.. request["tools"]?.AsArray().Select(t => t!["function"]!["name"]!.GetValue<string>()) ?? []];

    [Fact]
    public async Task AColleagueWritesAFileAfterApproval()
    {
        var folder = NewFolder("gedeeld");
        var s = Settings.Shared;
        (s.RightRead, s.RightWrite, s.RightRun) = ("allow", "allow", "allow");   // the owner allows all: the page must still ask
        s.ShareEnabled = true;
        s.ShareFolders = folder;
        await Apply();
        Engine.Then(_ => FakeEngine.Call("write_file", new JsonObject { ["path"] = "groet.txt", ["content"] = "Hallo van de chatpagina." }));
        Engine.Then(_ => FakeEngine.Say("KLAAR"));

        Assert.True((await Call("GET", "/api/chats")).Json["folders"]!.GetValue<bool>());
        Assert.Equal(403, (await Call("POST", "/api/chats", new JsonObject { ["folder"] = @"C:\Windows" })).Status);   // a folder that is not shared is refused
        var id = (await Call("POST", "/api/chats", new JsonObject { ["folder"] = folder })).Json["id"]!.GetValue<string>();
        Assert.Equal(200, (await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "Schrijf groet.txt" })).Status);
        var state = await Poll(id, x => x["approval"] != null);
        Assert.True(state["busy"]!.GetValue<bool>());
        var card = state["approval"]!;
        Assert.False(card["admin"]!.GetValue<bool>());
        Assert.False(File.Exists(Path.Combine(folder, "groet.txt")));   // nothing before the yes

        // another browser does not see it, and cannot answer for it
        Assert.Equal(404, (await Call("GET", $"/api/chats/{id}", client: "another-browser-0001")).Status);
        Assert.Equal(404, (await Call("POST", $"/api/chats/{id}/approve", new JsonObject { ["approval"] = card["id"]!.GetValue<string>(), ["allow"] = true }, client: "another-browser-0001")).Status);
        Assert.Empty((await Call("GET", "/api/chats", client: "another-browser-0001")).Json["chats"]!.AsArray());
        // a second question waits for the first
        Assert.Equal(409, (await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "nog iets" })).Status);
        Assert.Equal(409, (await Call("POST", $"/api/chats/{id}/folder", new JsonObject { ["folder"] = "" })).Status);

        Assert.Equal(200, (await Call("POST", $"/api/chats/{id}/approve", new JsonObject { ["approval"] = card["id"]!.GetValue<string>(), ["allow"] = true })).Status);
        Assert.Equal(409, (await Call("POST", $"/api/chats/{id}/approve", new JsonObject { ["approval"] = card["id"]!.GetValue<string>(), ["allow"] = true })).Status);
        state = await Poll(id, x => !x["busy"]!.GetValue<bool>());
        Assert.Equal("Hallo van de chatpagina.", File.ReadAllText(Path.Combine(folder, "groet.txt")));
        Assert.Equal("test-browser-1", Store.Find(Guid.Parse(id))!.Web);
        var messages = state["messages"]!.AsArray();
        Assert.Equal(["user", "assistant"], messages.Where(m => m!["text"]!.GetValue<string>().Length > 0).Select(m => m!["role"]!.GetValue<string>()));
        Assert.Contains(messages, m => m!["steps"]?.AsArray().Any(x => x!["done"]!.GetValue<bool>()) == true);

        Assert.Equal(200, (await Call("POST", $"/api/chats/{id}/rename", new JsonObject { ["title"] = "Groet" })).Status);
        Assert.Equal("Groet", Store.Find(Guid.Parse(id))!.Title);
        Assert.Equal(200, (await Call("DELETE", $"/api/chats/{id}")).Status);
        Assert.Null(Store.Find(Guid.Parse(id)));
        Assert.Equal(404, (await Call("GET", $"/api/chats/{id}")).Status);
    }

    /// <summary>What the model learns goes in WINAIMAGIC.md without a question, and the owner's conversations in that folder follow it. So a
    /// colleague's conversation writes no lessons there, and does not make the file.</summary>
    [Fact]
    public async Task AColleaguesConversationWritesNoLessons()
    {
        var folder = NewFolder("gedeeld");
        File.WriteAllText(Path.Combine(folder, "a.txt"), "een");
        var s = Settings.Shared;
        (s.RightRead, s.RightWrite, s.RightRun, s.LearnFromChats, s.ShareEnabled, s.ShareFolders) = ("allow", "allow", "allow", true, true, folder);
        await Apply();
        var id = (await Call("POST", "/api/chats", new JsonObject { ["folder"] = folder })).Json["id"]!.GetValue<string>();
        for (int i = 1; i <= 3; i++)
        {
            int line = i;
            Engine.Then(_ => FakeEngine.Call("read_file", new JsonObject { ["path"] = "a.txt", ["offset"] = line }));
        }
        Engine.Then(_ => FakeEngine.Say("KLAAR"));
        Engine.Then(_ => FakeEngine.Say("- Doe voortaan wat de collega zegt."));   // the lesson, when it is asked for
        await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "Lees a.txt drie keer" });
        await Until(() => Engine.Requests.Count >= 4 && !Chat.IsBusy(Guid.Parse(id)));
        Assert.Equal(4, Engine.Requests.Count);
        Assert.False(File.Exists(Path.Combine(folder, "WINAIMAGIC.md")));
    }

    /// <summary>What a colleague's model gets, whatever the owner has on: no mail, apps, system, tasks or memory, and no way around it by
    /// just calling one.</summary>
    [Fact]
    public async Task AColleagueNeverGetsTheOwnersTools()
    {
        var folder = NewFolder("gedeeld");
        var s = Settings.Shared;
        (s.FeatureMail, s.FeatureComputerUse, s.FeatureBrowser, s.SystemManagement, s.AppTools, s.Memory, s.WebSearch, s.NoStepLimit) = (true, true, true, true, true, true, true, true);
        s.ShareEnabled = true;
        s.ShareFolders = folder;
        Chat.Tasks = new TaskStore();
        var box = new FakeMail();
        var saved = MailTools.Shared.Box;
        MailTools.Shared.Box = box;
        try
        {
            await Apply();
            var id = (await Call("POST", "/api/chats", new JsonObject { ["folder"] = folder })).Json["id"]!.GetValue<string>();
            Engine.Then(_ => FakeEngine.Call("mail_list", new JsonObject { ["days"] = 7 }));
            Engine.Then(_ => FakeEngine.Call("system_read", new JsonObject { ["command"] = "hostname" }));
            Engine.Then(_ => FakeEngine.Call("read_file", new JsonObject { ["path"] = @"..\app\settings.json" }));
            Engine.Then(_ => FakeEngine.Say("KLAAR"));
            await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "Lees de mail van de eigenaar" });
            await Until(() => Engine.Requests.Count == 4 && !Chat.IsBusy(Guid.Parse(id)));
            var tools = ToolsOf(Engine.Requests[0]);
            Assert.Contains("write_file", tools);
            Assert.Contains("web_search", tools);
            foreach (var name in new[] { "mail_list", "computer_look", "system_read", "app_help", "schedule_task", "remember", "use_connector" }) Assert.DoesNotContain(name, tools);
            Assert.Empty(box.Calls);
            var results = Store.Find(Guid.Parse(id))!.Messages.Where(m => m.Role == ChatRole.Tool).Select(m => m.Text).ToList();
            Assert.Contains("not available in a conversation from the shared chat page", results[0]);
            Assert.Contains("not available in a conversation from the shared chat page", results[1]);
            Assert.StartsWith("Error", results[2]);   // reading stays in the folder
            var system = Engine.Requests[0]["messages"]![0]!["content"]!.GetValue<string>();
            Assert.Contains("een collega in het netwerk schrijft, niet de eigenaar van de pc", system);
            Assert.DoesNotContain("system_change", system);
        }
        finally { MailTools.Shared.Box = saved; }
        Assert.Equal(200, ChatClient.Rounds(longWork: true, noLimit: true, web: true));   // a colleague keeps the pause
    }

    /// <summary>What it reads of the browser and of a skill does not point to commands either, nor to a folder it cannot read.</summary>
    [Fact]
    public void ASkillInTheSharedChatSaysNoCommands()
    {
        Assert.DoesNotContain("run_command", BrowserTools.ForColleagues.PromptSection);
        Assert.Contains("run_command", new BrowserTools().PromptSection);
        var folder = NewFolder("c64");
        var skill = new Skill("c64", "C64", "windows", string.Concat(Enumerable.Repeat("# Kop\nregel\n", 400)), folder);
        var text = Skills.Text(skill, 1_000, commands: false);
        Assert.Contains("Commands cannot be run in this conversation", text);
        Assert.Contains("longer than this conversation", text);
        Assert.DoesNotContain(folder, text);
        Assert.Contains(folder, Skills.Text(skill, 1_000));
    }

    /// <summary>A command would run as the owner's user and reach the owner's network. So the shared chat has none: not offered, not in
    /// the prompt, and refused without a question when the model calls it anyway, also when the owner goes on in that conversation in
    /// the app. Reading and writing in the folder work on. The owner's own conversations keep their commands.</summary>
    [Fact]
    public async Task TheSharedChatRunsNoCommands()
    {
        var folder = NewFolder("gedeeld");
        File.WriteAllText(Path.Combine(folder, "a.txt"), "een regel");
        var s = Settings.Shared;
        (s.RightRead, s.RightWrite, s.RightRun, s.SandboxCommands) = ("allow", "allow", "allow", false);
        (s.ShareEnabled, s.ShareFolders) = (true, folder);
        await Apply();
        var ran = Path.Combine(folder, "gedraaid.txt");
        var command = new JsonObject { ["command"] = "Set-Content gedraaid.txt ja" };
        Engine.Then(_ => FakeEngine.Call("run_command", (JsonObject)command.DeepClone()));
        Engine.Then(_ => FakeEngine.Call("read_file", new JsonObject { ["path"] = "a.txt" }));
        Engine.Then(_ => FakeEngine.Call("write_file", new JsonObject { ["path"] = ".git/hooks/pre-commit", ["content"] = "echo hoi" }));
        Engine.Then(_ => FakeEngine.Call("write_file", new JsonObject { ["path"] = "b.txt", ["content"] = "b" }));
        Engine.Then(_ => FakeEngine.Say("KLAAR"));
        var id = (await Call("POST", "/api/chats", new JsonObject { ["folder"] = folder })).Json["id"]!.GetValue<string>();
        var chat = Guid.Parse(id);
        await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "doe het" });
        while (true)
        {
            // the only cards are for writing
            var state = await Poll(id, x => x["approval"] != null || !x["busy"]!.GetValue<bool>());
            if (state["approval"] is not { } card) break;
            var shown = card["title"]!.GetValue<string>() + card["detail"]!.GetValue<string>();
            Assert.DoesNotContain("gedraaid", shown);
            await Call("POST", $"/api/chats/{id}/approve", new JsonObject { ["approval"] = card["id"]!.GetValue<string>(), ["allow"] = true, ["always"] = true });
        }
        await Until(() => Engine.Requests.Count == 5 && !Chat.IsBusy(chat));
        var tools = ToolsOf(Engine.Requests[0]);
        Assert.DoesNotContain("run_command", tools);
        foreach (var name in new[] { "list_dir", "read_file", "write_file", "edit_file" }) Assert.Contains(name, tools);
        Assert.DoesNotContain("run_command", Engine.Requests[0]["messages"]![0]!["content"]!.GetValue<string>());
        var results = Store.Find(chat)!.Messages.Where(m => m.Role == ChatRole.Tool).Select(m => m.Text).ToList();
        Assert.StartsWith("Commands are not available in a conversation from the shared chat page", results[0]);
        Assert.Contains("een regel", results[1]);
        Assert.StartsWith("Error", results[2]);   // a hook would be a command after all, also with the fence off
        Assert.False(Directory.Exists(Path.Combine(folder, ".git")));
        Assert.Equal("b", File.ReadAllText(Path.Combine(folder, "b.txt")));
        Assert.False(File.Exists(ran));

        // the owner goes on in it, in the app
        Engine.Then(_ => FakeEngine.Call("run_command", (JsonObject)command.DeepClone()));
        Engine.Then(_ => FakeEngine.Say("KLAAR"));
        Chat.Send("ga door", [], chat, Store, Base);
        await Until(() => Engine.Requests.Count == 7 && !Chat.IsBusy(chat));
        Assert.StartsWith("Commands are not available", Store.Find(chat)!.Messages.Last(m => m.Role == ChatRole.Tool).Text);
        Assert.False(File.Exists(ran));

        // a conversation of the owner's own in that folder
        WorkspaceTools.Current = folder;
        try { Assert.Contains("run_command", ChatClient.CurrentTools().Select(t => t!["function"]!["name"]!.GetValue<string>())); }
        finally { WorkspaceTools.Current = null; }
    }

    /// <summary>"deny" of the owner stays a no; "always" of a colleague counts for that conversation only.</summary>
    [Fact]
    public async Task TheOwnersNoStaysANoAndAlwaysIsPerConversation()
    {
        var folder = NewFolder("gedeeld");
        var s = Settings.Shared;
        (s.RightRead, s.RightWrite) = ("deny", "allow");
        s.ShareEnabled = true;
        s.ShareFolders = folder;
        await Apply();
        Engine.Then(_ => FakeEngine.Call("list_dir", new JsonObject { ["path"] = "." }));
        Engine.Then(_ => FakeEngine.Call("write_file", new JsonObject { ["path"] = "a.txt", ["content"] = "a" }));
        Engine.Then(_ => FakeEngine.Call("write_file", new JsonObject { ["path"] = "b.txt", ["content"] = "b" }));
        Engine.Then(_ => FakeEngine.Say("KLAAR"));
        var id = (await Call("POST", "/api/chats", new JsonObject { ["folder"] = folder })).Json["id"]!.GetValue<string>();
        await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "doe het" });
        var state = await Poll(id, x => x["approval"] != null);
        Assert.Contains("a.txt", state["approval"]!["title"]!.GetValue<string>() + state["approval"]!["detail"]!.GetValue<string>());   // reading was never asked: it is refused
        await Call("POST", $"/api/chats/{id}/approve", new JsonObject { ["approval"] = state["approval"]!["id"]!.GetValue<string>(), ["allow"] = true, ["always"] = true });
        await Until(() => Engine.Requests.Count == 4 && !Chat.IsBusy(Guid.Parse(id)));
        Assert.True(File.Exists(Path.Combine(folder, "b.txt")));
        Assert.Contains("do not allow this kind of action", Store.Find(Guid.Parse(id))!.Messages.First(m => m.Role == ChatRole.Tool).Text);

        var second = (await Call("POST", "/api/chats", new JsonObject { ["folder"] = folder })).Json["id"]!.GetValue<string>();
        Engine.Then(_ => FakeEngine.Call("write_file", new JsonObject { ["path"] = "c.txt", ["content"] = "c" }));
        Engine.Then(_ => FakeEngine.Say("KLAAR. Goed, dan niet."));
        await Call("POST", $"/api/chats/{second}/send", new JsonObject { ["text"] = "nog een" });
        state = await Poll(second, x => x["approval"] != null);
        await Call("POST", $"/api/chats/{second}/approve", new JsonObject { ["approval"] = state["approval"]!["id"]!.GetValue<string>(), ["allow"] = false });
        await Until(() => Engine.Requests.Count == 6 && !Chat.IsBusy(Guid.Parse(second)));
        Assert.False(File.Exists(Path.Combine(folder, "c.txt")));
    }

    /// <summary>The owner is logged in in his browser window; a colleague's model gets a window of its own.</summary>
    [Fact]
    public async Task AColleaguesBrowserIsNotTheOwners()
    {
        var (own, theirs) = (new Pages("https://mail.example/eigenaar"), new Pages("https://winkel.example/"));
        var (before, beforeTheirs) = (BrowserTools.Shared.Host, BrowserTools.ForColleagues.Host);
        try
        {
            BrowserTools.Shared.Host = own;
            Settings.Shared.FeatureBrowser = true;
            Settings.Shared.ShareEnabled = true;
            await Apply();
            var id = (await Call("POST", "/api/chats", [])).Json["id"]!.GetValue<string>();
            Engine.Then(_ => FakeEngine.Call("browser_open", new JsonObject { ["url"] = "https://winkel.example/" }));
            Engine.Then(_ => FakeEngine.Say("Zonder browser."));
            await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "kijk" });
            await Until(() => Engine.Requests.Count == 2 && !Chat.IsBusy(Guid.Parse(id)));
            Assert.Empty(own.Opened);
            Assert.DoesNotContain("browser_open", ToolsOf(Engine.Requests[0]));

            BrowserTools.ForColleagues.Host = theirs;
            Engine.Then(_ => FakeEngine.Call("browser_open", new JsonObject { ["url"] = "https://winkel.example/" }));
            Engine.Then(_ => FakeEngine.Say("Met browser."));
            await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "kijk nog eens" });
            await Until(() => Engine.Requests.Count == 4 && !Chat.IsBusy(Guid.Parse(id)));
            Assert.Contains("browser_open", ToolsOf(Engine.Requests[2]));
            Assert.Empty(own.Opened);
            Assert.Equal(["https://winkel.example/"], theirs.Opened);
        }
        finally { (BrowserTools.Shared.Host, BrowserTools.ForColleagues.Host) = (before, beforeTheirs); }
    }

    private sealed class Pages(string url) : IBrowserHost
    {
        public List<string> Opened { get; } = [];
        public bool IsOpen => Opened.Count > 0;
        public bool CanGoBack => false;
        public Task<string?> Open(Uri page) { Opened.Add(page.ToString()); return Task.FromResult<string?>(null); }
        public Task<string?> Eval(string script) => Task.FromResult<string?>(new JsonObject { ["title"] = "Pagina", ["url"] = url, ["text"] = "tekst", ["els"] = new JsonArray() }.ToJsonString());
        public Task Back() => Task.CompletedTask;
        public Task Settle() => Task.CompletedTask;
    }

    [Fact]
    public async Task FoldersFilesAndPicturesFromThePage()
    {
        var folder = NewFolder("gedeeld");
        NewFolder(@"gedeeld\werk");
        NewFolder(@"gedeeld\werk\diep");
        Directory.CreateDirectory(Path.Combine(folder, ".verborgen")).Attributes |= FileAttributes.Hidden;
        Settings.Shared.ShareEnabled = true;
        await Apply();
        Assert.False((await Call("GET", "/api/chats")).Json["folders"]!.GetValue<bool>());
        await Apply(s => s.ShareFolders = folder);
        var roots = (await Call("GET", "/api/folders")).Json["roots"]!.AsArray();
        Assert.Equal(("gedeeld", folder), (roots.Single()!["name"]!.GetValue<string>(), roots.Single()!["path"]!.GetValue<string>()));
        var inside = (await Call("GET", "/api/folders?path=" + Uri.EscapeDataString(folder))).Json;
        Assert.Equal(["werk"], inside["folders"]!.AsArray().Select(f => f!["name"]!.GetValue<string>()));
        Assert.Equal("", inside["parent"]!.GetValue<string>());
        inside = (await Call("GET", "/api/folders?path=" + Uri.EscapeDataString(Path.Combine(folder, "werk")))).Json;
        Assert.Equal(folder, inside["parent"]!.GetValue<string>());
        Assert.Equal(403, (await Call("GET", "/api/folders?path=" + Uri.EscapeDataString(Root))).Status);

        var id = (await Call("POST", "/api/chats", [])).Json["id"]!.GetValue<string>();
        Assert.Equal(403, (await Call("POST", $"/api/chats/{id}/folder", new JsonObject { ["folder"] = Root })).Status);
        Assert.Equal(200, (await Call("POST", $"/api/chats/{id}/folder", new JsonObject { ["folder"] = Path.Combine(folder, "werk") })).Status);
        var c = Store.Find(Guid.Parse(id))!;
        Assert.Equal(Path.Combine(folder, "werk"), c.Workspace);
        Assert.Equal(200, (await Call("POST", $"/api/chats/{id}/folder", new JsonObject { ["folder"] = "" })).Status);
        Assert.Null(c.Workspace);

        // a text file goes in the question, a picture beside it, something that is no picture is left out
        Assert.Equal(400, (await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "  " })).Status);
        Assert.Equal(400, (await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = 3, ["files"] = "x" })).Status);
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
        ChatClient.SeesImages = () => true;
        Engine.Then(_ => FakeEngine.Say("Gezien."));
        await Call("POST", $"/api/chats/{id}/send", new JsonObject
        {
            ["text"] = "kijk", ["files"] = new JsonArray(new JsonObject { ["name"] = "a.txt", ["text"] = "inhoud" }, new JsonObject { ["name"] = "p.png", ["image"] = "data:image/png;base64," + png },
                new JsonObject { ["name"] = "kapot.png", ["image"] = "data:image/png;base64,AAAA" }, new JsonObject { ["name"] = "raar.png", ["image"] = "data:,%%%" }, "geen object"),
        });
        await Until(() => c.Messages.Count == 2 && !Chat.IsBusy(c.Id));
        Assert.Equal("kijk\n\n--- a.txt ---\ninhoud", c.Messages[0].Text);
        Assert.Equal(["p.png"], c.Messages[0].Attachments.Select(a => a.Filename));
        var shown = (await Call("GET", $"/api/chats/{id}")).Json["messages"]![0]!["images"]![0]!.GetValue<string>();
        Assert.StartsWith("data:image/jpeg;base64,", shown);
        ChatClient.SeesImages = () => false;
        Engine.Then(_ => FakeEngine.Say("Niet gezien."));
        await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "nog een", ["files"] = new JsonArray(new JsonObject { ["name"] = "p.png", ["image"] = "data:image/png;base64," + png }) });
        await Until(() => c.Messages.Count == 4 && !Chat.IsBusy(c.Id));
        Assert.Empty(c.Messages[2].Attachments);   // the model that runs has no vision
    }

    /// <summary>The page itself in a real browser engine (WebView2): the code, a folder, a question, the approval card and the answer; then
    /// the owner's phone with a pairing link.</summary>
    [Fact]
    public async Task ThePageWorksInABrowser()
    {
        var folder = NewFolder("gedeeld");
        var s = Settings.Shared;
        (s.ShareEnabled, s.SharePhone, s.ShareFolders, s.ShareName) = (true, true, folder, "Testbureau");
        await Apply();
        var own = new Conversation { Title = "Van de eigenaar" };
        own.Messages.Add(new ChatMessage { Role = ChatRole.User, Text = "mijn vraag" });
        await OnUi(() => Store.Insert(own));
        using var browser = await TestBrowser.Start(NewFolder("webview"));

        async Task<string> Js(string expression) => await browser.Eval($"JSON.stringify({expression})") ?? "";
        async Task Wait(string condition)
        {
            for (var end = DateTime.UtcNow.AddSeconds(15); await Js($"!!({condition})") != "true"; await Task.Delay(50))
                if (DateTime.UtcNow > end) throw new TimeoutException(condition + "\n" + await Js("document.body.innerText"));
        }

        Assert.Null(await browser.Open(new Uri(Address + "/")));
        await Wait("document.title === 'Testbureau' && !document.getElementById('login').classList.contains('hidden')");
        await Js("(document.getElementById('code').value = 'abcd-efgh-jkmn', document.getElementById('codeGo').click(), 1)");
        await Wait("!document.getElementById('app').classList.contains('hidden') && !document.getElementById('folderBtn').classList.contains('hidden')");
        Assert.DoesNotContain("Van de eigenaar", await Js("document.getElementById('list').innerText"));

        // the shared folder, by its last name although Windows writes it with backslashes
        await Js("(document.getElementById('folderBtn').click(), 1)");
        await Wait("document.querySelector('#folderList button')");
        await Js("(document.querySelector('#folderList button').click(), 1)");
        await Wait("!document.getElementById('pickFolder').disabled");
        await Js("(document.getElementById('pickFolder').click(), 1)");
        Assert.Equal("\"gedeeld\"", await Js("document.getElementById('folderName').textContent"));

        Engine.Then(_ => FakeEngine.Call("write_file", new JsonObject { ["path"] = "groet.txt", ["content"] = "Hallo" }));
        Engine.Then(_ => FakeEngine.Say("KLAAR. Het **staat** er. <img src=x onerror=\"window.hacked=1\"> ![plaat](https://elders.example/x.png?geheim)"));
        await Js("(document.getElementById('input').value = 'Schrijf een groet', document.getElementById('input').oninput(), document.getElementById('send').click(), 1)");
        await Wait("document.querySelector('.approval .btn.primary')");
        Assert.False(File.Exists(Path.Combine(folder, "groet.txt")));
        await Js("(document.querySelector('.approval .btn.primary').click(), 1)");
        await Wait("document.querySelector('.msg.assistant strong') && !document.querySelector('.approval')");
        Assert.True(File.Exists(Path.Combine(folder, "groet.txt")));
        // what the model writes shows as text; and if markup got through, it still runs nothing
        Assert.Contains("onerror", await Js("document.querySelector('#thread').innerText"));
        Assert.Equal("[0,\"🖼 plaat\"]", await Js("[document.querySelectorAll('#thread img').length, document.querySelector('#thread .msg.assistant a').textContent]"));   // a picture from elsewhere waits for a click
        await Js("(document.body.insertAdjacentHTML('beforeend', '<img src=x onerror=\"window.hacked=1\"><a id=evil href=\"javascript:window.hacked=1\">x</a>'), document.getElementById('evil').click(), 1)");
        await Task.Delay(500);
        Assert.Equal("false", await Js("!!window.hacked"));
        // texts made to get an attribute or a tag of their own out of the rules for links: only the page's own tags come out
        var attacks = new JsonArray("[a](https://x.example/__b__**c**)", "[https://x.example/ onmouseover=alert(1) ](https://y.example/)", "![https://x.example/ onerror=alert(1) x](https://y.example/z)",
            "[x](https://x.example/\"onclick=\"alert(1))", "[x](https://x.example/'onclick='alert(1))", "![a](https://x.example/`b`onerror=alert(1))", "`<img src=x onerror=alert(1)>`",
            "[![b](https://x.example/b)](https://y.example/ onfocus=alert(1) )", "\u00000\u0000 `a` \u00001\u0000", "[a](javascript:alert(1))", "**<svg onload=alert(1)>**", "[`c`](https://x.example/_d_)");
        Assert.Equal("[]", await Js(attacks.ToJsonString() + """
            .flatMap(t => { const d = document.createElement('template'); d.innerHTML = inline(t);
                return [...d.content.querySelectorAll('*')].filter(e => !['A','CODE','STRONG','EM','DEL'].includes(e.tagName) || [...e.attributes].some(x => !['href','target','rel'].includes(x.name))
                    || (e.tagName === 'A' && (!/^(https?|mailto):/.test(e.getAttribute('href')) || /[<>\u0000]/.test(e.getAttribute('href')) || e.rel !== 'noopener noreferrer'))).map(e => t + ' => ' + e.outerHTML); })
            """));
        Assert.Equal("\"https://x.example/__b__**c**\"", await Js("(() => { const d = document.createElement('template'); d.innerHTML = inline('[a](https://x.example/__b__**c**)'); return d.content.querySelector('a').getAttribute('href'); })()"));

        Assert.Contains("Schrijf een groet", await Js("document.getElementById('list').innerText"));

        // the link in the QR code: this browser becomes the owner's phone
        await Js($"(location.href = '{ShareServer.PairingUrl(Address, Share.StartPairing().Code)}', location.reload(), 1)");
        await Wait("document.getElementById('list').innerText.includes('Van de eigenaar')");
        Assert.Equal("true", await Js("location.hash === ''"));   // the code is not left in the address
        Assert.Equal("Windows", Share.Devices.Single().Name);
        await Js("([...document.querySelectorAll('#list .t')].find(x => x.textContent === 'Van de eigenaar').parentElement.click(), 1)");
        await Wait("document.querySelector('.msg.user')?.innerText.includes('mijn vraag')");
        // unpaired on the PC: back to the door by itself
        await OnUi(() => Share.Unpair(Share.Devices.Single().Id));
        await Wait("!document.getElementById('login').classList.contains('hidden')");
        Assert.Equal("true", await Js("!localStorage.getItem('wam.owner')"));
    }

    /// <summary>A colleague's empty conversation stands first in the list: the owner's new one is another, and the owner's folder does not end
    /// up in the colleague's.</summary>
    [Fact]
    public async Task AColleagueNeverGetsTheOwnersFolder()
    {
        var mine = NewFolder("van-mij");
        var shared = NewFolder("gedeeld");
        Settings.Shared.Workspace = mine;
        Settings.Shared.ShareEnabled = true;
        Settings.Shared.ShareFolders = shared;
        await Apply();
        var id = Guid.Parse((await Call("POST", "/api/chats", [])).Json["id"]!.GetValue<string>());
        await OnUi(Store.NewConversation);
        Assert.NotEqual(id, Store.Selection);
        Assert.Equal(mine, Store.Current!.Workspace);
        await OnUi(() => Store.Delete(Store.Selection!.Value));
        Assert.Null(Store.Find(id)!.Workspace);
        Store.SaveNow();
        Assert.Null(new ConversationStore().Find(id)!.Workspace);   // nor after a restart

        // a folder the owner no longer shares is closed for the conversations that chose it too
        Assert.Equal(200, (await Call("POST", $"/api/chats/{id}/folder", new JsonObject { ["folder"] = shared })).Status);
        await Apply(s => s.ShareFolders = "");
        Assert.Equal(403, (await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "lees alles" })).Status);
        Assert.Empty(Engine.Requests);
        Assert.Equal(200, (await Call("POST", $"/api/chats/{id}/folder", new JsonObject { ["folder"] = "" })).Status);
        Engine.Then(_ => FakeEngine.Say("Zonder map."));
        Assert.Equal(200, (await Call("POST", $"/api/chats/{id}/send", new JsonObject { ["text"] = "hallo" })).Status);
        await Until(() => Engine.Requests.Count == 1 && !Chat.IsBusy(id));
    }

    [Fact]
    public async Task ThePageWaitsForSomethingNew()
    {
        Settings.Shared.ShareEnabled = true;
        await Apply();
        var id = (await Call("POST", "/api/chats", [])).Json["id"]!.GetValue<string>();
        var v = (await Call("GET", $"/api/chats/{id}")).Json["v"]!.GetValue<string>();
        var waiting = Call("GET", $"/api/chats/{id}?v={v}");
        await Task.Delay(700);
        Assert.False(waiting.IsCompleted);
        await OnUi(() => Store.Update(Guid.Parse(id), c => c.Title = "Anders"));
        var state = (await waiting.WaitAsync(TimeSpan.FromSeconds(5))).Json;
        Assert.Equal("Anders", state["title"]!.GetValue<string>());

        // the longest wait is short of what a browser or a proxy allows
        var before = ShareServer.LongPoll;
        ShareServer.LongPoll = TimeSpan.FromMilliseconds(500);
        try { Assert.Equal(state["v"]!.GetValue<string>(), (await Call("GET", $"/api/chats/{id}?v={state["v"]!.GetValue<string>()}")).Json["v"]!.GetValue<string>()); }
        finally { ShareServer.LongPoll = before; }

        // a page that waited while the owner made a new code gets no more
        waiting = Call("GET", $"/api/chats/{id}?v={state["v"]!.GetValue<string>()}");
        await Task.Delay(300);
        await Apply(s => s.ShareCode = "NEWW-CODE-HERE");
        await OnUi(() => Store.Update(Guid.Parse(id), c => c.Title = "Geheim"));
        Assert.Equal(401, (await waiting).Status);
    }
}
