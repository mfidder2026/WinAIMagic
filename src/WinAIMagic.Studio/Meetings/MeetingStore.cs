using System.Text.Json;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

/// <summary>The recordings on disk: a folder each, with meeting.json and the sound. The files are the truth. They stand in the app's own
/// data folder, which other users of the PC cannot open, and which Windows' file history leaves out. Safe from any thread.</summary>
public sealed class MeetingStore : IDisposable
{
    public const string RecordingName = "recording.wav", OthersName = "others.wav", MeetingName = "meeting.json", WordsName = "words.json", TranscriptName = "transcript.json",
        NotesName = "notes.json", ReportName = "report.json";

    private readonly object gate = new();
    private List<Meeting> meetings = [];
    private Guid? live;

    public string Root { get; }
    public string Index { get; }
    /// <summary>Finds words in texts and reports; an index of its own, apart from the chats.</summary>
    internal ConversationSearch Search { get; }
    /// <summary>A recording was added, changed or deleted. On any thread.</summary>
    public event Action? Changed;

    public MeetingStore(string? root = null)
    {
        Root = root ?? Paths.Meetings;
        Index = Path.Combine(Root, Path.GetFileName(Paths.MeetingsIndex));
        Close();
        Search = new ConversationSearch(Index);
        Load();
    }

    /// <summary>The folder is there, and Windows keeps the model's commands behind the fence from reading in it (IntegrityLabel.Close).</summary>
    private void Close()
    {
        try
        {
            Directory.CreateDirectory(Root);
            if (IntegrityLabel.Close(Root) is var error and not 0) AppLog.Error("Opnames", $"the folder could not be closed to commands: {error}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Error("Opnames", e.Message); }
    }

    /// <summary>The recording being made now; its folder is not a leftover of a crash.</summary>
    public Guid? Live
    {
        get { lock (gate) return live; }
        set { lock (gate) live = value; }
    }

    /// <summary>The newest first.</summary>
    public IReadOnlyList<Meeting> Meetings { get { lock (gate) return [.. meetings]; } }

    public Meeting? this[Guid id] { get { lock (gate) return meetings.Find(m => m.Id == id); } }

    // MARK: - files

    public string Folder(Guid id) => Path.Combine(Root, id.ToString("D").ToUpperInvariant());
    public string FileOf(Guid id, string name) => Path.Combine(Folder(id), name);

    /// <summary>The sound: the recording as it was made, or what was kept or brought in (audio.m4a, audio.mp3 …).</summary>
    public string? Audio(Guid id)
    {
        var own = FileOf(id, RecordingName);
        if (File.Exists(own)) return own;
        try { return Directory.EnumerateFiles(Folder(id)).FirstOrDefault(f => Path.GetFileNameWithoutExtension(f) == "audio"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The sound of the others in an online conversation, when there is any.</summary>
    public string? Others(Guid id) => new[] { OthersName, "others.m4a" }.Select(n => FileOf(id, n)).FirstOrDefault(File.Exists);

    /// <summary>Whole or not at all.</summary>
    internal static void Put(string file, string text)
    {
        var part = file + ".part";
        File.WriteAllText(part, text);
        File.Move(part, file, overwrite: true);
    }

    private void Load()
    {
        var found = new List<Meeting>();
        if (Directory.Exists(Root))
            foreach (var dir in Directory.EnumerateDirectories(Root))
            {
                if (!Guid.TryParse(Path.GetFileName(dir), out var id)) continue;
                var file = Path.Combine(dir, MeetingName);
                try
                {
                    if (File.Exists(file) && MeetingJson.Read<Meeting>(File.ReadAllText(file)) is { } m)
                    {
                        found.Add(m with { Id = id });
                        continue;
                    }
                }
                catch (Exception e) when (e is JsonException or FormatException or NotSupportedException) { }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // another program holds the file: it is not broken
                    AppLog.Error("Opnames", $"{id}: {e.Message}");
                    continue;
                }
                // the sound is there and its page cannot be read: the sound is what counts, and the page is kept aside
                if (Audio(id) == null) continue;
                try { if (File.Exists(file)) File.Move(file, Path.Combine(dir, "meeting.bad.json"), overwrite: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                var made = Directory.GetCreationTime(dir);
                found.Add(new Meeting { Id = id, Title = TitleOf(made), Date = made, Stage = MeetingStage.Recording });
            }
        lock (gate) meetings = [.. found.OrderByDescending(m => m.Date)];
    }

    /// <summary>The title a recording gets until it has one of its own.</summary>
    public static string TitleOf(DateTime date) => L($"Gesprek van {MeetingText.LongDay(date) + " " + date.ToString("HH:mm", MeetingText.Culture)}");

    // MARK: - the text

    public T? Read<T>(Guid id, string name) where T : class
    {
        try { return MeetingJson.Read<T>(File.ReadAllText(FileOf(id, name))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException) { return null; }
    }

    /// <summary>Not when the meeting was deleted meanwhile: its folder would come back.</summary>
    public void Write<T>(T value, Guid id, string name)
    {
        lock (gate)
        {
            if (!meetings.Exists(m => m.Id == id)) throw new OperationCanceledException();
            Put(FileOf(id, name), MeetingJson.Text(value));
        }
    }

    public MeetingTranscript? Transcript(Guid id) => Read<MeetingTranscript>(id, TranscriptName);
    public MeetingReport? Report(Guid id) => Read<MeetingReport>(id, ReportName);

    /// <summary>The recording becomes a small file and the large one goes, once the small one is whole. Only after the text is made:
    /// that hears the original.</summary>
    public async Task KeepSmall(Guid id, CancellationToken ct = default)
    {
        await KeepSmall(id, RecordingName, "audio", ct).ConfigureAwait(false);
        await KeepSmall(id, OthersName, "others", ct).ConfigureAwait(false);
    }

    private async Task KeepSmall(Guid id, string large, string small, CancellationToken ct)
    {
        string from = FileOf(id, large), part = FileOf(id, small + ".part.m4a"), to = FileOf(id, small + ".m4a");
        if (this[id] == null || id == Live || !File.Exists(from)) return;
        try
        {
            await MeetingAudio.Compress(from, part, ct).ConfigureAwait(false);
            lock (gate)
            {
                if (!meetings.Exists(m => m.Id == id)) return;
                File.Move(part, to, overwrite: true);
            }
            // a player that was just closed lets go of the large file a moment later
            for (int i = 0; ; i++)
            {
                try { File.Delete(from); break; }
                catch (IOException) when (i < 20) { await Task.Delay(250, ct).ConfigureAwait(false); }
            }
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            try { File.Delete(part); } catch (Exception d) when (d is IOException or UnauthorizedAccessException) { }
            if (e is OperationCanceledException) throw;
            // (also when the player holds the large file: it is played as it is, and goes the next time)
            AppLog.Error("Opnames", $"{id}: the small sound file was not made or the recording could not go: {e.Message}");
        }
    }

    // MARK: - changes

    /// <summary>Saves it on disk first; what cannot be saved is not shown as if it were.</summary>
    public void Save(Meeting m)
    {
        lock (gate)
        {
            Directory.CreateDirectory(Folder(m.Id));
            Put(FileOf(m.Id, MeetingName), MeetingJson.Text(m));
            meetings = [.. meetings.Where(x => x.Id != m.Id).Append(m).OrderByDescending(x => x.Date)];
        }
        Changed?.Invoke();
    }

    public void Update(Guid id, Action<Meeting> change)
    {
        lock (gate)
        {
            if (meetings.Find(m => m.Id == id) is not { } old) return;
            var m = old with { };
            change(m);
            if (m == old) return;
            try { Save(m); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Error("Opnames", $"saving {id} failed: {e.Message}"); }
        }
    }

    public void Rename(Guid id, string title)
    {
        var t = title.Trim();
        if (t.Length > 0) Update(id, m => m.Title = t);
    }

    /// <summary>Everything of it goes: sound, text, report, picture and its place in the index.</summary>
    public void Delete(Guid id)
    {
        lock (gate)
        {
            if (id == live) return;
            if (Directory.Exists(Folder(id))) Directory.Delete(Folder(id), recursive: true);
            meetings = [.. meetings.Where(m => m.Id != id)];
        }
        _ = Task.Run(() => Search.Remove(id));
        AppLog.Info("Opnames", $"{id} deleted");
        Changed?.Invoke();
    }

    /// <summary>Titles that hold every word typed.</summary>
    public static IReadOnlyList<Meeting> Matching(string typed, IReadOnlyList<Meeting> all)
    {
        var words = MeetingText.Bare(typed).Pieces();
        return words.Length == 0 ? all : [.. all.Where(m => { var t = MeetingText.Bare(m.Title); return words.All(w => t.Contains(w, StringComparison.Ordinal)); })];
    }

    // MARK: - recovery

    /// <summary>Recordings that were never closed: the app or the PC stopped in the middle.</summary>
    public IReadOnlyList<Meeting> Interrupted { get { lock (gate) return [.. meetings.Where(m => m.Stage == MeetingStage.Recording && m.Id != live)]; } }

    /// <summary>What was recorded up to the stop becomes a normal recording.</summary>
    public async Task Recover(Guid id)
    {
        if (Audio(id) is not { } file || id == Live) return;
        var (seconds, peaks) = await Task.Run(async () =>
        {
            MeetingAudio.Close(file);
            var (length, drawn) = await MeetingAudio.LengthAndPeaks(file).ConfigureAwait(false);
            if (Others(id) is not { } second) return (length, drawn);
            MeetingAudio.Close(second);
            if (MeetingAudio.Silent(second)) { File.Delete(second); return (length, drawn); }
            var (its, more) = await MeetingAudio.LengthAndPeaks(second).ConfigureAwait(false);
            return (Math.Max(length ?? 0, its ?? 0), MeetingAudio.Both(drawn, more));
        }).ConfigureAwait(false);
        Update(id, m => { m.Stage = MeetingStage.Recorded; m.Duration = seconds ?? 0; m.Peaks = peaks; });
        AppLog.Info("Opnames", $"{id} recovered, {(int)(seconds ?? 0)} s");
    }

    // MARK: - bringing a file in

    /// <summary>What Windows itself can read on every PC.</summary>
    public static readonly IReadOnlySet<string> Importable = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".m4a", ".mp3", ".wav", ".flac", ".aac", ".wma" };

    public async Task<Meeting> BringIn(string source)
    {
        var kind = Path.GetExtension(source).ToLowerInvariant();
        if (!Importable.Contains(kind)) throw new MeetingException(L("Dit soort bestand kan niet: kies m4a, mp3 of wav."));
        // when it was made: a copy has a new creation time and keeps when it was last written
        DateTime made = File.GetCreationTime(source), written = File.GetLastWriteTime(source);
        var m = new Meeting { Title = Path.GetFileNameWithoutExtension(source), Date = made < written ? made : written, Imported = true };
        var dir = Folder(m.Id);
        try
        {
            await Task.Run(async () =>
            {
                Directory.CreateDirectory(dir);
                var target = Path.Combine(dir, "audio" + kind);
                File.Copy(source, target);
                File.SetAttributes(target, FileAttributes.Normal);
                var (seconds, peaks) = await MeetingAudio.LengthAndPeaks(target).ConfigureAwait(false);
                if (seconds is not > 0) throw new MeetingException(L("Dit bestand heeft geen geluid dat Windows kan lezen."));
                m.Duration = seconds.Value;
                m.Peaks = peaks;
                Save(m);
            }).ConfigureAwait(false);
        }
        catch
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
        AppLog.Info("Opnames", $"{m.Id} brought in, {(int)m.Duration} s");
        return m;
    }

    // MARK: - searching what was said and written

    /// <summary>A place in a recording that holds the words typed.</summary>
    /// <param name="Segment">The paragraph; null: it is in the report.</param>
    /// <param name="Snippet">The words found stand between \u0002 and \u0003.</param>
    public sealed record Hit(int? Segment, string Snippet);

    /// <summary>The index wants an id per text: the number of the paragraph is in it.</summary>
    internal static Guid Place(int? segment) => Guid.Parse($"00000000-0000-{(segment == null ? 2 : 1):0000}-0000-{segment ?? 0:000000000000}");
    internal static int? SegmentOf(Guid place)
    {
        var p = place.ToString("D").Split('-');
        return p[2] == "0001" && int.TryParse(p[4], out int n) ? n : null;
    }

    /// <summary>Read only when the index asks for it: only what changed since the last search comes from the disk.</summary>
    private sealed class Later(Func<List<(Guid Message, bool Mine, string Text)>> make) : IReadOnlyList<(Guid Message, bool Mine, string Text)>
    {
        private List<(Guid Message, bool Mine, string Text)>? made;
        private List<(Guid Message, bool Mine, string Text)> All => made ??= make();
        public (Guid Message, bool Mine, string Text) this[int index] => All[index];
        public int Count => All.Count;
        public IEnumerator<(Guid Message, bool Mine, string Text)> GetEnumerator() => All.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private ConversationSearch.Source SourceOf(Meeting m)
    {
        string Stamp(string name)
        {
            var file = new FileInfo(FileOf(m.Id, name));
            return file.Exists ? $"{file.LastWriteTimeUtc.Ticks}-{file.Length}" : "-";
        }
        return new ConversationSearch.Source(m.Id, m.Title, $"{m.Title}|{Stamp(TranscriptName)}|{Stamp(ReportName)}", new Later(() =>
        {
            var o = new List<(Guid, bool, string)>();
            if (Transcript(m.Id) is { } t) o.AddRange(t.Segments.Select(s => (Place(s.Id), false, t.Name(s.Speaker) + ": " + s.Text)));
            if (Report(m.Id) is { } r)
            {
                var texts = new List<string> { r.Outcome, r.Intro };
                foreach (var c in r.Chapters) { texts.Add(c.Title); texts.AddRange(c.Points.Select(p => p.Lead + " " + p.Text)); }
                texts.AddRange(r.Decisions.Concat(r.OpenQuestions).Select(p => p.Lead + " " + p.Text));
                texts.AddRange(r.Actions.Select(a => string.Join(" ", new[] { a.Text, a.Owner, a.Due }.Where(x => x != null))));
                o.AddRange(texts.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => (Place(null), false, x)));
            }
            return o;
        }));
    }

    /// <summary>Where the words stand, per recording: the best places first, a few of each.</summary>
    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<Hit>>> Find(string typed) => Task.Run<IReadOnlyDictionary<Guid, IReadOnlyList<Hit>>>(() =>
    {
        var o = new Dictionary<Guid, IReadOnlyList<Hit>>();
        var all = Meetings;
        if (ConversationSearch.Query(typed) == null || all.Count == 0) return o;
        try
        {
            Search.Update([.. all.Where(m => m.Stage != MeetingStage.Recording).Select(SourceOf)]);
            foreach (var g in Search.Find(typed, 400).Where(h => h.Message != h.Conversation).GroupBy(h => h.Conversation))
                o[g.Key] = [.. g.Take(3).Select(h => new Hit(SegmentOf(h.Message), h.Snippet))];
        }
        catch (Exception e) when (e is System.Data.Common.DbException or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Opnames", "searching failed: " + e.GetType().Name);
            Search.Discard();
        }
        return o;
    });

    // MARK: - how long the sound is kept

    /// <summary>The times the user can choose, in days; 0: until the text is there. Any other number deletes nothing.</summary>
    public static readonly IReadOnlyList<int> SoundDays = [90, 30, 7, 0];

    /// <summary>Every file with sound of a recording: both tracks, and what was left of making them small or of listening to them.</summary>
    private List<string> Sounds(Guid id)
    {
        try { return [.. Directory.EnumerateFiles(Folder(id)).Where(f => Path.GetFileName(f).Split('.')[0] is "audio" or "recording" or "others" or "hear" or "length")]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>The recordings whose sound has been kept long enough. Only with a text that can be read: until then the sound is all there is.
    /// Counted from when it came into the library, so an old file that was brought in is not gone at once.</summary>
    public IReadOnlyList<Guid> SoundToDrop(int days, DateTime? now = null)
    {
        if (!SoundDays.Contains(days)) return [];
        var at = now ?? DateTime.Now;
        return [.. Meetings.Where(m =>
        {
            if (m.Stage is not (MeetingStage.Transcribed or MeetingStage.Reported) || m.Id == Live) return false;
            var came = Directory.GetCreationTime(Folder(m.Id));
            if (m.Imported != true && m.Date > came) came = m.Date;
            return (at - came).TotalDays >= days && Sounds(m.Id).Count > 0 && Transcript(m.Id)?.Segments.Count > 0;
        }).Select(m => m.Id)];
    }

    /// <summary>Deletes that sound; the text and the report stay. How many recordings it was.</summary>
    /// <param name="except">What is being worked on.</param>
    public int DropOldSound(int days, Func<Guid, bool>? except = null, DateTime? now = null)
    {
        int n = 0;
        foreach (var id in SoundToDrop(days, now))
        {
            if (except?.Invoke(id) == true) continue;
            foreach (var f in Sounds(id)) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            // (what could not go is tried again the next time)
            if (Sounds(id).Count > 0) { AppLog.Error("Opnames", $"{id}: the sound could not be deleted"); continue; }
            Update(id, m => m.SoundGone = now ?? DateTime.Now);
            n++;
        }
        if (n > 0) AppLog.Info("Opnames", $"sound of {n} recordings deleted, kept for {days} days");
        return n;
    }

    public void Dispose() => Search.Dispose();
}
