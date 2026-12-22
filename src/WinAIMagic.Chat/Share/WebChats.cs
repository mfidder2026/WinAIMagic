using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat.Share;

/// <summary>The chat page's conversations are real WinAIMagic conversations (marked Web, a globe in the sidebar): the app's own chat
/// client runs them, with the web, the browser and a folder the owner allows (Instellingen → Delen), and asks every change on an
/// approval card in the page. Each browser sees only its own conversations. The owner's own phone sees the owner's conversations
/// instead, as in the sidebar, with every tool.</summary>
public sealed partial class ShareServer
{
    /// <summary>What a request gets back.</summary>
    private readonly record struct Reply(int Status, JsonObject Body)
    {
        public static Reply Ok => new(200, new JsonObject { ["ok"] = true });
        public static Reply Error(int status, string message) => new(status, new JsonObject { ["error"] = new JsonObject { ["message"] = message } });
    }

    /// <summary>Questions that wait for the model to load, per conversation: the page shows it as busy, and a stop ends the wait. On the
    /// owner's thread.</summary>
    private readonly Dictionary<Guid, List<ChatClient.QueuedMessage>> starting = [];

    private bool IsBusy(Guid id) => chat.IsBusy(id) || starting.ContainsKey(id);

    // MARK: - folders

    /// <summary>The folders the owner shares; a web conversation works in one of them or in a folder inside one.</summary>
    internal static IReadOnlyList<string> SharedFolders(string setting)
    {
        var o = new List<string>();
        foreach (var line in setting.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (FullPath(line) is { } path && !o.Contains(path, StringComparer.OrdinalIgnoreCase)) o.Add(path);
        return o;
    }

    private static string? FullPath(string path)
    {
        var p = path.Replace('/', '\\');
        // \\?\ and \\.\ pass by every rule of the file system; C:folder leans on the current folder
        if (p.Contains('\0') || p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\\.\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(p)) return null;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)); }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { return null; }
    }

    /// <summary>The folder when it lies in one of these, by its name and by where it really is (a link inside a shared folder leads
    /// nowhere else); null when not. The name comes first: only looking at \\server\share already sends this user's credentials
    /// there.</summary>
    internal static string? AllowedFolder(string path, IReadOnlyList<string> roots)
    {
        if (FullPath(path) is not { } full || !roots.Any(r => WorkspaceTools.IsInside(full, r)) || !Directory.Exists(full)) return null;
        return WorkspaceTools.FinalOfExisting(full) is { } real && roots.Any(r => WorkspaceTools.FinalOfExisting(r) is { } root && WorkspaceTools.IsInside(real, root)) ? full : null;
    }

    /// <summary>The shared folders, or the folders inside one of them.</summary>
    private static Reply Folders(string? path, IReadOnlyList<string> roots)
    {
        static JsonNode Item(string path) => new JsonObject { ["name"] = Path.GetFileName(path) is { Length: > 0 } n ? n : path, ["path"] = path };
        if (string.IsNullOrEmpty(path)) return new Reply(200, new JsonObject { ["roots"] = new JsonArray([.. roots.Select(Item)]) });
        if (AllowedFolder(path, roots) is not { } dir) return Reply.Error(403, L("Deze map is niet gedeeld."));
        List<string> inside = [];
        try
        {
            inside = [.. Directory.EnumerateDirectories(dir, "*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System })
                .Order(StringComparer.CurrentCultureIgnoreCase).Take(500)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        bool isRoot = roots.Contains(dir, StringComparer.OrdinalIgnoreCase);
        return new Reply(200, new JsonObject
        {
            ["path"] = dir, ["name"] = Path.GetFileName(dir) is { Length: > 0 } name ? name : dir,
            ["folders"] = new JsonArray([.. inside.Select(Item)]), ["parent"] = isRoot ? "" : Path.GetDirectoryName(dir) ?? "",
        });
    }

    // MARK: - requests

    private static bool IsWebApi(string path) => path is "/api/folders" or "/api/chats" || path.StartsWith("/api/chats/", StringComparison.Ordinal);

    /// <summary>`still`: the sender may still be answered, asked again after a long wait.</summary>
    private async Task WebApiAsync(ShareConnection c, IReadOnlyList<string> roots, bool owner, Func<bool> still)
    {
        var r = c.Request;
        var client = r.Header("x-client") ?? "";
        if (client.Length is < 8 or > 64 || !client.All(x => char.IsAsciiLetterOrDigit(x) || x == '-')) { await c.ErrorAsync(400, L("X-Client ontbreekt.")).ConfigureAwait(false); return; }
        var query = r.Query;
        Task Answer(Reply reply) => c.JsonAsync(reply.Status, reply.Body);

        if (r.Path == "/api/folders") { await Answer(Folders(query.GetValueOrDefault("path"), roots)).ConfigureAwait(false); return; }

        // the owner's conversations as the sidebar shows them (not a colleague's, not a Studio agent's); a colleague's own
        bool Listed(Conversation x) => owner ? x.Web == null && x.Hidden != true && x.StudioLead == null : x.Web == client;
        var parts = r.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);   // api, chats, id, action
        if (parts.Length == 2)
        {
            if (r.Method == "GET")
            {
                bool folders = owner || roots.Count > 0;
                await c.JsonAsync(200, await OnOwner(() => new JsonObject
                {
                    ["chats"] = new JsonArray([.. store.Conversations.Where(Listed).OrderByDescending(x => x.Updated).Take(300).Select(x => (JsonNode)new JsonObject
                    {
                        ["id"] = x.Id.ToString(), ["title"] = x.DisplayTitle, ["updated"] = x.Updated.ToUnixTimeMilliseconds(), ["folder"] = x.Workspace ?? "",
                        ["busy"] = IsBusy(x.Id), ["studio"] = x.StudioRole != null,
                    })]),
                    ["folders"] = folders,
                }).ConfigureAwait(false)).ConfigureAwait(false);
            }
            else if (r.Method == "POST")
            {
                var made = new Conversation { Web = owner ? null : client };
                if (Text(r.Json, "folder") is { Length: > 0 } wanted)
                {
                    if (AllowedFolder(wanted, roots) is not { } folder) { await Answer(Reply.Error(403, L("Deze map is niet gedeeld."))).ConfigureAwait(false); return; }
                    made.Workspace = folder;
                }
                await OnOwner(() => { store.Insert(made); store.Save(); return true; }).ConfigureAwait(false);
                await c.JsonAsync(200, new JsonObject { ["id"] = made.Id.ToString() }).ConfigureAwait(false);
            }
            else await c.ErrorAsync(405, L("Onbekend verzoek.")).ConfigureAwait(false);
            return;
        }

        var missing = Reply.Error(404, L("Dit gesprek bestaat niet (meer)."));
        if (!Guid.TryParse(parts[2], out var id)) { await Answer(missing).ConfigureAwait(false); return; }
        // the phone may also open a Studio agent's conversation (not listed), never a colleague's
        Conversation? Mine() => store.Find(id) is { } x && (owner ? x.Web == null : x.Web == client) ? x : null;
        Task<Reply> With(Func<Conversation, Reply> work) => OnOwner(() => Mine() is { } x ? work(x) : missing);

        switch (r.Method, parts.Length > 3 ? parts[3] : "")
        {
            case ("GET", ""):
                if (!await OnOwner(() => Mine() != null).ConfigureAwait(false)) await Answer(missing).ConfigureAwait(false);
                else await StateAsync(c, id, owner, Mine, still).ConfigureAwait(false);
                break;
            case ("GET", "image") when owner:
                // a picture of the conversation by itself: the state names it instead of carrying it on every change
                var picture = await OnOwner(() => Mine()?.Messages.Find(m => m.Id.ToString() == query.GetValueOrDefault("m")) is { } m
                    && int.TryParse(query.GetValueOrDefault("i"), out var i) && i >= 0 && i < m.Attachments.Count ? m.Attachments[i].Jpeg : null).ConfigureAwait(false);
                if (picture == null) await c.SendAsync(404).ConfigureAwait(false);
                else await c.SendAsync(200, new Dictionary<string, string> { ["Content-Type"] = "image/jpeg", ["Cache-Control"] = "private, max-age=86400" }, picture).ConfigureAwait(false);
                break;
            case ("POST", "send"):
                var (prompt, attachments) = await QuestionAsync(r.Json).ConfigureAwait(false);
                if (prompt.Length == 0 && attachments.Count == 0) { await Answer(Reply.Error(400, L("Leeg bericht."))).ConfigureAwait(false); return; }
                // the owner may have stopped sharing the folder since this conversation chose it
                if (!owner && await OnOwner(() => Mine()?.Workspace).ConfigureAwait(false) is { } works && AllowedFolder(works, roots) == null)
                {
                    await Answer(Reply.Error(403, L("Deze map is niet meer gedeeld. Kies een andere map, of geen map."))).ConfigureAwait(false);
                    return;
                }
                await Answer(await With(x => Ask(x, prompt, attachments, owner, c.Client)).ConfigureAwait(false)).ConfigureAwait(false);
                break;
            case ("POST", "stop"):
                await Answer(await With(_ => { StopRun(id); return Reply.Ok; }).ConfigureAwait(false)).ConfigureAwait(false);
                break;
            case ("POST", "approve"):
                var given = r.Json;
                await Answer(await With(_ => Approve(id, given)).ConfigureAwait(false)).ConfigureAwait(false);
                break;
            case ("POST", "rename"):
                var title = (Text(r.Json, "title") ?? "").Trim();
                await Answer(await With(_ =>
                {
                    if (title.Length > 0) { store.Update(id, x => x.Title = TextLimit.Prefix(title, 80)); store.Save(); }
                    return Reply.Ok;
                }).ConfigureAwait(false)).ConfigureAwait(false);
                break;
            case ("POST", "folder"):
                var asked = Text(r.Json, "folder") ?? "";
                var allowed = asked.Length == 0 ? null : AllowedFolder(asked, roots);
                await Answer(await With(_ =>
                {
                    if (IsBusy(id)) return Reply.Error(409, L("Wacht tot het model klaar is."));
                    if (asked.Length > 0 && allowed == null) return Reply.Error(403, L("Deze map is niet gedeeld."));
                    store.Update(id, x => x.Workspace = allowed);
                    store.Save();
                    return Reply.Ok;
                }).ConfigureAwait(false)).ConfigureAwait(false);
                break;
            case ("DELETE", ""):
                await Answer(await With(_ => { StopRun(id); store.Delete(id); return Reply.Ok; }).ConfigureAwait(false)).ConfigureAwait(false);
                break;
            default:
                await Answer(Reply.Error(404, L("Onbekend verzoek."))).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>The message with its files: a text file goes in the text, a picture is scaled down for the model.</summary>
    private static async Task<(string Prompt, List<Attachment> Attachments)> QuestionAsync(JsonObject body)
    {
        var texts = new List<string> { (Text(body, "text") ?? "").Trim() };
        var attachments = new List<Attachment>();
        foreach (var item in body["files"] as JsonArray ?? [])
        {
            if (item is not JsonObject file) continue;
            var name = Text(file, "name") ?? L("bestand");
            if (Text(file, "text") is { } text) texts.Add($"--- {name} ---\n{text}");
            if (Text(file, "image") is not { } url || url.IndexOf(',') is not (>= 0 and var comma)) continue;
            byte[] data;
            try { data = Convert.FromBase64String(url[(comma + 1)..]); }
            catch (FormatException) { continue; }
            if (await ImageScaler.MakeAsync(data, name).ConfigureAwait(false) is { } picture) attachments.Add(picture);
        }
        return (string.Join("\n\n", texts.Where(t => t.Length > 0)), attachments);
    }

    // MARK: - what the page asks, on the owner's thread

    /// <summary>A question from the page. A colleague waits until the model is done with the last one; the owner's phone sends as the input
    /// field on the PC does: after the step the model is at when it works, to the Studio's team in a conversation of the Studio.</summary>
    private Reply Ask(Conversation c, string prompt, List<Attachment> attachments, bool owner, string client)
    {
        bool busy = IsBusy(c.Id);
        if (busy && !owner) return Reply.Error(409, L("Het model is nog bezig met dit gesprek."));
        if (attachments.Count > 0 && engineRunning() && !ChatClient.SeesImages()) attachments = [];
        AppLog.Info("Delen", $"gesprek {c.Id.ToString()[..8]}: vraag van {(owner ? "je telefoon" : client)}");
        if (starting.TryGetValue(c.Id, out var waiting)) waiting.Add(new(prompt, attachments));
        else if (chat.IsBusy(c.Id)) chat.Queue(prompt, attachments, c.Id);
        else if (owner && c.StudioRole != null && SendToTeam is { } send) _ = ToTeamAsync(send(prompt, attachments, c), c.Id, prompt, attachments);
        else if (engineRunning()) Send(c.Id, prompt, attachments);
        else
        {
            starting[c.Id] = [new(prompt, attachments)];
            _ = StartAndSendAsync(c.Id);
        }
        return new Reply(200, new JsonObject { ["ok"] = true, ["queued"] = busy });
    }

    /// <summary>The Studio starts its own engines; what it could not send is not lost.</summary>
    private async Task ToTeamAsync(Task<bool> sending, Guid id, string text, IReadOnlyList<Attachment> attachments)
    {
        try { if (await sending) return; }
        catch (Exception e) when (e is InvalidOperationException or IOException or OperationCanceledException) { AppLog.Error("Delen", e.Message); }
        // something else got there first, while the engines loaded
        if (chat.IsBusy(id)) chat.Queue(text, attachments, id);
        else Keep(id, text, attachments, L("Het model kon niet starten op de pc."));
    }

    /// <summary>The model is not running: it loads first.</summary>
    private async Task StartAndSendAsync(Guid id)
    {
        bool ready = false;
        try { ready = await ensureModel(); }
        catch (Exception e) when (e is InvalidOperationException or IOException or OperationCanceledException) { AppLog.Error("Delen", e.Message); }
        if (!starting.Remove(id, out var waiting)) return;   // stopped meanwhile
        var (text, attachments) = ChatClient.Joined(waiting);
        if (ready) Send(id, text, attachments);
        else Keep(id, text, attachments, L("Het model kon niet starten op de pc."));
    }

    private void Send(Guid id, string text, IReadOnlyList<Attachment> attachments)
    {
        if (model() is { } m) chat.ModelName = m.Name;
        // asked on the PC in the meantime: it goes with the model's next step
        if (chat.IsBusy(id)) chat.Queue(text, attachments, id);
        else if (store.Find(id) != null) chat.Send(text, attachments, id, store, engineUrl());
    }

    /// <summary>A question the model did not get stays in the conversation.</summary>
    private void Keep(Guid id, string text, IReadOnlyList<Attachment> attachments, string? error)
    {
        store.Update(id, c =>
        {
            c.Messages.Add(new ChatMessage { Role = ChatRole.User, Text = text, Attachments = [.. attachments] });
            if (error != null) c.Messages.Add(new ChatMessage { Role = ChatRole.Assistant, Error = error });
        });
        store.Save();
    }

    private void StopRun(Guid id)
    {
        if (starting.Remove(id, out var waiting))
        {
            var (text, attachments) = ChatClient.Joined(waiting);
            Keep(id, text, attachments, null);
        }
        chat.Stop(id);
    }

    private Reply Approve(Guid id, JsonObject given)
    {
        if (chat.ApprovalFor(id) is not { } a || a.Id.ToString() != Text(given, "approval")) return Reply.Error(409, L("Deze vraag is al beantwoord."));
        if (a.Admin) return Reply.Error(403, L("Dit vraagt beheerdersrechten en kan alleen op de pc."));
        bool allow = Yes(given, "allow");
        chat.Answer(a, allow, always: allow && Yes(given, "always") && !a.EveryTime);
        AppLog.Info("Delen", $"gesprek {id.ToString()[..8]}: {a.Title} {(allow ? "toegestaan" : "geweigerd")}");
        return Reply.Ok;
    }

    // MARK: - what the page sees

    /// <summary>How long a page waits for something new before it asks again.</summary>
    public static TimeSpan LongPoll { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>Changes whenever something the page shows changes; the page asks again with it.</summary>
    internal string Version(Conversation c)
    {
        var last = c.Messages.Count > 0 ? c.Messages[^1] : null;
        var all = string.Join('|', c.Messages.Count, last?.Id, last?.Text.Length, last?.Reasoning.Length, c.Messages.Sum(m => m.Activities.Count + m.Activities.Count(a => a.Done)),
            last?.Preparing, last?.Error, chat.IsBusy(c.Id), starting.GetValueOrDefault(c.Id)?.Count, chat.ApprovalFor(c.Id)?.Id, c.Title, c.Workspace, string.Concat((c.Steps ?? []).Select(s => s.Title + s.Status)));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all)).AsSpan(0, 8));
    }

    /// <summary>How many messages the phone gets at first; it asks for more when the owner scrolls back.</summary>
    public const int OwnerShown = 60;

    /// <summary>Waits until something changed (at most LongPoll), then says what the page shows.</summary>
    private async Task StateAsync(ShareConnection c, Guid id, bool owner, Func<Conversation?> mine, Func<bool> still)
    {
        c.WatchForLeaving();
        var query = c.Request.Query;
        var since = query.GetValueOrDefault("v") ?? "";
        var end = DateTime.UtcNow + LongPoll;
        while (since.Length > 0 && DateTime.UtcNow < end)
        {
            var (version, busy) = await OnOwner(() => mine() is { } x ? (Version(x), IsBusy(id)) : ("gone", false)).ConfigureAwait(false);
            if (version != since) break;
            // while the model writes the page follows closely; a conversation at rest is asked after less often
            await Task.Delay(busy ? 150 : 400, c.Gone).ConfigureAwait(false);
        }
        if (!still()) { await c.ErrorAsync(401, L("Toegangscode ontbreekt of klopt niet."), "invalid_api_key").ConfigureAwait(false); return; }
        int limit = int.TryParse(query.GetValueOrDefault("n"), out var n) ? n : OwnerShown;
        var state = await OnOwner(() => mine() is { } x ? Look(x, owner, limit, query.GetValueOrDefault("after")) : null).ConfigureAwait(false);
        await c.JsonAsync(200, state == null ? new JsonObject { ["gone"] = true } : Describe(state, owner)).ConfigureAwait(false);
    }

    /// <summary>A conversation as it is at this moment, taken on the owner's thread; writing it out (with pictures, that can be megabytes)
    /// happens elsewhere.</summary>
    internal sealed record View(Guid Id, string Title, string? Folder, bool Busy, string Version, IReadOnlyList<Shown> Messages, int Earlier, int Total, string? After,
                                bool Studio, IReadOnlyList<WorkStep> Plan, Approval? Approval);
    internal sealed record Shown(Guid Id, ChatRole Role, string Text, string Reasoning, IReadOnlyList<byte[]> Pictures, IReadOnlyList<(string Label, bool Done, bool Denied, string? Output)> Steps,
                                 IReadOnlyList<Source> Sources, double? Speed, string? Error, string? Preparing);

    /// <summary>What the page shows of a conversation. For the owner's phone (long conversations, over a mobile network): the last `limit`
    /// messages, with the number left out (Earlier) and in all (Total). While it follows a conversation the phone names a message it
    /// already has (`after`): then only the messages after it come, as the older ones do not change. The app's own messages with
    /// pictures (a screenshot the model looked at) show as pictures. What waits for the model to load is there already.</summary>
    internal View Look(Conversation c, bool owner, int limit = OwnerShown, string? after = null)
    {
        var visible = c.Messages.Where(m => !m.IsHidden && (m.Automatic != true || (owner && m.Attachments.Count > 0))).ToList();
        int start = 0;
        bool anchored = false;
        if (owner)
        {
            int at = string.IsNullOrEmpty(after) ? -1 : visible.FindIndex(m => m.Id.ToString() == after);
            anchored = at >= 0;
            start = anchored ? at + 1 : Math.Max(0, visible.Count - Math.Max(1, limit));
        }
        var messages = visible.Skip(start).Select(m => new Shown(m.Id, m.Automatic == true ? ChatRole.Assistant : m.Role, m.Automatic == true ? "" : m.Text, m.Reasoning,
            [.. m.Attachments.Select(a => a.Jpeg)], [.. m.Activities.Select(a => (a.Label, a.Done, a.Denied == true, a.Output))], [.. m.Sources], m.TokensPerSecond, m.Error, m.Preparing)).ToList();
        int total = visible.Count;
        if (starting.TryGetValue(c.Id, out var waiting))
        {
            var (text, attachments) = ChatClient.Joined(waiting);
            // a picture still on its way here has no address yet
            messages.Add(new Shown(waiting[0].Id, ChatRole.User, text, "", owner ? [] : [.. attachments.Select(a => a.Jpeg)], [], [], null, null, null));
            total++;
        }
        return new View(c.Id, c.DisplayTitle, c.Workspace, IsBusy(c.Id), Version(c), messages, start, total, anchored ? after : null, c.StudioRole != null, [.. c.Steps ?? []], chat.ApprovalFor(c.Id));
    }

    internal static JsonObject Describe(View v, bool owner)
    {
        var messages = new JsonArray();
        foreach (var m in v.Messages)
        {
            var o = new JsonObject { ["id"] = m.Id.ToString(), ["role"] = m.Role.ToString().ToLowerInvariant(), ["text"] = m.Text };
            if (m.Reasoning.Length > 0) o["reasoning"] = m.Reasoning;
            // the phone fetches a picture by its address, once; a colleague's page gets it whole
            if (m.Pictures.Count > 0) o["images"] = new JsonArray([.. m.Pictures.Select((p, i) => (JsonNode)(owner ? $"img:{m.Id}:{i}" : "data:image/jpeg;base64," + Convert.ToBase64String(p)))]);
            if (m.Steps.Count > 0)
                o["steps"] = new JsonArray([.. m.Steps.Select(s =>
                {
                    var step = new JsonObject { ["label"] = s.Label, ["done"] = s.Done };
                    if (s.Denied) step["denied"] = true;
                    if (s.Output is { Length: > 0 } output) step["output"] = TextLimit.Prefix(output, owner ? 1500 : 4000);
                    return (JsonNode)step;
                })]);
            if (m.Sources.Count > 0) o["sources"] = new JsonArray([.. m.Sources.Select(s => (JsonNode)new JsonObject { ["title"] = s.Title, ["url"] = s.Url })]);
            if (m.Speed is { } speed && double.IsFinite(speed)) o["tps"] = (int)Math.Round(speed);
            if (m.Error != null) o["error"] = m.Error;
            if (m.Preparing != null) o["preparing"] = m.Preparing;
            messages.Add(o);
        }
        var state = new JsonObject
        {
            ["id"] = v.Id.ToString(), ["title"] = v.Title, ["folder"] = v.Folder ?? "", ["busy"] = v.Busy, ["messages"] = messages, ["v"] = v.Version, ["earlier"] = v.Earlier,
        };
        if (owner)
        {
            state["total"] = v.Total;
            if (v.After != null) state["after"] = v.After;
            if (v.Studio) state["studio"] = true;
        }
        if (v.Plan.Count > 0) state["plan"] = new JsonArray([.. v.Plan.Select(s => (JsonNode)new JsonObject { ["title"] = s.Title, ["status"] = s.Status })]);
        if (v.Approval is { } a)
            state["approval"] = new JsonObject
            {
                ["id"] = a.Id.ToString(), ["title"] = a.Title, ["detail"] = TextLimit.Prefix(a.Detail, 6000), ["warnings"] = new JsonArray([.. a.Warnings.Select(w => (JsonNode)w)]),
                ["admin"] = a.Admin, ["everyTime"] = a.EveryTime,
            };
        return state;
    }
}
