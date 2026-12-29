using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

/// <summary>What turns sound into words and turns; the tests give their own.</summary>
public interface IMeetingEars
{
    Task<IReadOnlyList<HeardWord>> Words(string sound, string language, Action<double> progress, CancellationToken ct);
    /// <param name="speakers">How many people took part, when the user said so.</param>
    Task<IReadOnlyList<SpeakerTurn>> Turns(string sound, int? speakers, Action<double> progress, CancellationToken ct);
    /// <summary>Gives the memory back.</summary>
    Task Rest();
}

/// <summary>The work after a recording, one meeting at a time, away from the screen. Each step leaves a file, so work that was broken off goes
/// on where it was: the words (words.json), the speakers and the paragraphs (transcript.json), then the report (report.json).</summary>
public sealed class MeetingWork(MeetingStore store, IMeetingEars ears)
{
    public enum Step { Words, Speakers, Saving, Model, Notes, Report }
    /// <param name="Part">0…1 within the step; null while a model loads.</param>
    public sealed record State(Guid Id, Step Step, double? Part = null);
    /// <param name="Others">What the others said, in an online conversation.</param>
    internal sealed record Heard(string Language, IReadOnlyList<HeardWord> Words, IReadOnlyList<HeardWord>? Others = null);

    private readonly object gate = new();
    private readonly List<Guid> queue = [];
    /// <summary>Who gets a report too, and not only a text.</summary>
    private readonly HashSet<Guid> wantsReport = [];
    private State? now;
    private Task? job;
    private CancellationTokenSource? stop;
    private int finished;

    /// <summary>Something changed in the queue or the work. On any thread.</summary>
    public event Action? Changed;
    /// <summary>Starts the language model, or says why a conversation may not go there. Asked for only when the user wants a report.</summary>
    public Func<CancellationToken, Task<MeetingWriter>>? Writer { get; set; }

    public State? Now { get { lock (gate) return now; } }
    /// <summary>Goes up when a meeting's files changed here: an open page reads them again.</summary>
    public int Finished { get { lock (gate) return finished; } }
    public bool Busy { get { lock (gate) return now != null || queue.Count > 0; } }
    public bool IsBusy(Guid id) { lock (gate) return now?.Id == id || queue.Contains(id); }

    /// <summary>What is being done to this meeting, for the page and the list.</summary>
    public string Text(Guid id) => Now is { } n && n.Id == id
        ? n.Step switch
        {
            Step.Words => L("Spraak wordt tekst…"),
            Step.Speakers => L("Sprekers uit elkaar houden…"),
            Step.Saving => L("Geluid verkleinen…"),
            Step.Model => L("Taalmodel starten…"),
            Step.Notes => L("Het gesprek lezen…"),
            _ => L("Verslag schrijven…"),
        }
        : L("Wacht op een ander gesprek");

    /// <summary>A text only.</summary>
    /// <param name="again">Also the words are made anew.</param>
    public void Transcribe(Guid id, bool again = false) => Add(id, report: false, again);

    /// <summary>What is still missing: the text, and then the report. This starts the language model.</summary>
    public void Process(Guid id) => Add(id, report: true, again: false);

    private void Add(Guid id, bool report, bool again)
    {
        lock (gate)
        {
            if (IsBusy(id) || store[id] is not { } m || m.Stage == MeetingStage.Recording) return;
            if (store.Audio(id) == null && (again || store.Transcript(id) == null)) return;
            if (again)
                foreach (var name in new[] { MeetingStore.WordsName, MeetingStore.TranscriptName })
                    try { File.Delete(store.FileOf(id, name)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (report) wantsReport.Add(id); else wantsReport.Remove(id);
            queue.Add(id);
            job ??= Task.Run(Run);
        }
        store.Update(id, x => x.Problem = null);
        Changed?.Invoke();
    }

    public void Cancel(Guid id)
    {
        lock (gate)
        {
            queue.Remove(id);
            if (now?.Id == id) stop?.Cancel();
        }
        Changed?.Invoke();
    }

    /// <summary>Everything stops: the app closes.</summary>
    public void CancelAll()
    {
        lock (gate) { queue.Clear(); stop?.Cancel(); }
    }

    /// <summary>The work that is under way; the tests and a delete wait for it.</summary>
    public Task Settle() { lock (gate) return job ?? Task.CompletedTask; }

    private void Set(State state)
    {
        lock (gate) now = state;
        Changed?.Invoke();
    }

    private async Task Run()
    {
        while (true)
        {
            Guid id = default;
            CancellationTokenSource? mine = null;
            lock (gate)
            {
                if (queue.Count > 0)
                {
                    id = queue[0];
                    queue.RemoveAt(0);
                    stop = mine = new CancellationTokenSource();
                    now = new State(id, Step.Words);
                }
            }
            if (mine == null)
            {
                // the memory is for the language model, not for a model that is done
                try { await ears.Rest().ConfigureAwait(false); }
                catch (Exception e) { AppLog.Error("Opnames", e.Message); }
                lock (gate)
                {
                    if (queue.Count > 0) continue;
                    job = null;
                }
                Changed?.Invoke();
                return;
            }
            Changed?.Invoke();
            var started = DateTime.UtcNow;
            try
            {
                await Make(id, mine.Token).ConfigureAwait(false);
                AppLog.Info("Opnames", $"{id} processed in {(int)(DateTime.UtcNow - started).TotalSeconds} s");
            }
            catch (Exception e)
            {
                if (e is not OperationCanceledException && !mine.IsCancellationRequested)
                {
                    store.Update(id, m => m.Problem = e.Message);
                    AppLog.Error("Opnames", $"{id}: failed at {Now?.Step}: {e.GetType().Name}");
                }
            }
            lock (gate)
            {
                stop = null;
                now = null;
                finished++;
            }
            mine.Dispose();
            store.DropOldSound(Settings.Shared.MeetingsKeepSound, IsBusy);
            Changed?.Invoke();
        }
    }

    private Action<double> Tell(Guid id, Step step) => part =>
    {
        lock (gate)
        {
            if (now?.Id != id || now.Step != step) return;
            now = now with { Part = Math.Clamp(part, 0, 1) };
        }
        Changed?.Invoke();
    };

    private async Task Make(Guid id, CancellationToken ct)
    {
        bool wanted;
        lock (gate) wanted = wantsReport.Contains(id);
        if (!wanted || store.Transcript(id) == null) await Listen(id, ct).ConfigureAwait(false);
        if (!wanted || store[id] is not { } m || store.Transcript(id) is not { } t) return;
        // the speech models make room for the language model
        await ears.Rest().ConfigureAwait(false);
        Set(new State(id, Step.Model));
        var model = await (Writer ?? throw new MeetingException(L("Download eerst een model onder Modellen.")))(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        Set(new State(id, Step.Report));
        var reporter = new MeetingReporter(model, (part, of) => Set(new State(id, part < of ? Step.Notes : Step.Report, part < of ? (double)part / of : null)));
        var report = await reporter.Write(m, t, store.Read<MeetingReporter.Notes>(id, MeetingStore.NotesName), notes => store.Write(notes, id, MeetingStore.NotesName), ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (store.Report(id) is { } old) report = report.Keeping(old);
        // a name given to a speaker meanwhile
        if (store.Transcript(id) is { } latest)
            foreach (var s in t.Speakers.Where(s => latest.Speakers.Exists(x => x.Id == s.Id))) report.Rename(t.Name(s.Id), latest.Name(s.Id));
        store.Write(report, id, MeetingStore.ReportName);
        try { File.Delete(store.FileOf(id, MeetingStore.NotesName)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        store.Update(id, x =>
        {
            x.Stage = MeetingStage.Reported;
            x.Problem = null;
            // a title the app made up from the date gives way to what it was about
            if (x.Title == MeetingStore.TitleOf(x.Date) && report.Title.Length > 0) x.Title = report.Title;
        });
    }

    private async Task Listen(Guid id, CancellationToken ct)
    {
        if (store[id] is not { } m || store.Audio(id) is not { } sound) return;
        var language = m.Language ?? AppLanguages.Current.Code();
        // the models hear one channel at 16 kHz; that copy goes when they are done
        string plain = store.FileOf(id, "hear.part.wav"), others = store.FileOf(id, "hear.others.part.wav");
        var second = store.Others(id);
        var tell = Tell(id, Step.Words);
        try
        {
            await MeetingAudio.ToPlain(sound, plain, ct).ConfigureAwait(false);
            if (second != null) await MeetingAudio.ToPlain(second, others, ct).ConfigureAwait(false);
            var heard = store.Read<Heard>(id, MeetingStore.WordsName);
            if (heard?.Language != language)
            {
                heard = new Heard(language, await ears.Words(plain, language, part => tell(second == null ? part : part / 2), ct).ConfigureAwait(false));
                ct.ThrowIfCancellationRequested();
                store.Write(heard, id, MeetingStore.WordsName);
            }
            if (second != null && heard.Others == null)
            {
                heard = heard with { Others = await ears.Words(others, language, part => tell(0.5 + part / 2), ct).ConfigureAwait(false) };
                ct.ThrowIfCancellationRequested();
                store.Write(heard, id, MeetingStore.WordsName);
            }
            IReadOnlyList<HeardWord> theirs = second == null ? [] : heard.Others ?? [];
            if (heard.Words.Count + theirs.Count == 0) throw new MeetingException(L("Er is geen spraak gevonden in deze opname."));
            Set(new State(id, Step.Speakers));
            MeetingTranscript text;
            var levels = MeetingAudio.Levels(plain);
            if (second == null)
            {
                var turns = m.People == 1 ? [] : await ears.Turns(plain, m.People, Tell(id, Step.Speakers), ct).ConfigureAwait(false);
                text = new MeetingTranscript(heard.Words, turns, language, alone: m.People == 1);
            }
            else
            {
                var turns = m.People == 1 || theirs.Count == 0 ? [] : await ears.Turns(others, m.People, Tell(id, Step.Speakers), ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                var mine = MeetingEcho.Own(heard.Words, theirs);
                var near = m.Crowd == true && mine.Count > 0 ? await ears.Turns(plain, null, Tell(id, Step.Speakers), ct).ConfigureAwait(false) : null;
                text = new MeetingTranscript(mine, near, theirs, turns, language, alone: m.People == 1);
                // on one track only when the other says nothing there either: what the others play is no speech missed, and loudspeakers
                // make the microphone hear it
                levels = [.. MeetingAudio.Both(levels, MeetingAudio.Levels(others))];
            }
            ct.ThrowIfCancellationRequested();
            var missed = MeetingAudio.Unheard(levels, [.. heard.Words.Concat(theirs).OrderBy(w => w.Start)]);
            text.Unheard = missed.Count == 0 ? null : missed;
            store.Write(text, id, MeetingStore.TranscriptName);
            store.Update(id, x => { x.Stage = store.Report(id) == null ? MeetingStage.Transcribed : MeetingStage.Reported; x.Problem = null; });
        }
        finally
        {
            foreach (var f in new[] { plain, others }) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        Set(new State(id, Step.Saving));
        await store.KeepSmall(id, ct).ConfigureAwait(false);
    }
}
