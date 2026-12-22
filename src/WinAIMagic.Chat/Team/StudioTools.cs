using System.Text.Json.Nodes;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat;

/// <summary>The director's tools: hand work to an agent, and wait for their reports.</summary>
public static class StudioTools
{
    public const string Start = "start_agent", Wait = "wait_for_agents", Stop = "stop_agent", Check = "set_check", Choose = "choose_attempt",
        Lesson = "add_lesson", Draw = "draw_image";
    public static readonly IReadOnlySet<string> Names = new HashSet<string> { Start, Wait, Stop, Check, Choose, Lesson, Draw };
    /// <summary>What every agent has, not only the director.</summary>
    public static readonly IReadOnlySet<string> AgentNames = new HashSet<string> { Lesson, Draw };

    /// <summary>The tools of this run.</summary>
    public static IEnumerable<JsonObject> For(StudioRun run) =>
        run.IsLead ? Definitions : run.ImageModel != null ? [LessonDefinition, DrawDefinition] : [LessonDefinition];

    private static JsonObject Prop(string type, string description) => new() { ["type"] = type, ["description"] = description };
    private static JsonObject Strings(string description) => new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = description };

    private static JsonObject Function(string name, string description, JsonObject properties, params string[] required) => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["parameters"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = new JsonArray([.. required.Select(r => (JsonNode?)r)]),
            },
        },
    };

    /// <summary>draw_image, for the agents when an image model is there: it draws, and for a sprite the harness turns the picture into a
    /// grid that the agent uses.</summary>
    public static JsonObject DrawDefinition => Function(Draw,
        "Draw a picture with the image model (FLUX). For a sprite, pass sprite: the picture is also turned into a sprite grid of that format (cropped, fitted, the nearest palette colours), saved beside it as <name>-sprite.png (the sprite as the C64 shows it) and <name>-sprite.txt (the grid, its colours and its 63 bytes), and the grid comes back to you. The image model draws far better than you can by hand, and loose pixels are already removed: use the grid as it is and change at most a few pixels where something is clearly wrong (look at both pictures with view_image if you can); never redraw it. Not good enough: draw again with another seed. Then write it in the project's own format. Describe one object in English, its colours and its pose; for more frames of one figure, keep the description the same and change only the pose.",
        new JsonObject
        {
            ["description"] = Prop("string", "What to draw, in English: one object, e.g. 'a small knight with a red cape and a silver helmet, seen from the side, walking'."),
            ["path"] = Prop("string", "Where the picture goes in the project folder, a .png, e.g. gfx/hero-walk1.png."),
            ["sprite"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("c64-multicolor", "c64-hires"), ["description"] = "Optional: also make a sprite of it. c64-multicolor: 12 x 21 double-wide pixels, 3 colours; c64-hires: 24 x 21, 1 colour." },
            ["seed"] = Prop("integer", "Optional: the same seed and description give the same picture; another seed another one."),
        }, "description", "path");

    /// <summary>add_lesson, for every role.</summary>
    public static JsonObject LessonDefinition => Function(Lesson,
        "Write down a lesson for the team: a mistake you or another agent made and how to avoid it, in one or two sentences that make sense without this conversation (e.g. 'lda HEART_CHAR without # reads zero page, not the character: write lda #HEART_CHAR'). Every agent started later gets the lessons with its task. Only real lessons from this project, no plans or reports.",
        new JsonObject
        {
            ["lesson"] = Prop("string", "The lesson."),
            ["all_projects"] = Prop("boolean", "true: it holds for every project of this kind, not only this one (a tool, a language rule)."),
        }, "lesson");

    public static IReadOnlyList<JsonObject> Definitions =>
    [
        Function(Start,
            "Give an agent of your team a task. It works on its own in the project folder, at the same time as other agents, and does not see this conversation: write everything it needs in the task (what to make, which files, what the design says, the findings to fix). Returns at once with the agent's name; use wait_for_agents for its report. A free agent of the same role that worked before gets the task (it keeps what it knows), so the team stays small; pass fresh for a new one with an empty memory; that only replaces an agent that was stopped or ended on an error, a free agent that finished well still gets the task. Two agents of one role at the same time are two agents.",
            new JsonObject
            {
                ["role"] = Prop("string", "The role from your team list, e.g. programmeur."),
                ["task"] = Prop("string", "The complete task for the agent."),
                ["agent"] = Prop("string", "Optional: the name of an agent that worked before (e.g. programmeur-1), to continue it."),
                ["fresh"] = Prop("boolean", "Optional: true for a new agent with an empty memory, when the free one of this role was stopped or ended on an error. A free agent that finished well gets the task anyway."),
                ["files"] = Strings("Optional: the files this agent may write, as patterns relative to the project folder (* matches anything, also /), e.g. [\"engine/overworld/*\", \"main.asm\"]. Without it the role's own list holds. Agents working at the same time get different files."),
                ["attempts"] = Prop("integer", "Optional, 2 or 3: let that many agents try the same task at the same time, each in its own copy of the project (a git worktree) and the second on the other model. The harness runs the check on each when they are done; then keep the best with choose_attempt. Use it for a hard step or one that failed before. Needs everything committed."),
            }, "role", "task"),
        Function(Wait,
            "Wait until agents are done and get their reports (their last answer). Without names: all agents that are still working. After 20 minutes it returns anyway with what the agents that still work are doing, so you can decide: wait again, or stop_agent and give the work to a new agent with a smaller task.",
            new JsonObject { ["agents"] = Strings("Optional: the names to wait for.") }),
        Function(Stop,
            "Stop an agent that is stuck (going round in circles, or working far longer than its task needs). Its files stay as they are; check them with git diff before you give the work to another agent.",
            new JsonObject { ["agent"] = Prop("string", "The agent's name, e.g. programmeur-1.") }, "agent"),
        Function(Check,
            "Set the project's fixed check: one PowerShell command, run in the project folder, that exits with 0 when the work holds (the build, or the build and the tests, e.g. .\\build.ps1; if ($LASTEXITCODE -eq 0) { .\\test.ps1 }). The harness runs it after every agent that changed files and puts the result beside its report, and runs it on every attempt. Set it as soon as the project builds; change it when the tests grow.",
            new JsonObject { ["command"] = Prop("string", "The command.") }, "command"),
        Function(Choose,
            "Keep one attempt: its work is merged into the project folder (a git merge) and the other attempts of that step are dropped. Choose the one whose check passed; when more passed, the smaller and clearer change, or let the reviewer compare them first.",
            new JsonObject { ["agent"] = Prop("string", "The attempt's name, e.g. programmeur-3b.") }, "agent"),
        LessonDefinition,
    ];

    public static string Label(ToolCall call)
    {
        var a = WorkspaceTools.Args(call);
        string Arg(string key) => WorkspaceTools.Str(a, key) ?? "";
        static string Short(string s) => TextLimit.Prefix(s.Replace("\r", "").Replace('\n', ' '), 80);
        switch (call.Name)
        {
            case Start: return L($"Agent {(Arg("agent").Length > 0 ? Arg("agent") : Arg("role"))}: {Short(Arg("task"))}");
            case Stop: return L($"Stop {Arg("agent")}");
            case Check: return L($"Controle instellen: {Arg("command")}");
            case Choose: return L($"Poging kiezen: {Arg("agent")}");
            case Lesson: return L($"Les: {Short(Arg("lesson"))}");
            case Draw: return L($"Tekenen: {Short(Arg("description"))}");
        }
        var names = NamesIn(a, "agents");
        return names.Count == 0 ? L("Wachten op de agents") : L($"Wachten op {string.Join(", ", names)}");
    }

    /// <summary>A list of strings, also when the model wrote one string with commas.</summary>
    public static List<string> NamesIn(JsonObject a, string key) => a[key] switch
    {
        JsonArray list => [.. list.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "").Where(s => s.Length > 0)],
        JsonValue v when v.TryGetValue<string>(out var s) => [.. s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
        _ => [],
    };

    /// <summary>A number, also when the model wrote it as text.</summary>
    public static int? Number(JsonObject a, string key) =>
        WorkspaceTools.Int(a, key) ?? (int.TryParse(WorkspaceTools.Str(a, key), out var n) ? n : null);

    public static bool Flag(JsonObject a, string key) =>
        a[key] is JsonValue v && (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<string>(out var s) && s == "true");
}
