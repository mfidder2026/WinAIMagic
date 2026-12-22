using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using WinAIMagic.Engine;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App;

/// <summary>The engines of the Studio's team. The team works on the app's own engine, with room for several answers at once where the PC
/// has it (MemoryPlanner.Team). The second model runs beside it on port + 2, only on this PC: on the card when it fits there too, else on
/// the processor (MemoryPlanner.Second). The agents' pictures are made beside both, when there is memory for that.</summary>
internal sealed class StudioEngines : IStudioHost, IDisposable
{
    private readonly AppState app;
    private readonly IGpuBackend processor = new CpuBackend(new BackendProbe());
    private readonly SemaphoreSlim one = new(1, 1), drawing = new(1, 1);
    private readonly Dictionary<string, GGUFIndex> indexes = [];
    private LlamaEngine? second;
    private SecondPlan? secondPlan;
    private int secondWanted;

    public StudioEngines(AppState app)
    {
        this.app = app;
        Host.Metrics.StudioSecond.Engine = () => second;
    }

    private EngineHost Host => app.Host;

    /// <summary>The engine of the second model when it was ever started.</summary>
    public LlamaEngine? Second => second;

    // MARK: - the models

    public string TeamModel => Host.SelectedModel?.Name ?? "";
    public Uri TeamUrl => app.BaseUrl;
    public string? ReviewModel => Review?.Name;
    public string? ImageModel => Drawer?.Name;

    /// <summary>The second model: chosen in the Studio, downloaded, not the team's own, and one the second engine runs.</summary>
    public ModelInfo? Review => Settings.Shared.StudioReviewModel is { Length: > 0 } id && Host.Store.Catalog.Model(id) is { } m && CanBeSecond(m) ? m : null;

    private bool CanBeSecond(ModelInfo m) => m.Id != Host.SelectedModelId && m.Tier?.Llama != false && Host.Store.StatusOf(m.Id).IsComplete;

    /// <summary>The image model the agents draw with, once all its files are there.</summary>
    public ModelInfo? Drawer => Host.ImageModel is { } m && Host.Store.StatusOf(m.Id).IsComplete ? m : null;

    /// <summary>What a picture of an agent needs in RAM; kept free beside the second model when there is an image model.</summary>
    private ulong DrawingRoom => Drawer == null ? 0 : ImagePlanner.DecoderBytes(Picture) + 2_500_000_000;
    private static readonly ImageSize Picture = new(512, 512);

    /// <summary>The downloaded models that fit beside the team's on this PC, for the choice in the Studio. Reads headers: not on the UI thread.</summary>
    public IReadOnlyList<ModelInfo> ReviewChoices(int slots)
    {
        var fits = new List<ModelInfo>();
        foreach (var m in Host.Store.Catalog.Models.Where(CanBeSecond))
        {
            try
            {
                var index = IndexOf(m);
                if (Host.TeamPlan(TeamStudio.Slots, (index, slots)) is { } team && MemoryPlanner.Second(index, Host.System, team, slots, DrawingRoom) != null) fits.Add(m);
            }
            catch (Exception e) when (e is GGUFException or IOException or UnauthorizedAccessException) { AppLog.Error("Studio", $"{m.Name}: {e.Message}"); }
        }
        return fits;
    }

    private GGUFIndex IndexOf(ModelInfo m)
    {
        lock (indexes)
            return indexes.TryGetValue(m.Id, out var known) ? known : indexes[m.Id] = GGUFIndex.Load(Host.Store.ShardPaths(m), [.. m.Files.Select(f => f.Size)]);
    }

    // MARK: - starting them

    public async Task PrepareTeamAsync(int slots, int reviewSlots, CancellationToken ct)
    {
        if (app.TestUrl != null) return;
        await one.WaitAsync(ct);
        try
        {
            if (Host.SelectedModel is not { } m || !Host.Store.StatusOf(m.Id).IsComplete) throw new StudioException(L("Download eerst een model onder Modellen."));
            try { Host.StudioBeside = Review is { } r ? (await Task.Run(() => IndexOf(r), ct), reviewSlots) : null; }
            catch (Exception e) when (e is GGUFException or IOException or UnauthorizedAccessException) { Host.StudioBeside = null; }
            Host.StudioSlots = slots;
            if (Host.Engine is { State.IsActive: true } running && (running.Model?.Id != m.Id || Host.NeedsRestartForStudio))
            {
                // an answer in another conversation would break off
                if (app.Chat.Busy) throw new StudioException(L("De engine werkt aan een antwoord. Wacht tot dat klaar is of stop het."));
                await running.StopAndWait();
            }
            if (Host.Engine?.State.IsActive != true)
            {
                if (Host.WhyNotStartable is { } why) throw new StudioException(why);
                await app.StartEngineTask();
            }
            await Running(() => Host.Engine, ct);
        }
        finally { one.Release(); }
    }

    public async Task<(Uri Url, ChatClient.RunEngine Engine)> PrepareReviewAsync(int slots, CancellationToken ct)
    {
        var m = Review ?? throw new StudioException(L("Download eerst een model onder Modellen."));
        if (app.TestUrl is { } test) return (test, new ChatClient.RunEngine(m.Name, m.Family, false, MemoryPlanner.AgentContext));
        await one.WaitAsync(ct);
        try
        {
            if (second is not { State.IsActive: true } || second.Model?.Id != m.Id || secondWanted != slots) await StartSecond(m, slots, ct);
            await Running(() => second, ct);
            return (second!.BaseUrl, new ChatClient.RunEngine(m.Name, m.Family, false, secondPlan!.Context));
        }
        finally { one.Release(); }
    }

    private async Task StartSecond(ModelInfo m, int slots, CancellationToken ct)
    {
        if (second is { State.IsActive: true } old) await old.StopAndWait();
        // what is left beside the team's model, as that was planned: the reading of the card is from before it started
        var team = Host.Engine is EngineBase { LastStart: { } start } e && e.State.IsActive ? start.Plan : Host.Plan;
        SecondPlan? plan;
        try { plan = team == null ? null : await Task.Run(() => MemoryPlanner.Second(IndexOf(m), Host.System, team, slots, DrawingRoom), ct); }
        catch (Exception x) when (x is GGUFException or IOException or UnauthorizedAccessException) { throw new StudioException($"{m.Name}: {x.Message}"); }
        if (plan == null) throw new StudioException(L($"{m.Name} past niet meer naast {Host.SelectedModel?.Name ?? ""}. Kies onder Studio een kleiner tweede model, of geen."));
        var engine = new LlamaEngine(Settings.Shared.Port + 2, Paths.EngineStudioLog);
        engine.StateChanged += state =>
        {
            Host.Metrics.StudioSecond.Active = second?.State.IsActive == true;
            app.Notify();
        };
        engine.Changed += app.Notify;
        second?.Dispose();
        (second, secondPlan, secondWanted) = (engine, plan, slots);
        app.Chat.Gate(engine.BaseUrl).Capacity = plan.Slots;
        engine.Start(new EngineStart(m, Host.Store.ShardPaths(m), plan.Plan, plan.OnCard ? Host.Backend : processor) { Parallel = plan.Slots });
    }

    private async Task Running(Func<IEngine?> engine, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var waited = DateTime.UtcNow - started;
            var state = engine()?.State ?? EngineState.Stopped;
            if (state.IsRunning) return;
            // a model's pack may be built first: until that is done the state is the old one
            if (!Host.BuildingPack)
            {
                if (state.Status == EngineStatus.Failed) throw new StudioException(state.Message);
                if (state.Status is EngineStatus.Stopped or EngineStatus.Stopping && waited > TimeSpan.FromSeconds(30)) throw new StudioException(L("De engine is gestopt."));
                if (waited > TimeSpan.FromMinutes(30)) throw new StudioException(L("Het model startte niet binnen 30 minuten."));
            }
            await Task.Delay(300, ct);
        }
    }

    public void TeamFinished()
    {
        Host.StudioSlots = 1;
        Host.StudioBeside = null;
    }

    /// <summary>The second model leaves memory; nothing when it does not run.</summary>
    public void StopSecond() => second?.Stop();
    public Task StopSecondAndWait() => second is { State.IsActive: true } e ? e.StopAndWait() : Task.CompletedTask;

    // MARK: - drawing

    public async Task<StudioDrawing> DrawAsync(string prompt, long? seed, CancellationToken ct)
    {
        // an agent waits its turn, and for an image the user makes
        if (!await drawing.WaitAsync(TimeSpan.FromMinutes(10), ct)) throw new StudioException(BusyDrawing);
        try
        {
            var images = Host.Images;
            var limit = DateTime.UtcNow + TimeSpan.FromMinutes(10);
            while (true)
            {
                while (images.Busy)
                {
                    if (DateTime.UtcNow > limit) throw new StudioException(BusyDrawing);
                    await Task.Delay(500, ct);
                }
                var model = Drawer ?? throw new StudioException("The image model's files are not all there. Make the graphics by hand.");
                // the engines go on, so the card is only what is free there now
                var pc = await Task.Run(() => ImagePlanner.Beside(SystemInfo.Current(Host.Backend)), ct);
                ulong need = ImagePlanner.RamNeeded(ImagePlanner.For(Picture, pc)), free = SystemInfo.AvailableMemory();
                if (free < need)
                    throw new StudioException($"The image model has no room beside the team's models now: {free.GbShort()} of memory is free and it needs {need.GbShort()}. Make the graphics by hand, or say in your report what is still to be drawn.");
                ImageResult? made;
                using (ct.Register(images.Stop))
                    made = await images.Make(prompt, Picture, pc, Host.Backend, Host.Store.ShardPaths(model), seed, drawer: model.ShortName);
                ct.ThrowIfCancellationRequested();
                if (made != null) return new StudioDrawing(made.Path, made.Seed, made.Seconds);
                // someone else's image began first
                if (images.Busy) continue;
                throw new StudioException("The picture was not made" + (images.Error is { } why ? ": " + why : "; it was stopped."));
            }
        }
        finally { drawing.Release(); }
    }

    private const string BusyDrawing = "The image model is busy with other pictures. Try again later, or go on with the rest of your task first.";

    public void Dispose() => second?.Dispose();
}
