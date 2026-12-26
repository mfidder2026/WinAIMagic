using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

/// <summary>The text and the report of one open recording: read once, saved with every change. For the UI thread.</summary>
public sealed class MeetingDoc
{
    private readonly MeetingStore store;
    private readonly List<MeetingQuestion> answers = [];
    private CancellationTokenSource? question;

    public Guid Id { get; }
    /// <summary>The day of the recording: "vrijdag" is counted from it.</summary>
    public DateTime Date { get; }
    public MeetingTranscript? Transcript { get; private set; }
    public MeetingReport? Report { get; private set; }
    public string? Problem { get; set; }
    /// <summary>Questions about it and the answers, as long as the page is open.</summary>
    public IReadOnlyList<MeetingQuestion> Answers => answers;
    public bool Asking => question != null;
    public string? AskProblem { get; private set; }

    /// <summary>The text changed; the report changed; the questions changed.</summary>
    public event Action? TranscriptChanged, ReportChanged, Asked;

    public MeetingDoc(Guid id, MeetingStore store)
    {
        Id = id;
        this.store = store;
        Date = store[id]?.Date ?? DateTime.Now;
        Transcript = store.Transcript(id);
        Report = store.Report(id);
    }

    public void Load()
    {
        Transcript = store.Transcript(Id);
        Report = store.Report(Id);
        TranscriptChanged?.Invoke();
        ReportChanged?.Invoke();
    }

    private bool Write<T>(T value, string name)
    {
        try { store.Write(value, Id, name); Problem = null; return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Problem = L($"De wijziging is niet bewaard: {e.Message}");
            return false;
        }
    }

    /// <summary>A change in the report by the user.</summary>
    public void Edit(Action<MeetingReport> how)
    {
        if (Report is not { } old) return;
        var r = MeetingJson.Copy(old);
        how(r);
        if (MeetingJson.Same(r, old)) return;
        r.Revision++;
        if (Write(r, MeetingStore.ReportName)) Report = r;
        ReportChanged?.Invoke();
    }

    public void Change(Action<MeetingTranscript> how)
    {
        if (Transcript is not { } old) return;
        var t = MeetingJson.Copy(old);
        how(t);
        if (MeetingJson.Same(t, old)) return;
        if (Write(t, MeetingStore.TranscriptName)) Transcript = t;
        TranscriptChanged?.Invoke();
    }

    /// <summary>A speaker's name goes into the report too, which is no reason to make it again.</summary>
    public void Rename(string speaker, string name)
    {
        if (Transcript is not { } before) return;
        Change(t => t.Rename(speaker, name));
        if (Transcript is not { } after || after.Revision == before.Revision) return;
        Edit(r =>
        {
            r.Rename(before.Name(speaker), after.Name(speaker));
            if (r.Transcript == before.Revision) r.Transcript = after.Revision;
        });
    }

    public async Task Ask(string text, Func<CancellationToken, Task<MeetingWriter>> writer)
    {
        if (Asking || Transcript is not { } t) return;
        using var stop = question = new CancellationTokenSource();
        AskProblem = null;
        Asked?.Invoke();
        try { answers.Add(await MeetingQuestion.Ask(text, t, Report, await writer(stop.Token), stop.Token)); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception e) { AskProblem = e.Message; }
        question = null;
        Asked?.Invoke();
    }

    public void StopAsking() => question?.Cancel();
}
