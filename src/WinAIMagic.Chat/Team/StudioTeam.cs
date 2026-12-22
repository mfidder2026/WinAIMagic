using System.Globalization;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat;

/// <summary>Why the Studio cannot start or go on, in words for the user.</summary>
public sealed class StudioException(string message) : Exception(message);

/// <summary>A picture the image model made for an agent.</summary>
public sealed record StudioDrawing(string Path, long Seed, double Seconds);

/// <summary>What the Studio needs of the app: the engines and the models on them.</summary>
public interface IStudioHost
{
    /// <summary>The team's model: the chat model on the app's own engine.</summary>
    string TeamModel { get; }
    Uri TeamUrl { get; }
    /// <summary>The second model, when one is chosen and downloaded; null: every role runs on the team's.</summary>
    string? ReviewModel { get; }
    /// <summary>The image model the agents draw with, when it is downloaded.</summary>
    string? ImageModel { get; }
    /// <summary>The team's engine with room for `slots` answers at once, and the card shared with a second model that writes
    /// `reviewSlots`. Throws a StudioException when it cannot start.</summary>
    Task PrepareTeamAsync(int slots, int reviewSlots, CancellationToken ct);
    /// <summary>The second model on its own engine, started when it does not run. Throws a StudioException.</summary>
    Task<(Uri Url, ChatClient.RunEngine Engine)> PrepareReviewAsync(int slots, CancellationToken ct);
    /// <summary>No project works any more: one answer at a time again, from the engine's next start.</summary>
    void TeamFinished();
    /// <summary>A picture of 512 x 512 beside the team's engines, which go on. Throws a StudioException with why not (in English: an
    /// agent reads it).</summary>
    Task<StudioDrawing> DrawAsync(string prompt, long? seed, CancellationToken ct);
}

/// <summary>The Studio: a director (a conversation of its own) hands parts of a project to agents (conversations too) that work at the same
/// time in the same project folder. The team agents share the chat model on the app's own engine, which then writes several answers at
/// once where the PC has room for that; the design and the review go to a second model on an engine of its own, which makes other mistakes
/// than the team. Called on the UI thread, where its awaits stay; the tests call it without one.</summary>
public sealed class TeamStudio : IStudioHandling
{
    private readonly ChatClient chat;
    private readonly ConversationStore store;
    private readonly IStudioHost host;
    private readonly string rolesFolder;
    private readonly object sync = new();
    private IReadOnlyList<StudioRole> roles;
    /// <summary>The check results the harness already added to a report: per agent, the answer it checked and what it found.</summary>
    private readonly Dictionary<Guid, (Guid Answer, string Text)> noted = [];
    /// <summary>Agents the director stopped: the next task says the stopped one is dropped.</summary>
    private readonly HashSet<Guid> stopped = [];

    /// <summary>How long wait_for_agents waits before the director hears how far the agents are.</summary>
    public static TimeSpan WaitLimit { get; set; } = TimeSpan.FromMinutes(20);
    /// <summary>How often it looks whether they are done.</summary>
    public static TimeSpan WaitStep { get; set; } = TimeSpan.FromSeconds(0.5);

    public TeamStudio(ChatClient chat, ConversationStore store, IStudioHost host, string? rolesFolder = null)
    {
        (this.chat, this.store, this.host, this.rolesFolder) = (chat, store, host, rolesFolder ?? Paths.StudioRoles);
        // the files are read (and the defaults written) when the Studio is opened or a project starts, not at the app's start
        roles = StudioDefaults.Roles;
        chat.Studio = this;
        chat.Finished += _ => { if (!Preparing && !Projects.Any(IsWorking)) host.TeamFinished(); };
    }

    /// <summary>The problem, the roles or the loading changed.</summary>
    public event Action? Changed;
    /// <summary>Why the Studio could not start, or why the second model did not run.</summary>
    public string? Problem { get; private set; }
    /// <summary>The Studio loads its models for a start or a resume: the screen shows both loads.</summary>
    public bool Preparing { get; private set; }

    private void Set(string? problem, bool? preparing = null)
    {
        if (problem != null && problem != Problem) AppLog.Error("Studio", problem);
        Problem = problem;
        if (preparing is { } p) Preparing = p;
        Changed?.Invoke();
    }

    // MARK: - settings of a project

    /// <summary>Answers the team's engine writes at once at most: the director and the team agents.</summary>
    public static int Slots
    {
        get => Math.Clamp(Settings.Shared.StudioSlots, 2, 6);
        set => Settings.Shared.StudioSlots = Math.Clamp(value, 2, 6);
    }

    /// <summary>The roles, with the model the user chose for each in the Studio over what the role's file says.</summary>
    public IReadOnlyList<StudioRole> Roles
    {
        get
        {
            var choices = RoleModels();
            return [.. roles.Select(r => choices.TryGetValue(r.Id, out var m) ? r with { Model = m } : r)];
        }
    }

    private static Dictionary<string, string> RoleModels()
    {
        var o = new Dictionary<string, string>();
        foreach (var line in Settings.Shared.StudioRoleModels.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (line.Split('=') is [var role, "team" or "review"] p) o[role] = p[1];
        return o;
    }

    /// <summary>Puts a role on the team's model ("team") or the second model ("review").</summary>
    public void SetModel(string role, string model)
    {
        var choices = RoleModels();
        choices[role] = model;
        Settings.Shared.StudioRoleModels = string.Join("\n", choices.Select(c => $"{c.Key}={c.Value}"));
        Changed?.Invoke();
    }

    /// <summary>Reads the roles again (the user may have changed a file).</summary>
    public void ReloadRoles()
    {
        roles = StudioRoles.Load(rolesFolder);
        Changed?.Invoke();
    }

    private StudioRole? RoleOf(string? id) => Roles.FirstOrDefault(r => r.Id == id);
    private StudioRole Lead => RoleOf(StudioDefaults.Lead) ?? StudioDefaults.Roles[0];

    /// <summary>Answers the second engine writes at once: one per role on it (the designer and the reviewer, and the director when it runs
    /// there), at least 2.</summary>
    public int ReviewSlots => Math.Clamp(Roles.Count(r => r.OnReviewModel), 2, 4);

    /// <summary>The model a Studio conversation writes on: its role's, and the other one for a second attempt ("…b").</summary>
    public string ModelNameOf(Conversation c) => (OnReview(c) ? host.ReviewModel : null) ?? host.TeamModel;

    private bool OnReview(Conversation c)
    {
        bool review = RoleOf(c.StudioRole)?.OnReviewModel == true;
        return IsAttempt(c) && c.StudioAgent!.EndsWith('b') ? !review : review;
    }

    private static bool IsAttempt(Conversation c) => (c.StudioAttempt != null || c.StudioOutcome != null) && c.StudioAgent != null;

    /// <summary>The role's title as the user named it ("Programmeur"), or its id.</summary>
    public string RoleTitle(string? id) => RoleOf(id)?.Title ?? id ?? "";

    // MARK: - projects

    public static bool IsLead(Conversation c) => c.StudioRole == StudioDefaults.Lead && c.StudioLead == null;

    /// <summary>The first line of an agent's latest task, without the line that says the previous one is over. The app's own notes in
    /// between ("Je antwoord werd te lang…") are not a task.</summary>
    public static string TaskOf(Conversation agent)
    {
        string[] again = [L("Nieuwe taak; je vorige taak is gestopt, laat die rusten."), L("Nieuwe taak; je vorige taak is af.")];
        bool IsNew(string text) => again.Any(a => text.StartsWith(a, StringComparison.Ordinal));
        var asks = agent.Messages.Where(m => m.Role == ChatRole.User).ToList();
        var text = (asks.FindLast(m => IsNew(m.Text)) ?? asks.FirstOrDefault())?.Text ?? "";
        if (IsNew(text)) text = text.Contains('\n') ? text[(text.IndexOf('\n') + 1)..] : "";
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.All(c => "#-*= ".Contains(c))) ?? "";
        line = line.Trim('#', '*', ' ');
        return line.Length <= 80 ? line : line[..80];
    }

    /// <summary>The directors' conversations, in the order of the list.</summary>
    public IReadOnlyList<Conversation> Projects => store.Where(IsLead);

    /// <summary>A project's agents, in the order of their names (programmeur-2 before programmeur-10).</summary>
    public IReadOnlyList<Conversation> Agents(Guid lead) =>
        [.. store.Where(c => c.StudioLead == lead).OrderBy(c => c.StudioRole, StringComparer.Ordinal).ThenBy(c => NumberOf(c.StudioAgent)).ThenBy(c => c.StudioAgent, StringComparer.Ordinal)];

    /// <summary>The director or one of its agents is at work.</summary>
    public bool IsWorking(Conversation project) => chat.IsBusy(project.Id) || Agents(project.Id).Any(a => chat.IsBusy(a.Id));

    private string? FolderOf(Guid lead) => store.Find(lead)?.Workspace is { Length: > 0 } f ? f : null;

    /// <summary>A project: the director's conversation in `folder`, with the brief as its first question. Returns the conversation, or
    /// null with the reason in Problem.</summary>
    public async Task<Guid?> StartAsync(string folder, string brief, IReadOnlyList<Attachment>? attachments = null)
    {
        if (await PrepareAsync() is not { } engine) return null;
        var c = new Conversation { Title = L($"Studio: {Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))}"), Workspace = folder, StudioRole = StudioDefaults.Lead };
        store.Insert(c);
        store.Selection = c.Id;
        SendLead(c.Id, brief, attachments ?? [], engine);
        return c.Id;
    }

    /// <summary>Goes on with a project after a stop or a restart of the app, or with what the user typed to the director: always as the
    /// director, with its tools, its rules and both engines. Sent as a plain chat it had none of them and wrote the code itself.
    /// False: it was not sent (the reason is in Problem).</summary>
    public async Task<bool> ResumeAsync(Guid lead, string? text = null, IReadOnlyList<Attachment>? attachments = null)
    {
        if (chat.IsBusy(lead) || await PrepareAsync() is not { } engine || chat.IsBusy(lead)) return false;
        SendLead(lead, text ?? L("Ga door waar je was. Kijk eerst met wait_for_agents of list_dir wat er al klaar is."), attachments ?? [], engine);
        return true;
    }

    /// <summary>What the user typed to an agent goes to it as that agent: its role, what it may write and its model.</summary>
    public async Task<bool> SendToAgentAsync(Guid agent, string text, IReadOnlyList<Attachment> attachments)
    {
        if (chat.IsBusy(agent) || store.Find(agent) is not { StudioLead: { } lead } c || await PrepareAsync() is null || chat.IsBusy(agent)) return false;
        var role = RoleOf(c.StudioRole) ?? new StudioRole(c.StudioRole ?? "", c.StudioRole ?? "", "team", [], "", "");
        await RunAgent(role, text, attachments, agent, lead, OnReview(c), CancellationToken.None);
        return true;
    }

    private void SendLead(Guid id, string text, IReadOnlyList<Attachment> attachments, (Uri Url, ChatClient.RunEngine? Engine) on)
    {
        if (Settings.Shared.StudioAutonomous) chat.Trust(id);
        var run = new StudioRun(Lead, id, true)
        {
            Team = [.. Roles.Where(r => r.Id != StudioDefaults.Lead)], TeamModel = host.TeamModel, ReviewModel = host.ReviewModel, ImageModel = host.ImageModel,
        };
        chat.Send(text, attachments, id, store, on.Url, on.Engine, run);
    }

    /// <summary>Both engines, the team's first; and where the director writes: on the second model when its role is put there, else on the
    /// team's. Null with the reason in Problem.</summary>
    private async Task<(Uri Url, ChatClient.RunEngine? Engine)?> PrepareAsync()
    {
        if (Preparing) return null;
        ReloadRoles();
        Set(null, true);
        try
        {
            await host.PrepareTeamAsync(Slots, ReviewSlots, CancellationToken.None);
            if (host.ReviewModel == null) return (host.TeamUrl, null);
            var review = await host.PrepareReviewAsync(ReviewSlots, CancellationToken.None);
            return Lead.OnReviewModel ? (review.Url, review.Engine) : (host.TeamUrl, null);
        }
        catch (StudioException e)
        {
            Problem = e.Message;
            AppLog.Error("Studio", e.Message);
            return null;
        }
        finally { Preparing = false; Changed?.Invoke(); }
    }

    public void StopAll(Guid lead)
    {
        chat.Stop(lead);
        foreach (var c in Agents(lead)) chat.Stop(c.Id);
    }

    // MARK: - the tools

    public async Task<string> HandleAsync(ToolCall call, Guid lead, Guid from, CancellationToken ct)
    {
        var a = WorkspaceTools.Args(call);
        string Arg(string key) => (WorkspaceTools.Str(a, key) ?? "").Trim();
        try
        {
            switch (call.Name)
            {
                case StudioTools.Start:
                    return await StartAgent(Arg("role").ToLowerInvariant(), Arg("task"), Arg("agent"), StudioTools.NamesIn(a, "files"),
                                            StudioTools.Number(a, "attempts") ?? 1, StudioTools.Flag(a, "fresh"), lead, ct);
                case StudioTools.Wait: return await WaitFor(StudioTools.NamesIn(a, "agents"), lead, ct);
                case StudioTools.Stop: return StopAgent(Arg("agent"), lead);
                case StudioTools.Check:
                    SetCheck(Arg("command"), lead);
                    if (CheckCommand(lead) is not { } command || FolderOf(lead) is not { } folder) return "The check is off.";
                    return "The check is set. It runs now as a first try:\n" + StudioCheck.Report(await StudioCheck.RunAsync(command, folder, ct: ct), command);
                case StudioTools.Choose: return await Choose(Arg("agent"), lead, ct);
                case StudioTools.Lesson: return AddLesson(Arg("lesson"), StudioTools.Flag(a, "all_projects"), lead, from);
                case StudioTools.Draw:
                    if (from == lead) return "Drawing is the designer's work: give it to the vormgever with start_agent.";
                    return await Draw(Arg("description"), Arg("path"), Arg("sprite"), StudioTools.Number(a, "seed"), ct);
                default: return $"Unknown Studio tool {call.Name}.";
            }
        }
        catch (OperationCanceledException) { return ChatClient.StoppedResult; }
    }

    private string StopAgent(string name, Guid lead)
    {
        if (Agents(lead).FirstOrDefault(c => c.StudioAgent == name) is not { } agent) return $"There is no agent called {name}.";
        if (!chat.IsBusy(agent.Id)) return $"{name} is not working.";
        chat.Stop(agent.Id);
        lock (sync) stopped.Add(agent.Id);
        return $"{name} is stopped. Its files stay as they are: look at git diff before the next agent continues.";
    }

    public string? CheckCommand(Guid lead) => store.Find(lead)?.StudioCheck;

    /// <summary>The project's fixed check, set by the director or by the user on the Studio screen; empty: none.</summary>
    public void SetCheck(string command, Guid lead)
    {
        var c = command.Trim();
        store.Update(lead, x => x.StudioCheck = c.Length == 0 ? null : c);
        store.Save();
    }

    private string AddLesson(string lesson, bool everywhere, Guid lead, Guid from)
    {
        if (FolderOf(lead) is not { } folder) return "The project has no folder.";
        // only the director writes for every project: on the Mac a designer's wrong guess went to every future project at once
        bool global = everywhere && from == lead;
        if (!StudioLessons.Add(lesson, store.Find(from)?.StudioAgent ?? StudioDefaults.Lead,
                               global ? Path.Combine(rolesFolder, StudioLessons.FileName) : StudioLessons.In(folder),
                               global ? L("Lessen van de Studio (elk project)") : L("Lessen van het team")))
            return "Not added: the lesson is empty or the team already has it.";
        return everywhere && !global
            ? "Lesson added for this project. Only the director adds lessons for every project: say in your report why this one holds everywhere and how you tested it."
            : "Lesson added. Every agent started from now on gets it with its task.";
    }

    // MARK: - starting agents

    private async Task<string> StartAgent(string roleId, string task, string name, List<string> files, int attempts, bool fresh, Guid lead, CancellationToken ct)
    {
        if (store.Find(lead) is not { } director) return "The project is gone.";
        bool named = name.Length > 0;
        var existing = named ? Agents(lead).FirstOrDefault(c => c.StudioAgent == name) : null;
        // No name: a free agent of the role that worked before gets the task, or every small fix makes a new one (on the Mac eleven
        // programmers in an hour, and the owner found the list unreadable). fresh only replaces an agent that went wrong: after one loop
        // the director asked fresh for every task.
        if (!named && attempts < 2 && FreeAgent(roleId, lead) is { } free && (!fresh || !WentWrong(free))) existing = free;
        bool reused = existing != null && !named;
        var role = RoleOf(existing?.StudioRole ?? roleId);
        if (role == null || role.Id == StudioDefaults.Lead)
            return $"There is no role {roleId}. Your team: " + string.Join(", ", Roles.Where(r => r.Id != StudioDefaults.Lead).Select(r => r.Id));
        if (task.Length == 0) return "Give the agent a task.";
        var folder = director.Workspace ?? "";
        bool wasStopped;
        lock (sync) wasStopped = existing != null && stopped.Remove(existing.Id);
        // the lessons go with the task, not in the system prompt: that stays the same, for the engine's cache
        var full = (reused ? (wasStopped ? L("Nieuwe taak; je vorige taak is gestopt, laat die rusten.") : L("Nieuwe taak; je vorige taak is af.")) + " "
                             + L("Lees de bestanden opnieuw: ze kunnen sindsdien veranderd zijn.") + "\n\n" : "")
            + task + StudioLessons.ForTask(folder, Path.Combine(rolesFolder, StudioLessons.FileName));
        if (existing == null && attempts >= 2) return await StartAttempts(role, full, files, Math.Min(3, attempts), lead, folder, ct);

        Guid id;
        if (existing != null)
        {
            name = existing.StudioAgent ?? role.Id;
            if (chat.IsBusy(existing.Id)) return $"{name} is still working. Wait for it first (wait_for_agents).";
            if (existing.StudioOutcome == "dropped") return $"{name} was an attempt that was not chosen; its copy is gone. Start a new agent.";
            id = existing.Id;
            if (files.Count > 0) store.Update(id, c => c.StudioWrites = files);
        }
        else
        {
            name = $"{role.Id}-{NextNumber(role.Id, lead)}";
            id = NewAgent(role, name, folder, files, lead);
        }
        var model = await RunAgent(role, full, [], id, lead, existing != null ? OnReview(existing) : role.OnReviewModel, ct);
        var own = store.Find(id)?.StudioWrites ?? role.Writes;
        return $"{name} ({role.Title}, {model}) started. It may write: {(own.Count == 0 ? "any file" : string.Join(", ", own))}. If the task names a file outside that, start it again with files. It works on its own now; call wait_for_agents for its report.";
    }

    /// <summary>The agent's last task went wrong: it was stopped, or its run ended on an error.</summary>
    private bool WentWrong(Conversation c)
    {
        lock (sync) if (stopped.Contains(c.Id)) return true;
        return c.Messages.LastOrDefault()?.Error != null;
    }

    /// <summary>The agent of `role` that worked last and is free now: not busy and not an attempt. A stopped one is free again too: the
    /// owner wants the team they know, not a new name for every task.</summary>
    private Conversation? FreeAgent(string role, Guid lead) =>
        Agents(lead).Where(c => c.StudioRole == role && !IsAttempt(c) && !chat.IsBusy(c.Id)).MaxBy(c => c.Updated);

    /// <summary>"programmeur-3a" → 3.</summary>
    private static int NumberOf(string? agent) =>
        int.TryParse(StudioAttempts.GroupOf(agent ?? "").Split('-')[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private int NextNumber(string role, Guid lead) => Agents(lead).Where(c => c.StudioRole == role).Select(c => NumberOf(c.StudioAgent)).DefaultIfEmpty().Max() + 1;

    private Guid NewAgent(StudioRole role, string name, string folder, List<string> files, Guid lead, string? attempt = null)
    {
        var project = Path.GetFileName(Path.TrimEndingDirectorySeparator(store.Find(lead)?.Workspace ?? ""));
        var c = new Conversation
        {
            Title = $"{project} · {name}", Workspace = folder, StudioRole = role.Id, StudioLead = lead, StudioAgent = name,
            StudioWrites = files.Count == 0 ? null : files, StudioAttempt = attempt,
        };
        store.InsertAfter(c, lead);   // the director stays on top of the list
        return c.Id;
    }

    /// <summary>Sends the task to an agent on its model; returns the model's name.</summary>
    private async Task<string> RunAgent(StudioRole role, string task, IReadOnlyList<Attachment> attachments, Guid id, Guid lead, bool onReview, CancellationToken ct)
    {
        if (chat.IsTrusted(lead)) chat.Trust(id);
        Uri url = host.TeamUrl;
        ChatClient.RunEngine? engine = null;
        if (onReview && host.ReviewModel != null)
        {
            // without the second model the team's does the work, and the screen says why
            try { (url, engine) = await host.PrepareReviewAsync(ReviewSlots, ct); }
            catch (StudioException e) { Set(e.Message); }
        }
        var own = store.Find(id)?.StudioWrites is { } writes ? role with { Writes = writes } : role;
        chat.Send(task, attachments, id, store, url, engine, new StudioRun(own, lead, false) { ImageModel = host.ImageModel });
        return engine?.Name ?? host.TeamModel;
    }

    /// <summary>Two or three agents on one task, each in a worktree of its own; the second on the other model, so the attempts differ in
    /// more than chance.</summary>
    private async Task<string> StartAttempts(StudioRole role, string task, List<string> files, int count, Guid lead, string folder, CancellationToken ct)
    {
        if (await StudioAttempts.RefusalAsync(folder) is { } why) return why;
        var group = $"{role.Id}-{NextNumber(role.Id, lead)}";
        var lines = new List<string>();
        foreach (var letter in "abc"[..count])
        {
            var name = group + letter;
            try
            {
                var (path, branch) = await StudioAttempts.CreateAsync(folder, lead.ToString("N")[..8], name);
                var id = NewAgent(role, name, path, files, lead, branch);
                // a: the role's own model; b: the other one (when there is a second model); c: the role's own again
                lines.Add($"{name} on {await RunAgent(role, task, [], id, lead, letter == 'b' ? !role.OnReviewModel : role.OnReviewModel, ct)}");
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                lines.Add($"{name}: could not start ({e.Message})");
            }
        }
        return $"{count} attempts at the same task started, each in its own copy of the project: {string.Join(", ", lines)}. Call wait_for_agents; the harness then commits each attempt, runs the check on it and shows what it changed. Keep the best with choose_attempt.";
    }

    private List<Conversation> AttemptsOf(string group, Guid lead) =>
        [.. Agents(lead).Where(c => c.StudioAttempt != null && StudioAttempts.GroupOf(c.StudioAgent ?? "") == group)];

    private async Task<string> Choose(string name, Guid lead, CancellationToken ct)
    {
        if (FolderOf(lead) is not { } folder) return "The project has no folder.";
        if (Agents(lead).FirstOrDefault(c => c.StudioAgent == name) is not { StudioAttempt: { } branch } chosen)
            return $"{name} is not an attempt. The attempts: " + string.Join(", ", Agents(lead).Where(c => c.StudioAttempt != null).Select(c => c.StudioAgent));
        var siblings = AttemptsOf(StudioAttempts.GroupOf(name), lead);
        if (siblings.Find(c => chat.IsBusy(c.Id)) is { } busy)
            return $"{busy.StudioAgent} is still working. Wait for it (wait_for_agents) or stop it (stop_agent) first.";
        if (chosen.Workspace is { } path) await StudioAttempts.CommitAsync(path, name);
        if (await StudioAttempts.MergeAsync(folder, branch, name) is { } why) return why;
        foreach (var s in siblings)
        {
            if (s.Workspace is { } copy) await StudioAttempts.RemoveAsync(folder, copy, s.StudioAttempt!);
            store.Update(s.Id, c =>
            {
                c.StudioOutcome = c.Id == chosen.Id ? "chosen" : "dropped";
                c.StudioAttempt = null;
                c.Workspace = folder;   // the chosen one goes on in the project folder itself (start_agent agent=<name>)
            });
        }
        store.Save();
        var result = $"{name} is merged into the project folder; the other attempts are dropped. {name} can go on with a follow-up (start_agent agent={name}).";
        if (CheckCommand(lead) is { } command)
            result += "\nThe check on the merged project: " + StudioCheck.Report(await StudioCheck.RunAsync(command, folder, ct: ct), command);
        return result;
    }

    // MARK: - waiting for them

    private async Task<string> WaitFor(List<string> names, Guid lead, CancellationToken ct)
    {
        var wanted = Agents(lead).Where(c => names.Count == 0 ? chat.IsBusy(c.Id) : names.Contains(c.StudioAgent ?? "")).Select(c => c.Id).ToList();
        if (wanted.Count == 0) return names.Count == 0 ? "No agent is working." : $"There is no agent called {string.Join(", ", names)}.";
        // an agent that waits for the user's approval keeps the director waiting too: the user sees its card
        var deadline = DateTime.UtcNow + WaitLimit;
        while (wanted.Exists(chat.IsBusy))
        {
            // an agent can go round in circles for hours: the director hears how far it is, and decides
            if (DateTime.UtcNow >= deadline) return Progress([.. wanted.Where(chat.IsBusy)]);
            await Task.Delay(WaitStep, ct);
        }
        var parts = new List<string>();
        foreach (var id in wanted)
        {
            if (store.Find(id) is not { } c) continue;
            var report = c.Messages.LastOrDefault(m => m.Role == ChatRole.Assistant && m.Text.Length > 0)?.Text ?? "(no report)";
            if (report.Length > 6000) report = TextLimit.Prefix(report, 2500) + "\n…\n" + report[^3000..];
            var harness = await HarnessNote(c, lead, ct);
            parts.Add($"## {c.StudioAgent} ({c.StudioRole})" + (c.Messages.LastOrDefault()?.Error is { } error ? $"\nError: {error}" : "") + "\n" + report
                      + (harness.Length == 0 ? "" : "\n\n" + harness));
        }
        if (AttemptAdvice(wanted, lead) is { } advice) parts.Add(advice);
        return string.Join("\n\n", parts);
    }

    private string Progress(List<Guid> busy) =>
        $"Still working after {(int)WaitLimit.TotalMinutes} minutes:\n" + string.Join("\n\n", busy.Select(store.Find).OfType<Conversation>().Select(c =>
        {
            var said = c.Messages.LastOrDefault(m => m.Role == ChatRole.Assistant && m.Text.Length > 0)?.Text ?? "";
            var recent = c.Messages.TakeLast(12).SelectMany(m => m.Activities).Select(x => x.Label).TakeLast(5);
            return $"## {c.StudioAgent} ({c.Messages.Count(m => m.Role == ChatRole.Assistant)} steps)\nLast said: {(said.Length > 600 ? said[^600..] : said)}\nLast steps: {string.Join("; ", recent)}";
        })) + "\n\nCall wait_for_agents again to keep waiting, or stop_agent when an agent goes round in circles, and give the work to a new agent with a smaller task.";

    /// <summary>What the harness itself saw of an agent's work: for an attempt the commit and its change, and the project's check when the
    /// agent changed files. Once per answer.</summary>
    private async Task<string> HarnessNote(Conversation c, Guid lead, CancellationToken ct)
    {
        if (c.Messages.LastOrDefault(m => m.Role == ChatRole.Assistant)?.Id is not { } answer) return "";
        lock (sync) if (noted.TryGetValue(c.Id, out var done) && done.Answer == answer) return done.Text;
        var lines = new List<string>();
        if (c.Workspace is { Length: > 0 } folder)
        {
            if (c.StudioAttempt != null)
                lines.Add("Attempt, committed in its own copy. Changed:\n" + await StudioAttempts.CommitAsync(folder, c.StudioAgent ?? ""));
            if (CheckCommand(lead) is { } command && (c.StudioAttempt != null || ChangedFiles(c)))
                lines.Add(StudioCheck.Report(await StudioCheck.RunAsync(command, folder, ct: ct), command));
        }
        var text = string.Join("\n", lines);
        lock (sync) noted[c.Id] = (answer, text);
        return text;
    }

    /// <summary>Did the agent's last task write a file or run a command (which may write)?</summary>
    internal static bool ChangedFiles(Conversation c)
    {
        int start = c.Messages.FindLastIndex(m => m.Role == ChatRole.User);
        return start >= 0 && c.Messages.Skip(start).SelectMany(m => m.ToolCalls)
            .Any(t => t.Name == "run_command" || WorkspaceTools.RightFor(t.Name) == WorkspaceRight.Write);
    }

    /// <summary>When all attempts at one step are done: which passed the check.</summary>
    private string? AttemptAdvice(List<Guid> reported, Guid lead)
    {
        var groups = reported.Select(store.Find).Where(c => c?.StudioAttempt != null).Select(c => StudioAttempts.GroupOf(c!.StudioAgent ?? "")).Distinct().Order();
        var lines = new List<string>();
        foreach (var g in groups)
        {
            var members = AttemptsOf(g, lead);
            if (members.Exists(c => chat.IsBusy(c.Id))) continue;
            List<string?> passed;
            lock (sync) passed = [.. members.Where(c => noted.TryGetValue(c.Id, out var n) && n.Text.Contains(": PASSED", StringComparison.Ordinal)).Select(c => c.StudioAgent)];
            lines.Add($"Attempts {g}: " + (CheckCommand(lead) == null ? "there is no check set, so compare them yourself (or let the reviewer), then choose_attempt."
                : passed.Count == 1 ? $"only {passed[0]} passed the check. Keep it: choose_attempt agent={passed[0]}."
                : passed.Count == 0 ? "none passed the check. Give the findings to the best one (start_agent agent=<name>) or try again smaller."
                : $"{string.Join(" and ", passed)} passed the check. Choose the smaller, clearer change, or let the reviewer compare them first."));
        }
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    // MARK: - drawing

    /// <summary>draw_image: the image model draws, beside the team's engines, and a sprite is made of the picture.</summary>
    private async Task<string> Draw(string description, string path, string sprite, long? seed, CancellationToken ct)
    {
        if (description.Length == 0) return "Say what to draw in description.";
        if (host.ImageModel == null) return "There is no image model on this PC (Modellen → Afbeeldingen). Make the graphics by hand.";
        SpriteFormat? format = null;
        if (sprite.Length > 0 && (format = SpriteFormat.Named(sprite)) == null)
            return $"Unknown sprite format {sprite}; use {string.Join(" or ", SpriteFormat.All.Select(f => f.Name))}.";
        string target;
        try { target = WorkspaceTools.Resolve(path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? path : path + ".png"); }
        catch (ToolError e) { return $"Cannot write {path}: {e.Message}"; }
        StudioDrawing made;
        try { made = await host.DrawAsync(format == null ? description : SpriteConverter.Prompt(description, format), seed, ct); }
        catch (StudioException e) { return e.Message; }
        var shown = WorkspaceTools.Relative(target);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(made.Path, target, overwrite: true);
            var text = string.Create(CultureInfo.InvariantCulture, $"Drawn in {made.Seconds:0} s (seed {made.Seed}): {shown}, 512 x 512.");
            if (format == null) return text;
            if (await SpritePicture.LoadAsync(target) is not { } picture || SpriteConverter.Convert(picture, format) is not { } raw)
                return text + " No object could be found on its background, so there is no sprite; try another seed or a simpler description.";
            var s = SpriteConverter.Tidy(raw);
            var start = Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target));
            await File.WriteAllBytesAsync(start + "-sprite.png", await SpriteConverter.PngAsync(s), ct);
            var bytes = string.Join("\n", s.Bytes.Chunk(3).Select(row => string.Join(",", row.Select(b => $"${b:x2}"))));
            await File.WriteAllTextAsync(start + "-sprite.txt", $"{format.Name} sprite of {shown}, seed {made.Seed}\n{s.Text}\n\nbytes (3 per row):\n{bytes}\n", ct);
            return text + $"\nSprite ({format.Columns} x {format.Rows}, {format.Name}): {WorkspaceTools.Relative(start + "-sprite.png")} and {WorkspaceTools.Relative(start + "-sprite.txt")}.\n{s.Text}\n\n"
                + "Loose pixels are already gone. Use it as it is: change at most a few pixels where something is clearly wrong, never redraw it (a model that redrew it made it worse). Then write it in the project's own format.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"The picture was made ({made.Path}) but could not be written to {path}: {e.Message}";
        }
    }
}
