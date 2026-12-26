using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat;

public sealed record Attachment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Filename { get; set; } = "";
    /// <summary>JPEG, already scaled down for the vision tower.</summary>
    public byte[] Jpeg { get; set; } = [];
}

public sealed record ToolCall(string Id, string Name, string Arguments);

public sealed record Source(string Title, string Url);

/// <summary>One step of the agent loop that the user sees: "Zoeken: …", "Pagina lezen: …".</summary>
public sealed record ToolActivity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Label { get; set; } = "";
    public bool Done { get; set; }
    /// <summary>What the tool returned (shortened), shown when the user opens the step.</summary>
    public string? Output { get; set; }
    /// <summary>Small copies of the pictures the step made (an emulator screenshot), so the user can watch along.</summary>
    public List<Attachment>? Images { get; set; }
    public bool? Denied { get; set; }
    /// <summary>What the step changed in the work folder; it can be put back from the chat (FileSnapshots).</summary>
    public FileChange? Change { get; set; }
    /// <summary>Why the step has no snapshot to put back.</summary>
    public string? NoSnapshot { get; set; }
}

public enum ChatRole { System, User, Assistant, Tool }

public sealed class ChatMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public ChatRole Role { get; set; }
    public string Text { get; set; } = "";
    public string Reasoning { get; set; } = "";
    public List<Attachment> Attachments { get; set; } = [];
    public List<ToolCall> ToolCalls { get; set; } = [];
    public string? ToolCallId { get; set; }
    public List<ToolActivity> Activities { get; set; } = [];
    public List<Source> Sources { get; set; } = [];
    public double? TokensPerSecond { get; set; }
    public double? PromptTokensPerSecond { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset Date { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Sent by the app, not the user: the model stopped before its work was done and is told to go on.</summary>
    public bool? Automatic { get; set; }
    /// <summary>The answer stopped at its token limit: the model gets only its start and end back, not the whole monologue.</summary>
    public bool? CutOff { get; set; }
    /// <summary>A picture the model looked at that an older version (up to 1.14.12) sent as a line of text: it stays text, so what
    /// the engine already read of the conversation does not change (Conversation.KeepLooksAsSent).</summary>
    public bool? LookAsText { get; set; }
    /// <summary>A long tool result far back in a full conversation: the model gets only its start and end back
    /// (ChatClient.TrimOldResults), so the conversation fits again without a summary.</summary>
    public bool? Trimmed { get; set; }
    /// <summary>While the model writes a tool call: what it prepares ("Schrijft bestand demo.bas · 1.240 tekens"). Not saved.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? Preparing { get; set; }

    /// <summary>Assistant turns that only carry tool calls, and the tool results, are kept for the model but folded in the UI.</summary>
    [JsonIgnore]
    public bool IsHidden => Role == ChatRole.Tool || Role == ChatRole.System
        || (Role == ChatRole.Assistant && Text.Length == 0 && ToolCalls.Count > 0 && Activities.Count == 0);

    /// <summary>As it is now, for the file: lists of its own, so the answer can go on while it is written.</summary>
    internal ChatMessage Copy()
    {
        var m = (ChatMessage)MemberwiseClone();
        m.Attachments = [.. Attachments];
        m.ToolCalls = [.. ToolCalls];
        m.Activities = [.. Activities.Select(a => a with { Images = a.Images == null ? null : [.. a.Images] })];
        m.Sources = [.. Sources];
        return m;
    }
}

public sealed class Conversation : IJsonOnDeserializing
{
    public const string DefaultTitle = "Nieuw gesprek";

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = DefaultTitle;
    public List<ChatMessage> Messages { get; set; } = [];
    /// <summary>The folder the model works in for this conversation (files and commands); null = none.</summary>
    public string? Workspace { get; set; }
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Tokens the conversation took in the model's context at the last answer (prompt and answer).</summary>
    public int? ContextTokens { get; set; }
    /// <summary>Compacted: a summary of the messages up to and including SummaryUpTo, sent instead of them.</summary>
    public string? Summary { get; set; }
    public Guid? SummaryUpTo { get; set; }
    /// <summary>Connectors whose tools the model loaded in this conversation (use_connector); they stay in its requests.</summary>
    public List<string>? Connectors { get; set; }
    /// <summary>The model's list of steps for a larger piece of work (task_list), shown above the composer.</summary>
    public List<WorkStep>? Steps { get; set; }
    /// <summary>The scheduled task this conversation is a run of (Taken), if any.</summary>
    public Guid? Task { get; set; }
    /// <summary>Not in the sidebar: a heartbeat check that had nothing to report is removed, one that has stays under Taken.</summary>
    public bool? Hidden { get; set; }
    /// <summary>The Telegram account this conversation talks with (Instellingen → Telegram), if any.</summary>
    public long? Telegram { get; set; }
    /// <summary>From the shared chat page (Instellingen → Delen): the browser that made it (a random id it keeps), so each colleague
    /// sees only their own conversations.</summary>
    public string? Web { get; set; }
    /// <summary>The Studio: the role this conversation plays ("regisseur" for the director), and for an agent the director's
    /// conversation and the agent's name (programmeur-1).</summary>
    public string? StudioRole { get; set; }
    public Guid? StudioLead { get; set; }
    public string? StudioAgent { get; set; }
    /// <summary>What the director let this agent write (patterns in the project folder); null: its role's own list.</summary>
    public List<string>? StudioWrites { get; set; }
    /// <summary>An attempt (one of two or three at one step, StudioAttempts): its git branch; its worktree is Workspace.</summary>
    public string? StudioAttempt { get; set; }
    /// <summary>What became of an attempt: "chosen" (merged into the project) or "dropped".</summary>
    public string? StudioOutcome { get; set; }
    /// <summary>The project's fixed check (the director's conversation): a command the harness runs after each agent.</summary>
    public string? StudioCheck { get; set; }
    /// <summary>The project is finished: the director's last answer ended with its own word for it. A new question clears it.</summary>
    public bool? StudioDone { get; set; }
    /// <summary>The notes (WINAIMAGIC.md, general and per folder) and the skill list as they were when this conversation began:
    /// its system prompt stays the same, so the engine reuses what it read (and a saved state still fits). "" is no file.
    /// A change counts for new conversations, and for this one after its summary.</summary>
    public Dictionary<string, string>? Notes { get; set; }
    /// <summary>Every picture the model looks at stays a picture. null: a conversation of a version up to 1.14.12, which sent only
    /// the last 3 as pictures and the older ones as text.</summary>
    public bool? LooksKept { get; set; } = true;
    /// <summary>The model's earlier thinking goes back with each earlier answer (Qwen: its template keeps it, as the model was
    /// trained). null: a conversation of a version up to 1.14.13, which sent empty thinking; it stays so, or the first question after
    /// the update would make the engine read the whole conversation again.</summary>
    public bool? ThinkingKept { get; set; } = true;

    // a saved conversation without these fields is one of an older version: not the default of a new one
    void IJsonOnDeserializing.OnDeserializing()
    {
        LooksKept = null;
        ThinkingKept = null;
    }

    /// <summary>A conversation of an older version keeps sending its older looks as text, as that version last did: otherwise the
    /// first question after the update would read the whole conversation again (Qwen3.6 on the Mac, 149K tokens: 11 minutes). New
    /// looks stay pictures.</summary>
    public void KeepLooksAsSent()
    {
        if (LooksKept != null) return;
        var looks = Messages.Where(m => m.Automatic == true && m.Attachments.Count > 0).ToList();
        foreach (var m in looks.Take(Math.Max(0, looks.Count - 3))) m.LookAsText = true;
        LooksKept = true;
    }

    /// <summary>As it is now, for the file.</summary>
    internal Conversation Copy()
    {
        var c = (Conversation)MemberwiseClone();
        c.Messages = [.. Messages.Select(m => m.Copy())];
        c.Connectors = Connectors == null ? null : [.. Connectors];
        c.Steps = Steps == null ? null : [.. Steps];
        c.StudioWrites = StudioWrites == null ? null : [.. StudioWrites];
        c.Notes = Notes == null ? null : new(Notes);
        return c;
    }

    /// <summary>The title in the chosen language while it is still the default.</summary>
    [JsonIgnore]
    public string DisplayTitle => Title == DefaultTitle ? LKey(DefaultTitle) : Title;

    /// <summary>The messages that still go to the model (after the summary).</summary>
    [JsonIgnore]
    public List<ChatMessage> Unsummarized
    {
        get
        {
            int i = SummaryUpTo is { } last ? Messages.FindIndex(m => m.Id == last) : -1;
            return i < 0 ? [.. Messages] : Messages.GetRange(i + 1, Messages.Count - i - 1);
        }
    }
}

/// <summary>JSON of the conversations file and of the requests to the engine.</summary>
public static class ChatJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
}

/// <summary>Conversations saved as one JSON file in the app data folder.</summary>
public sealed class ConversationStore
{
    private readonly object gate = new();
    private bool saveBlocked;

    public List<Conversation> Conversations { get; set; } = [];
    public Guid? Selection { get; set; }
    /// <summary>The file could not be read: it is kept as .bad and this says so to the user.</summary>
    public string? LoadProblem { get; private set; }
    /// <summary>A conversation changed (its id), or the list did (null). On the thread that made the change.</summary>
    public event Action<Guid?>? Changed;

    /// <summary>The index the user searches with; what it finds comes from SearchSources.</summary>
    public ConversationSearch Search { get; } = new(Path.ChangeExtension(Paths.ConversationsFile, ".search.sqlite"));

    public IReadOnlyList<ConversationSearch.Source> SearchSources()
    {
        lock (gate) return [.. Conversations.Select(ConversationSearch.Source.Of).OfType<ConversationSearch.Source>()];
    }

    public ConversationStore()
    {
        Load();
        if (Conversations.Count == 0) Conversations = [new Conversation()];
        StartInLastFolder();
        Selection = Conversations[0].Id;
    }

    private void Load()
    {
        var file = Paths.ConversationsFile;
        if (!File.Exists(file)) return;
        try
        {
            var list = JsonSerializer.Deserialize<List<Conversation>>(File.ReadAllBytes(file), ChatJson.Options)
                ?? throw new JsonException("null");
            Conversations = [.. list.OrderByDescending(c => c.Updated)];
            foreach (var c in Conversations) c.KeepLooksAsSent();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // never overwrite what could not be read: it may be repaired by hand
            var bad = KeptFile.PutAside(file);
            saveBlocked = bad == null;
            LoadProblem = ChatTexts.ConversationsUnreadable(bad ?? file);
        }
    }

    public Conversation? Current => Selection is { } id ? Find(id) : null;

    public Conversation? Find(Guid id)
    {
        lock (gate) return Conversations.FirstOrDefault(c => c.Id == id);
    }

    /// <summary>A new chat starts in the folder chosen last; it can be changed per chat.</summary>
    private void StartInLastFolder()
    {
        if (Conversations.Count == 0) return;
        var first = Conversations[0];
        if (!IsFresh(first) || first.Workspace != null || Settings.Shared.Workspace.Length == 0) return;
        first.Workspace = Settings.Shared.Workspace;
    }

    /// <summary>Still empty and the user's own. A colleague's empty conversation from the chat page must not become the user's new one, and
    /// above all not get the user's folder.</summary>
    private static bool IsFresh(Conversation c) => c is { Messages.Count: 0, Web: null, Telegram: null, Task: null };

    public void NewConversation()
    {
        lock (gate)
        {
            if (Conversations.Count == 0 || !IsFresh(Conversations[0])) Conversations.Insert(0, new Conversation());
            StartInLastFolder();
            Selection = Conversations[0].Id;
        }
        Changed?.Invoke(null);
    }

    /// <summary>A conversation the app makes itself (a task's run, a heartbeat check), at the top of the list.</summary>
    public void Insert(Conversation c)
    {
        lock (gate) Conversations.Insert(0, c);
        Changed?.Invoke(null);
    }

    /// <summary>Right below another one: a Studio's agents under their director.</summary>
    public void InsertAfter(Conversation c, Guid above)
    {
        lock (gate) Conversations.Insert(Conversations.FindIndex(x => x.Id == above) + 1, c);
        Changed?.Invoke(null);
    }

    /// <summary>The conversations that fit, in the order of the list; runs on other threads may add to the list meanwhile.</summary>
    public IReadOnlyList<Conversation> Where(Func<Conversation, bool> fits)
    {
        lock (gate) return [.. Conversations.Where(fits)];
    }

    /// <summary>A conversation and, when it is a Studio's director, its agents: what Delete takes away.</summary>
    public IReadOnlyList<Guid> Team(Guid id) => [.. Where(c => c.Id == id || c.StudioLead == id).Select(c => c.Id)];

    public void Delete(Guid id)
    {
        List<Guid> gone;
        lock (gate)
        {
            // a Studio's agents are listed under their director only: they go with it
            gone = [.. Conversations.Where(c => c.Id == id || c.StudioLead == id).Select(c => c.Id)];
            Conversations.RemoveAll(c => gone.Contains(c.Id));
            if (Conversations.Count == 0) Conversations = [new Conversation()];
            StartInLastFolder();
            if (Selection is { } now && gone.Contains(now)) Selection = Conversations[0].Id;
        }
        // what the engine had read of it goes too, and the server a command of it left running
        foreach (var one in gone)
        {
            SlotKeeper.ForgetAll(one);
            BackgroundPrograms.Stop(one);
            ChatDraft.Forget(one);
        }
        Task.Run(() => { foreach (var one in gone) Search.Remove(one); });
        Save();
        Changed?.Invoke(null);
    }

    /// <summary>A change nothing on screen shows (the notes a conversation began with): no event, so it may come from any
    /// thread, and it goes to disk with the next save.</summary>
    public void Remember(Guid id, Action<Conversation> change)
    {
        lock (gate)
        {
            if (Conversations.FirstOrDefault(x => x.Id == id) is { } c) change(c);
        }
    }

    public void Update(Guid id, Action<Conversation> change)
    {
        lock (gate)
        {
            var c = Conversations.FirstOrDefault(x => x.Id == id);
            if (c == null) return;
            change(c);
            c.Updated = DateTimeOffset.UtcNow;
        }
        Changed?.Invoke(id);
    }

    /// <summary>Saves on a thread of its own: with long conversations making the file took long enough to hold up the window. What is
    /// saved is the list as it is now; of several saves close together the newest is written.</summary>
    public void Save()
    {
        lock (gate)
        {
            lastSaved = DateTime.UtcNow;
            if (saveBlocked) return;
            waiting = (Paths.ConversationsFile, [.. Conversations.Select(c => c.Copy())]);
            if (writing) return;
            writing = true;
        }
        _ = Task.Run(WriteWaiting);
    }

    /// <summary>Saves and waits until it is on the disk: when the app closes.</summary>
    public void SaveNow()
    {
        Save();
        WaitForDisk();
    }

    /// <summary>Until what was saved so far is written (or could not be).</summary>
    public void WaitForDisk()
    {
        lock (gate) while (writing) Monitor.Wait(gate);
    }

    private (string File, List<Conversation> List)? waiting;
    private bool writing;

    /// <summary>The conversations could not be written (a full disk): the chat shows it until a save works again.</summary>
    public string? SaveProblem { get; private set; }

    private void WriteWaiting()
    {
        while (true)
        {
            (string File, List<Conversation> List) next;
            lock (gate)
            {
                if (waiting is not { } w)
                {
                    writing = false;
                    Monitor.PulseAll(gate);
                    return;
                }
                (next, waiting) = (w, null);
            }
            string? problem = null;
            try { AtomicFile.Write(next.File, JsonSerializer.SerializeToUtf8Bytes(next.List, ChatJson.Options)); }
            catch (Exception e)
            {
                // nothing may end this loop: whoever waits for the disk would wait for good
                problem = L($"De gesprekken konden niet worden bewaard: {e.Message}");
            }
            if (problem == SaveProblem) continue;
            if (problem != null) AppLog.Error("gesprekken", problem);
            SaveProblem = problem;
            Changed?.Invoke(null);
        }
    }

    private DateTime lastSaved = DateTime.MinValue;
    /// <summary>A long answer saves on the way at most this often.</summary>
    public static TimeSpan SaveEvery { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>What an answer did so far, while it goes on: an answer can run for hours, and the conversation was written only at
    /// its end (on the Mac the Terminator intro kept two hours of steps in memory only, lost if the app had been killed).</summary>
    public void SaveOnTheWay()
    {
        lock (gate) if (DateTime.UtcNow - lastSaved < SaveEvery) return;
        Save();
    }
}
