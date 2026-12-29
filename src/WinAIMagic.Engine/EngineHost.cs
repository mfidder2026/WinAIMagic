using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Engine;

/// <summary>Ties the engine's parts together: models, backend, memory plan, engine, live metrics, benchmarks, cluster. The engine
/// half of AppState. Events come on background threads; the UI marshals them itself.</summary>
public sealed class EngineHost : IDisposable
{
    public ModelStore Store { get; }
    public IGpuBackend Backend { get; private set; }
    public BackendChoice Choice { get; private set; }
    /// <summary>The NVIDIA engines the portable app downloads on a PC with such a card.</summary>
    public NvidiaPack NvidiaPack { get; } = new();
    public LiveMetrics Metrics { get; }
    public BenchmarkRunner Bench { get; }
    public ClusterController Cluster { get; }
    public SystemCheck Check { get; }

    /// <summary>The engine that runs or last ran; null before the first start.</summary>
    public IEngine? Engine { get; private set; }
    public GGUFIndex? Index { get; private set; }
    public string? IndexError { get; private set; }
    public SystemInfo System { get; private set; }

    /// <summary>The state, the plan or the engine changed.</summary>
    public event Action? Changed;
    /// <summary>The chosen model answers from now on (not for a measurement).</summary>
    public event Action? Loaded;

    /// <summary>For the tests: the app as another PC sees it.</summary>
    public SystemInfo? SimulatedSystem
    {
        get => simulated;
        set { simulated = value; RefreshSystem(); }
    }
    private SystemInfo? simulated;

    /// <summary>Tests: a fake process in place of the engine.</summary>
    internal Action<IEngine>? PrepareEngine { get; set; }

    public EngineHost(BackendChoice? choice = null, ModelStore? store = null, ClusterController? cluster = null)
    {
        Choice = choice ?? GpuDetection.Detect();
        Backend = Choice.Backend;
        System = SystemInfo.Current(Backend);
        Store = store ?? new ModelStore();
        Store.EngineOf = m => MemoryPlanner.EngineFor(m, System);
        Cluster = cluster ?? new ClusterController(Backend);
        Metrics = new LiveMetrics(() => Engine, Backend.Adapters.FirstOrDefault()?.Luid ?? 0, Backend.VramTotal);
        Bench = new BenchmarkRunner();
        Check = new SystemCheck();
        NvidiaPack.Changed += () => Check.UpdatePack(this);
        Store.Changed += () => Changed?.Invoke();
        Images.Changed += () => Changed?.Invoke();
        Images.OnRate = rate => Metrics.ImageRate = rate;
        Cluster.Changed += () => Changed?.Invoke();
        LoadIndex();
    }

    /// <summary>Call once at the app's start: leftovers of a forced quit go, downloads and pending work go on.</summary>
    public void OnAppStart()
    {
        EngineOrphans.Stop();
        Store.ResumeInterrupted();
    }

    public string SelectedModelId
    {
        get
        {
            var id = Settings.Shared.SelectedModelId;
            return Store.Catalog.Model(id) != null ? id : (MemoryPlanner.Recommended(Store.Catalog.Models, System) ?? Store.Catalog.Models.FirstOrDefault())?.Id ?? "";
        }
        set
        {
            Settings.Shared.SelectedModelId = value;
            LoadIndex();
            Changed?.Invoke();
        }
    }

    public ModelInfo? SelectedModel => Store.Catalog.Model(SelectedModelId) ?? Store.Catalog.Models.FirstOrDefault();

    /// <summary>Which engine runs the selected model here; null: none can (`Blocked` says why).</summary>
    public EngineKind? EngineForSelected => SelectedModel is { } m ? MemoryPlanner.EngineFor(m, System) : null;

    /// <summary>Skipping experts is a choice for GLM on the main engine only: the second engine has no such setting.</summary>
    public bool OffersSkipExperts(ModelInfo m) => m.Family == "glm" && MemoryPlanner.EngineFor(m, System) == EngineKind.Tiered;

    /// <summary>What this model skips when it starts now: off, light or strong.</summary>
    public string SkipExpertsFor(ModelInfo m) => OffersSkipExperts(m) ? Settings.Shared.SkipExperts : "off";

    /// <summary>Why the selected model cannot start on this PC, in words; there is no "too big".</summary>
    public string? Blocked => SelectedModel is { } m ? MemoryPlanner.Blocked(m, System) : null;

    /// <summary>The second engine can use a cluster, the main engine cannot: the cluster page says so and offers these.</summary>
    public IReadOnlyList<ModelInfo> ClusterModels => Store.Catalog.Models.Where(m => MemoryPlanner.EngineFor(m, System) == EngineKind.Llama).ToList();
    public bool ClusterApplies => EngineForSelected == EngineKind.Llama;

    /// <summary>Answers the Studio wants the engine to write at once; 1 for everything else. Takes effect at the next start.</summary>
    public int StudioSlots { get; set; } = 1;

    /// <summary>The Studio's second model and the answers it writes at once: a large card keeps room for it beside the team's.</summary>
    public (GGUFIndex Index, int Slots)? StudioBeside { get; set; }

    /// <summary>What the Studio gets of that with the selected model on this PC (MemoryPlanner.Team); null: one answer at a time.</summary>
    private (int Slots, int Context)? TeamOf(GGUFIndex index) => TeamOf(index, StudioSlots, StudioBeside);

    private (int Slots, int Context)? TeamOf(GGUFIndex index, int slots, (GGUFIndex Index, int Slots)? beside) =>
        slots <= 1 || Helpers.Count > 0 ? null
        : MemoryPlanner.Team(index, System, UseVision(index), EngineForSelected ?? EngineKind.Llama, slots,
                             beside is { } b ? MemoryPlanner.OnTheCard(b.Index, System, b.Slots) : 0);

    /// <summary>The context one conversation has: the whole, or an agent's part of it.</summary>
    public int? ConversationContext =>
        Engine is EngineBase { LastStart: { } running } e && e.State.IsActive ? running.Plan.ContextSize / Math.Max(1, running.Parallel)
        : Plan is not { } plan ? null : Index is { } index && TeamOf(index) is { } team ? team.Context : plan.ContextSize;

    /// <summary>Answers the running engine writes at once; 1 when none runs.</summary>
    public int Parallel => Engine is EngineBase { LastStart: { } running } e && e.State.IsActive ? Math.Max(1, running.Parallel) : 1;

    /// <summary>Would a start now give another number of answers at once than the engine that runs has?</summary>
    public bool NeedsRestartForStudio => Index is { } index && Engine?.State.IsActive == true && Parallel != (TeamOf(index)?.Slots ?? 1);

    private IReadOnlyList<ulong> Helpers => ClusterApplies ? Cluster.HelperBudgets : Array.Empty<ulong>();

    public MemoryPlan? Plan => TeamPlan(StudioSlots, StudioBeside);

    /// <summary>The plan of the selected model with a Studio team of `slots` on it and a second model beside it; 1: an ordinary chat.</summary>
    public MemoryPlan? TeamPlan(int slots, (GGUFIndex Index, int Slots)? beside) =>
        Index is not { } index || EngineForSelected is not EngineKind kind ? null
        : MemoryPlanner.Plan(index, System, ContextSize(index, slots, beside), UseVision(index), kind, Helpers);

    /// <summary>The plan's prediction for any model of the catalog before its files are here.</summary>
    public MemoryPlanner.Fit FitOf(ModelInfo model) => MemoryPlanner.FitFor(model, System);
    public ModelInfo? Recommended => MemoryPlanner.Recommended(Store.Catalog.Models, System);

    /// <summary>The chosen context, at most what the model was made for, and on a PC with little memory at most what leaves the
    /// model its room (a cluster gives this PC room, so there the setting decides).</summary>
    public int ContextSize(GGUFIndex index) => ContextSize(index, StudioSlots, StudioBeside);

    private int ContextSize(GGUFIndex index, int slots, (GGUFIndex Index, int Slots)? beside)
    {
        // the Studio's agents share one context in the engine
        if (TeamOf(index, slots, beside) is { } team) return team.Slots * team.Context;
        var kind = EngineForSelected ?? EngineKind.Llama;
        return MemoryPlanner.ContextSize(index, System, Settings.Shared.ContextSize, UseVision(index), kind, Helpers.Count > 0);
    }

    /// <summary>Vision when it is on and downloaded, unless it would leave the model too little room: then the model goes first.</summary>
    public bool UseVision(GGUFIndex index)
    {
        var kind = EngineForSelected ?? EngineKind.Llama;
        bool wanted = Settings.Shared.Vision && SelectedModel is { } m && Store.VisionPaths(m).Count > 0 && VisionPartReady(m);
        return MemoryPlanner.UseVision(index, System, wanted, kind, Helpers.Count > 0);
    }

    /// <summary>Beside the files, on the main engine: GLM's encoder, and for the others a tower their pack could take.</summary>
    private bool VisionPartReady(ModelInfo m) =>
        MemoryPlanner.EngineFor(m, System) != EngineKind.Tiered
        || (m.Family == "glm" ? File.Exists(TieredEngine.EncoderExe) : !PackBuilder.TowerRefused(m));

    /// <summary>Why the composer cannot take images now, in words; null when it can. A running engine answers for itself.</summary>
    public string? WhyNoImages
    {
        get
        {
            if (!Settings.Shared.Vision) return L("Afbeeldingen staan uit in de instellingen.");
            bool running = Engine?.State.IsRunning == true && Engine.Model != null;
            if (running && Engine!.Capabilities.Vision) return null;
            var m = running ? Engine!.Model : SelectedModel;
            if (m == null) return L("Dit model staat niet in de catalogus.");
            var files = Store.VisionStatus(m);
            if (files.Count == 0) return L($"{m.ShortName} kan op deze engine geen afbeeldingen lezen.");
            if (files.Any(f => !f.Complete))
            {
                ulong missing = files.Aggregate(0UL, (n, f) => n + (f.Expected > f.Have ? f.Expected - f.Have : 0));
                return L($"De afbeeldingsbestanden van {m.ShortName} ontbreken nog ({missing.GbShort()}). Download ze op de modelkaart.");
            }
            if (!VisionPartReady(m))
                return m.Family == "glm" ? L("De afbeeldingsencoder ontbreekt. Installeer WinAIMagic opnieuw.") : L($"Het pack van {m.ShortName} kon de afbeeldingsbestanden niet opnemen; zie het logboek.");
            if (m.Id == SelectedModelId && Index != null && !UseVision(Index))
                return L("Afbeeldingen blijven uit: ze zouden het model uit het geheugen duwen.");
            return running ? L("De engine draait zonder afbeeldingen. Start hem opnieuw; blijft dit zo, kijk dan in het logboek.") : null;
        }
    }

    public bool CanStart
    {
        get
        {
            var m = SelectedModel;
            // (a missing or out of date pack is no reason: StartEngine builds it first)
            return m != null && !buildingPack && !Images.Busy && Store.StatusOf(m.Id).IsComplete && Plan != null && Blocked == null;
        }
    }

    /// <summary>Why the selected model cannot start yet, in words; null when it can.</summary>
    public string? WhyNotStartable
    {
        get
        {
            var m = SelectedModel;
            if (m == null) return L("Dit model staat niet in de catalogus.");
            if (ModelStore.FolderMissing) return ModelStore.FolderMissingMessage;
            if (Blocked is { } blocked) return blocked;
            if (Images.Busy) return L("Er wordt een afbeelding gemaakt. Wacht tot die klaar is of stop hem.");
            if (!Store.StatusOf(m.Id).IsComplete) return L($"{m.Name} is nog niet helemaal gedownload.");
            if (Index == null) return IndexError ?? L($"De headers van {m.Name} zijn nog niet gelezen.");
            return buildingPack ? L($"Pack bouwen: {m.Name}") : null;
        }
    }

    /// <summary>A selected model whose pack is missing or out of date (a moved or renamed file): build it, with progress in the store.</summary>
    public Task<string?> BuildPack(CancellationToken ct = default) =>
        SelectedModel is { } m && EngineForSelected == EngineKind.Tiered ? Store.BuildPackIfNeeded(m, ct) : Task.FromResult<string?>(null);

    public void LoadIndex()
    {
        Store.Refresh();
        var m = SelectedModel;
        if (m == null || !Store.StatusOf(m.Id).HeadersAvailable)
        {
            Index = null;
            return;
        }
        try
        {
            Index = GGUFIndex.Load(Store.ShardPaths(m), m.Files.Select(f => f.Size).ToList());
            IndexError = null;
        }
        catch (Exception e) when (e is GGUFException or IOException or UnauthorizedAccessException)
        {
            Index = null;
            IndexError = e.Message;
        }
    }

    public void RefreshSystem()
    {
        // while an engine runs its own use counts as "others": keep the reading from before it started
        if (simulated != null) System = simulated;
        else if (Engine?.State.IsActive == true) System = SystemInfo.Current(Backend) with { VramFree = System.VramFree };
        else System = SystemInfo.Current(Backend);
        Changed?.Invoke();
    }

    private bool buildingPack;
    /// <summary>A pack is built, and the engine starts after it.</summary>
    public bool BuildingPack => buildingPack;

    /// <summary>The pack of a moved, renamed or new model is built first, with its progress on the model's card; then the engine starts.</summary>
    private async Task BuildPackThenStart()
    {
        buildingPack = true;
        Changed?.Invoke();
        string? error;
        try { error = await BuildPack(); }
        finally { buildingPack = false; }
        Changed?.Invoke();
        if (error == null) StartEngine();
    }

    /// <summary>`forImage`: the image being made needs the chat model first, to improve its description.</summary>
    public void StartEngine(bool forImage = false)
    {
        if (Index == null) LoadIndex();
        if (Engine?.State.IsActive == true || buildingPack || (Images.Busy && !forImage)) return;
        if (EngineForSelected == EngineKind.Tiered && SelectedModel is { } needing && PackBuilder.WhyNotReady(needing) != null)
        {
            _ = BuildPackThenStart();
            return;
        }
        if (simulated == null) RefreshSystem();
        var m = SelectedModel;
        var plan = Plan;
        if (m == null || Index == null || plan == null || EngineForSelected is not EngineKind kind) return;

        var previous = Engine;
        IEngine engine = kind == EngineKind.Tiered ? new TieredEngine() : new LlamaEngine();
        previous?.Dispose();
        PrepareEngine?.Invoke(engine);
        engine.StateChanged += state =>
        {
            Metrics.Fast = state.IsActive;
            Changed?.Invoke();
            // not during a measurement: it wants the engine for itself
            if (state.IsRunning && Bench.Running == null) Loaded?.Invoke();
        };
        engine.Changed += () => Changed?.Invoke();
        Engine = engine;
        var vision = plan.Vision ? Store.VisionPaths(m) : Array.Empty<string>();
        // a helper that does not answer would make the start wait for minutes: it stays out, and the cluster says why
        string? rpc = null;
        if (ClusterApplies && Cluster.Active.Count > 0)
        {
            Cluster.CheckBeforeStart();
            rpc = Cluster.RpcArgument;
            plan = Plan ?? plan;
        }
        engine.Start(new EngineStart(m, Store.ShardPaths(m), plan, Backend)
        {
            Vision = vision.FirstOrDefault(),
            VisionVocab = vision.ElementAtOrDefault(1),
            Draft = Store.DraftPath(m),
            Rpc = rpc,
            Parallel = kind == EngineKind.Llama && rpc == null ? TeamOf(Index)?.Slots ?? 1 : 1,
        });
        if (rpc != null)
        {
            ulong model = m.Memory ?? m.TotalSize;
            ulong local = System.VramTotal + System.RamTotal / 2;
            _ = Cluster.WatchTransfer(() => engine.State.Status == EngineStatus.Starting, ClusterController.ExpectedTransfer(model, Cluster.HelperBudgets, local));
        }
    }

    public void StopEngine() => Engine?.Stop();

    // MARK: - images

    /// <summary>What makes images. Next to a chat model there is rarely room, so an engine that runs stops first.</summary>
    public ImageMaker Images { get; } = new();
    /// <summary>The model that makes images: chosen under Modellen, else the first.</summary>
    public ModelInfo? ImageModel => Store.Catalog.Images.FirstOrDefault(m => m.Id == Settings.Shared.ImageModel) ?? Store.Catalog.Images.FirstOrDefault();

    /// <summary>The plan for this size on this PC, for the page.</summary>
    public ImagePlan ImagePlanFor(ImageSize size) => ImagePlanner.For(size, System);

    /// <summary>One image; on return `Images` says what came of it. `busy`: what else keeps the memory, in words (the documents module); null: nothing.</summary>
    public Task<ImageResult?> MakeImage(string prompt, ImageSize size, Func<Task<string?>>? busy = null, long? seed = null, bool measuring = false,
                                        Func<Action<string>, Task<(string Prompt, IReadOnlyList<ImageSource> Sources)>>? improve = null)
    {
        var m = ImageModel;
        var files = m == null ? Array.Empty<string>() : Store.ShardPaths(m);
        return Images.Make(prompt, size, System, Backend, files, seed, async () =>
        {
            if (m == null || !Store.StatusOf(m.Id).IsComplete) return L("De bestanden voor afbeeldingen zijn er nog niet helemaal.");
            if (!measuring && Bench.Running != null) return L("Er loopt een meting. Wacht tot die klaar is.");
            if (busy != null && await busy() is { } why) return why;
            if (Engine is { } engine && engine.State.IsActive)
            {
                // the engine says it is done a moment after an answer came in, such as the improved description
                bool busyNow = (await engine.PollActivity())?.Busy == true;
                for (int i = 0; i < 8 && busyNow && improve != null; i++)
                {
                    await Task.Delay(500);
                    busyNow = (await engine.PollActivity())?.Busy == true;
                }
                if (busyNow) return L("De engine werkt aan een antwoord. Wacht tot dat klaar is of stop het.");
                // the heavy model shares the card with the image: it always makes room
                Images.Step(L($"{engine.Model?.ShortName ?? L("Het chatmodel")} stopt om ruimte te maken voor de afbeelding"));
                await engine.StopAndWait();
                if (simulated == null) RefreshSystem();
            }
            return null;
        }, improve, m?.ShortName ?? "");
    }

    /// <summary>The chosen chat model could start now: downloaded, planned, nothing in the way but an image.</summary>
    public bool ChatModelReady => SelectedModel is { } m && !buildingPack && Store.StatusOf(m.Id).IsComplete && Plan != null && Blocked == null;

    /// <summary>Switch to another model: stops the engine first when it runs a different one.</summary>
    /// <summary>"Start dit model", the first half: this model becomes the chosen one, and another one that runs or loads stops first.
    /// False: this one runs or loads already, and nothing changes. The caller then starts the engine.</summary>
    public async Task<bool> Choose(string id)
    {
        bool active = Engine?.State.IsActive == true;
        if (active && Engine?.Model?.Id == id) return false;
        if (active && Engine != null) await Engine.StopAndWait();
        SelectedModelId = id;
        return true;
    }

    public async Task Select(string id)
    {
        bool wasActive = Engine?.State.IsActive == true;
        bool other = Engine?.Model?.Id != id;
        if (wasActive && other && Engine != null) await Engine.StopAndWait();
        SelectedModelId = id;
        if (wasActive && other && CanStart) StartEngine();
    }

    /// <summary>The model folder changes: only with the engine stopped; see ModelFolderMover. On return null, or what went wrong.</summary>
    public async Task<string?> MoveModels(string to, Action<ulong, ulong>? progress = null, CancellationToken ct = default)
    {
        if (Store.Downloading.Count > 0) return L("Er loopt nog een download. Pauzeer die eerst.");
        var error = await ModelFolderMover.Run(to, Engine?.State.IsActive == true, progress, ct);
        LoadIndex();
        RefreshSystem();
        return error;
    }

    public void Dispose()
    {
        Engine?.Dispose();
        Metrics.Dispose();
        Cluster.Dispose();
        Store.Dispose();
    }
}
