using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using WinAIMagic.Engine;
using WinAIMagic.Studio;
using WinAIMagic.Studio.Meetings;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App;

/// <summary>The page Opnames: the library, the recorder, and the work that makes a text and a report of a recording.</summary>
public sealed partial class AppState
{
    public MeetingStore Meetings { get; } = new();
    public MeetingRecorder Recorder { get; private set; } = null!;
    public MeetingWork MeetingWork { get; private set; } = null!;

    public CallOffers CallOffers { get; private set; } = null!;

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? recordTimer, offerTimer, soundTimer;

    /// <summary>The switch in the settings of Opnames: look which app uses the microphone, or stop looking.</summary>
    public void ApplyCallOffers()
    {
        if (Settings.MeetingsOffer) { offerTimer?.Start(); return; }
        offerTimer?.Stop();
        CallOffers.Forget();
    }

    private void DropOldSound()
    {
        try { Meetings.DropOldSound(Settings.MeetingsKeepSound, MeetingWork.IsBusy); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Error("Opnames", e.Message); }
    }
    /// <summary>Ten times a second while a recording runs: the time and the level.</summary>
    public event Action? RecordTick;

    private void SetUpMeetings()
    {
        Recorder = new MeetingRecorder(Meetings, () => TestUrl != null ? new StandInMicrophone() : new MeetingMicrophone(),
            () => Speech.Shared.Listening ? L("Je spreekt nu een vraag in. Stop dat eerst, dan kan de opname beginnen.") : null,
            others: a => TestUrl != null ? new StandInMicrophone(a?.Name ?? L("alle apps")) : new AppSoundInput(a),
            listening: () => TestUrl != null && AppSounds.StandIn == null ? [] : AppSounds.Listening());
        CallOffers = new CallOffers(Recorder, AppSounds.Listening);
        CallOffers.Changed += () =>
        {
            if (CallOffers.Offer is not { } o) Notifier.WithdrawCall();
            else if (o.Start) Notifier.AskCall(true, L($"{o.App.Name} gebruikt de microfoon"), L("Dit gesprek opnemen? Vertel het dan aan iedereen."));
            else Notifier.AskCall(false, L($"Is het gesprek in {o.App.Name} voorbij?"), L("De opname loopt nog."));
            Notify();
        };
        offerTimer = Ui.CreateTimer();
        offerTimer.Interval = TimeSpan.FromSeconds(3);
        offerTimer.Tick += (_, _) => Guarded(() => CallOffers.Look());
        // the sound that is older than the user wants to keep it; an app that stays open for weeks looks too
        _ = Task.Run(DropOldSound);
        soundTimer = Ui.CreateTimer();
        soundTimer.Interval = TimeSpan.FromHours(1);
        soundTimer.Tick += (_, _) => Task.Run(DropOldSound);
        soundTimer.Start();
        MeetingWork = new MeetingWork(Meetings, new MeetingEars(this)) { Writer = ct => OnUi(() => MeetingWriterAsync(ct)) };
        recordTimer = Ui.CreateTimer();
        recordTimer.Interval = TimeSpan.FromMilliseconds(100);
        recordTimer.Tick += (_, _) => Guarded(() => { Recorder.Tick(); RecordTick?.Invoke(); });
        Meetings.Changed += Notify;
        Recorder.Changed += () =>
        {
            if (Recorder.IsActive) recordTimer.Start(); else recordTimer.Stop();
            KeepAwakeForWork();
            Notify();
        };
        MeetingWork.Changed += () => { Ui.TryEnqueue(KeepAwakeForWork); Notify(); };
        Recorder.Finished = m =>
        {
            if (Settings.MeetingsAuto && MeetingModelsReady && MeetingCanWrite) MeetingWork.Process(m.Id);
        };
    }

    /// <summary>Speech to text and the voices are both downloaded.</summary>
    public bool MeetingModelsReady => SpeechEngine.ModelPath(Host.Store) != null && SpeechEngine.VoicePaths(Host.Store) != null;
    public bool MeetingCanWrite => EngineState.IsRunning || Host.CanStart;
    /// <summary>The language model works on a recording, or is being started for it.</summary>
    public bool MeetingUsesModel => MeetingWork.Now is { Step: >= MeetingWork.Step.Model };

    private void KeepAwakeForWork() => KeepAwake(tasksAwake);

    private void StopMeetings()
    {
        recordTimer?.Stop();
        offerTimer?.Stop();
        soundTimer?.Stop();
        Recorder.Stop(quitting: true);
        MeetingWork.CancelAll();
        // its programs end with it; a file half written is a .part
        try { MeetingWork.Settle().Wait(TimeSpan.FromSeconds(3)); } catch (AggregateException) { }
    }

    /// <summary>Everything of the engines is on the UI thread.</summary>
    private Task<T> OnUi<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Ui.TryEnqueue(async () =>
        {
            try { done.TrySetResult(await work()); }
            catch (OperationCanceledException) { done.TrySetCanceled(); }
            catch (Exception e) { done.TrySetException(e); }
        })) done.TrySetCanceled();
        return done.Task;
    }

    /// <summary>The app's own model for a recording, started when it does not run. Every question first checks that the engine is this PC's
    /// alone, and waits until the chat has its answer.</summary>
    public async Task<MeetingWriter> MeetingWriterAsync(CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(Host.Cluster.RpcArgument)) throw new MeetingPrivacy.Refusal(MeetingPrivacy.Reason.Cluster);
        if (!MeetingCanWrite) throw new MeetingException(L("Download eerst een model onder Modellen."));
        var (url, model) = await DocumentEngines.EndpointAsync(ModelRole.Heavy, ct);
        // the second engine takes a schema; of the main one that is not known: there the text alone asks for the shape
        bool shapes = TestUrl != null || Host.Engine is LlamaEngine;
        var owner = Guid.NewGuid();
        return new MeetingWriter(Host.ConversationContext ?? Chat.ContextLimit, async (system, user, most, schema, stop) =>
        {
            var gate = Chat.Gate(url);
            if (!await gate.AcquireAsync(owner, stop).ConfigureAwait(false)) throw new OperationCanceledException(stop);
            try
            {
                // the chat's conversation is saved and let go first: nothing of a recording is kept under its name
                await SlotKeeper.YieldTo(url).ConfigureAwait(false);
                MeetingPrivacy.Check(url, null, Host.Cluster.RpcArgument, (Host.Engine as EngineBase)?.Launched);
                var got = await LocalModel.CompleteAsync(url, model, system, user, maxTokens: most, temperature: 0.2, ct: stop,
                    json: shapes && schema != null ? (schema.Name, schema.Json) : null).ConfigureAwait(false);
                return new MeetingWriter.Answer(got.Text, got.CutOff, got.TokensPerSecond);
            }
            finally { gate.Release(owner); }
        });
    }
}

/// <summary>The default microphone at 48 kHz.</summary>
internal sealed class MeetingMicrophone : IMeetingInput
{
    private Microphone? mic;

    public string Name => Microphone.DefaultName ?? L("Microfoon");

    public void Start(MeetingSound onSound)
    {
        Stop();
        var m = new Microphone(MeetingAudio.Rate) { OnPiece = sound => onSound(sound) };
        if (m.Start() is int code)
        {
            m.Dispose();
            throw new MeetingException(Speech.MicrophoneProblem(code));
        }
        mic = m;
    }

    public void Stop()
    {
        mic?.Dispose();
        mic = null;
    }
}

/// <summary>With the fake engine: a tone that comes and goes, so a check of the screen never opens the real microphone, nor hears another app.</summary>
internal sealed class StandInMicrophone(string name = "Test") : IMeetingInput
{
    private Timer? timer;
    private int at;

    public string Name => name;

    public void Start(MeetingSound onSound)
    {
        const int piece = MeetingAudio.Rate / 10;
        timer = new Timer(_ =>
        {
            var sound = new short[piece];
            for (int i = 0; i < piece; i++, at++) sound[i] = (short)(Math.Sin(at * 0.03) * 20_000 * Math.Abs(Math.Sin(at / 40_000.0)));
            onSound(sound);
        }, null, 100, 100);
    }

    public void Stop()
    {
        timer?.Dispose();
        timer = null;
    }
}

/// <summary>Hears a recording: the speech engine for the words, two small models on the processor for who speaks.</summary>
internal sealed class MeetingEars(AppState app) : IMeetingEars
{
    private VoiceModels? voices;

    private static MeetingException NotThere => new(L("Download eerst de spraakmodellen."));

    public async Task<IReadOnlyList<HeardWord>> Words(string sound, string language, Action<double> progress, CancellationToken ct)
    {
        var store = app.Host.Store;
        var model = SpeechEngine.ModelPath(store) ?? throw NotThere;
        var (words, error) = await app.SpeechEngine.TranscribeWords(sound, Path.Combine(Path.GetDirectoryName(sound)!, "words.part"), model, SpeechEngine.VoicePaths(store)?.Speech, language,
            SystemInfo.Current(app.Host.Backend), app.Host.Backend, progress, ct);
        return words == null ? throw new MeetingException(error ?? L("De spraakherkenning lukte niet.")) : [.. words.Select(w => new HeardWord(w.Text, w.Start, w.End))];
    }

    public Task<IReadOnlyList<SpeakerTurn>> Turns(string sound, int? speakers, Action<double> progress, CancellationToken ct) => Task.Run(() =>
    {
        var paths = SpeechEngine.VoicePaths(app.Host.Store) ?? throw NotThere;
        try
        {
            voices ??= new VoiceModels(paths.Turns, paths.Voice, Math.Max(SystemInfo.Current(app.Host.Backend).PerformanceCores, 1));
            return new MeetingVoices(voices).Turns(sound, speakers, progress, ct);
        }
        catch (OnnxRuntimeException e) { throw new MeetingException(L($"De sprekers konden niet uit elkaar worden gehouden: {e.Message}")); }
    }, ct);

    public Task Rest()
    {
        voices?.Dispose();
        voices = null;
        return Task.CompletedTask;
    }
}

/// <summary>The two voice models in Windows' own model runtime, on the processor.</summary>
internal sealed class VoiceModels : IVoiceModels, IDisposable
{
    private readonly InferenceSession turns, voice;

    public VoiceModels(string turnsPath, string voicePath, int threads)
    {
        using var options = new SessionOptions { IntraOpNumThreads = threads, InterOpNumThreads = 1, LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
        turns = new InferenceSession(turnsPath, options);
        try { voice = new InferenceSession(voicePath, options); }
        catch { turns.Dispose(); throw; }
    }

    private static float[] Run(InferenceSession s, float[] data, int[] shape)
    {
        using var o = s.Run([NamedOnnxValue.CreateFromTensor(s.InputMetadata.Keys.First(), new DenseTensor<float>(data, shape))]);
        return [.. o[0].AsEnumerable<float>()];
    }

    public float[] Segment(float[] sound) => Run(turns, sound, [1, 1, sound.Length]);
    public float[] Embed(float[] features, int moments) => Run(voice, VoiceFeatures.Centred(features), [1, moments, VoiceFeatures.Bands]);

    public void Dispose()
    {
        turns.Dispose();
        voice.Dispose();
    }
}
