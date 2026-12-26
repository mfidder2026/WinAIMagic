using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

/// <summary>The sound files of the recordings. A recording is a WAV whose header has no length yet while it is made: cut off at any moment, by
/// a crash or a power cut, what is in it can be read, and <see cref="Close"/> gives it its length. Other kinds are read by Windows itself.</summary>
public static class MeetingAudio
{
    public const int Rate = 48_000, HearRate = 16_000;
    internal const int HeaderBytes = 44, BytesPerSample = 2;
    /// <summary>A WAV counts its bytes in 32 bits: after 12 hours a recording stops.</summary>
    public const double LongestSeconds = 12 * 3600;

    /// <summary>16-bit, one channel.</summary>
    internal static byte[] Header(long soundBytes = 0, int rate = Rate)
    {
        var h = new byte[HeaderBytes];
        "RIFF"u8.CopyTo(h);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4), soundBytes == 0 ? 0 : (uint)(soundBytes + HeaderBytes - 8));
        "WAVEfmt "u8.CopyTo(h.AsSpan(8));
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(24), (uint)rate);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(28), (uint)(rate * BytesPerSample));
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(32), BytesPerSample);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(34), 16);
        "data"u8.CopyTo(h.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(40), (uint)soundBytes);
        return h;
    }

    /// <summary>Gives a recording its length, now that it is known. A half sample at the end (a crash) goes.</summary>
    public static bool Close(string file)
    {
        try
        {
            if (!file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) return false;
            using var f = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            var start = new byte[HeaderBytes];
            if (f.ReadAtLeast(start, HeaderBytes, throwOnEndOfStream: false) < HeaderBytes || !start.AsSpan().SequenceEqual(Header())) return false;
            long sound = Math.Min((f.Length - HeaderBytes) / BytesPerSample * BytesPerSample, uint.MaxValue - HeaderBytes);
            f.SetLength(HeaderBytes + sound);
            f.Seek(0, SeekOrigin.Begin);
            f.Write(Header(sound));
            f.Flush(flushToDisk: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>A WAV of 16 bits and one channel, read a stretch at a time.</summary>
    internal sealed class Wav : IDisposable
    {
        private readonly FileStream file;
        private readonly long start;
        public int SampleRate { get; }
        public long Samples { get; }
        public double Seconds => (double)Samples / SampleRate;

        private Wav(FileStream file, long start, int rate, long samples) => (this.file, this.start, SampleRate, Samples) = (file, start, rate, samples);

        /// <summary>Null when it is something else.</summary>
        public static Wav? Open(string path)
        {
            FileStream? f = null;
            try
            {
                f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var b = new byte[12];
                if (f.ReadAtLeast(b, 12, false) == 12 && b.AsSpan(0, 4).SequenceEqual("RIFF"u8) && b.AsSpan(8, 4).SequenceEqual("WAVE"u8))
                {
                    int rate = 0;
                    while (f.ReadAtLeast(b.AsSpan(0, 8), 8, false) == 8)
                    {
                        long size = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4)), at = f.Position;
                        if (b.AsSpan(0, 4).SequenceEqual("data"u8))
                        {
                            if (rate == 0) break;
                            long there = f.Length - at;
                            // no length yet, or one that is not true: up to the end of the file
                            if (size == 0 || size > there) size = there;
                            return new Wav(f, at, rate, size / BytesPerSample);
                        }
                        if (b.AsSpan(0, 4).SequenceEqual("fmt "u8) && size >= 16)
                        {
                            var fmt = new byte[16];
                            f.ReadExactly(fmt);
                            int tag = BinaryPrimitives.ReadUInt16LittleEndian(fmt), channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(2)), bits = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(14));
                            if (tag is not (1 or 0xFFFE) || channels != 1 || bits != 16) break;
                            rate = BinaryPrimitives.ReadInt32LittleEndian(fmt.AsSpan(4));
                            if (rate <= 0) break;
                        }
                        f.Position = at + size + size % 2;
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            f?.Dispose();
            return null;
        }

        /// <summary>Fills the span from this sample on; how many there were.</summary>
        public int Read(long at, Span<short> into)
        {
            long left = Samples - at;
            if (at < 0 || left <= 0) return 0;
            if (left < into.Length) into = into[..(int)left];
            file.Position = start + at * BytesPerSample;
            return file.ReadAtLeast(MemoryMarshal.AsBytes(into), into.Length * BytesPerSample, throwOnEndOfStream: false) / BytesPerSample;
        }

        public void Dispose() => file.Dispose();
    }

    // MARK: - other kinds of sound, by Windows

    private static async Task Transcode(string from, string to, MediaEncodingProfile profile, CancellationToken ct)
    {
        try
        {
            File.WriteAllBytes(to, []);
            var source = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(from)).AsTask(ct).ConfigureAwait(false);
            var target = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(to)).AsTask(ct).ConfigureAwait(false);
            var made = await new MediaTranscoder { AlwaysReencode = true }.PrepareFileTranscodeAsync(source, target, profile).AsTask(ct).ConfigureAwait(false);
            if (!made.CanTranscode) throw new MeetingException(L("Dit bestand heeft geen geluid dat Windows kan lezen."));
            await made.TranscodeAsync().AsTask(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException)
        {
            AppLog.Error("Opnames", $"Windows cannot convert the sound: 0x{e.HResult:X8}");
            throw new MeetingException(L("Dit bestand heeft geen geluid dat Windows kan lezen."));
        }
    }

    /// <summary>One channel at 16 kHz: what the speech models hear.</summary>
    public static async Task ToPlain(string from, string to, CancellationToken ct = default)
    {
        var profile = new MediaEncodingProfile { Container = new ContainerEncodingProperties { Subtype = "WAVE" }, Audio = AudioEncodingProperties.CreatePcm(HearRate, 1, 16) };
        await Transcode(from, to, profile, ct).ConfigureAwait(false);
        using var made = Wav.Open(to);
        if (made is not { Samples: > 0 }) throw new MeetingException(L("Dit bestand heeft geen geluid dat Windows kan lezen."));
    }

    /// <summary>AAC at 96 kbit/s, the least Windows' own encoder has for this. Throws when the result is not as long as what went in.</summary>
    public static async Task Compress(string from, string to, CancellationToken ct = default)
    {
        var profile = new MediaEncodingProfile { Container = new ContainerEncodingProperties { Subtype = "MPEG4" }, Audio = AudioEncodingProperties.CreateAac(Rate, 1, 96_000) };
        await Transcode(from, to, profile, ct).ConfigureAwait(false);
        // read back whole: what is on disk counts
        var check = to + ".check.wav";
        try
        {
            await ToPlain(to, check, ct).ConfigureAwait(false);
            using Wav? was = Wav.Open(from), now = Wav.Open(check);
            if (was == null || now == null || Math.Abs(was.Seconds - now.Seconds) > 0.2) throw new MeetingException("the length differs");
        }
        finally
        {
            try { File.Delete(check); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>How long it lasts and how loud it is, in steps, for the drawing. Null: no sound Windows can read.</summary>
    public static async Task<(double? Seconds, IReadOnlyList<float> Peaks)> LengthAndPeaks(string file, CancellationToken ct = default)
    {
        using (var own = Wav.Open(file)) if (own != null) return (own.Seconds, Peaks(own));
        var plain = Path.Combine(Path.GetDirectoryName(file)!, "length.part.wav");
        try
        {
            await ToPlain(file, plain, ct).ConfigureAwait(false);
            using var made = Wav.Open(plain);
            return (made?.Seconds, made == null ? [] : Peaks(made));
        }
        catch (MeetingException) { return (null, []); }
        finally
        {
            try { File.Delete(plain); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    // MARK: - loudness

    /// <summary>How loud a stretch of sound is, 0 (−60 dB or less) to 1.</summary>
    internal static float Level(ReadOnlySpan<short> s)
    {
        if (s.Length == 0) return 0;
        double sum = 0;
        foreach (short v in s) sum += (double)v * v;
        return (float)Math.Clamp((20 * Math.Log10(Math.Max(Math.Sqrt(sum / s.Length) / 32_768, 1e-6)) + 60) / 60, 0, 1);
    }

    private static List<float> Peaks(Wav w, int count = 240)
    {
        long step = Math.Max(w.Samples / count, 1);
        // a small part of each step is enough to draw it: an hour is read in a moment
        var part = new short[Math.Min(step, 4_800)];
        var o = new List<float>();
        for (int i = 0; i < count; i++)
            if (w.Read(i * step, part) is > 0 and var n) o.Add(Level(part.AsSpan(0, n))); else break;
        return o;
    }

    /// <summary>How loud every half second is, 0 to 1.</summary>
    internal static List<float> Levels(string file, double every = 0.5)
    {
        var o = new List<float>();
        using var w = Wav.Open(file);
        if (w == null) return o;
        var part = new short[(int)(w.SampleRate * every)];
        for (long at = 0; w.Read(at, part) is > 0 and var n; at += n) o.Add(Level(part.AsSpan(0, n)));
        return o;
    }

    /// <summary>Where there was clearly sound but no words for a while. Silence and a soft hum are no mistake: it has to be about as loud as the
    /// talking (at most 12 dB softer), for at least five seconds, and for half of the time.</summary>
    internal static List<MeetingTranscript.Missed> Unheard(IReadOnlyList<float> levels, IReadOnlyList<HeardWord> words, double every = 0.5, double least = 5)
    {
        var o = new List<MeetingTranscript.Missed>();
        if (levels.Count == 0 || words.Count == 0) return o;
        int At(double t) => Math.Clamp((int)(t / every), 0, levels.Count);
        var spoken = words.SelectMany(w => levels.Skip(At(w.Start)).Take(Math.Max(At(w.End) - At(w.Start), 0))).ToList();
        if (spoken.Count == 0) spoken = [.. words.Where(w => At(w.Start) < levels.Count).Select(w => levels[At(w.Start)])];
        if (spoken.Count == 0) return o;
        spoken.Sort();
        double loud = Math.Max(spoken[spoken.Count / 2] - 0.2, 0.25);
        void Look(double from, double to)
        {
            if (to - from < least) return;
            // the half seconds that are whole between the words
            int first = -1, end = -1, hits = 0;
            for (int i = (int)Math.Ceiling(from / every); i < Math.Min((int)(to / every), levels.Count); i++)
                if (levels[i] >= loud) { if (first < 0) first = i; end = i; hits++; }
            if (first < 0 || hits * every < least || hits * 2 < end - first + 1) return;
            o.Add(new(first * every, (end + 1) * every));
        }
        double last = 0;
        foreach (var w in words) { Look(last, w.Start); last = Math.Max(last, w.End); }
        Look(last, levels.Count * every);
        return o;
    }

    /// <summary>As few numbers as fit the drawing, the loudest of each stretch.</summary>
    internal static IReadOnlyList<float> Shrink(IReadOnlyList<float> all, int count = 240) => all.Count <= count ? [.. all]
        : [.. Enumerable.Range(0, count).Select(i => Enumerable.Range((int)((long)i * all.Count / count), (int)((long)(i + 1) * all.Count / count) - (int)((long)i * all.Count / count)).Max(k => all[k]))];
}

/// <summary>Writes what the microphone gives (one channel at 48 kHz, 16 bits) to disk as it comes in, on a thread of its own: at most the last
/// moment is lost when the app stops.</summary>
public sealed class MeetingAudioWriter : IDisposable
{
    private readonly object gate = new();
    private readonly BlockingCollection<(short[]? Sound, DateTime Now, TaskCompletionSource? Reached)> pieces = [];
    private readonly FileStream file;
    private readonly string path;
    private readonly Thread thread;
    private long samples, synced;
    private DateTime? last;
    private readonly List<MeetingGap> gaps = [];
    private readonly List<float> levels = [];
    private float level;
    private Exception? failure;
    private bool closed;

    public MeetingAudioWriter(string path)
    {
        this.path = path;
        file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1);
        file.Write(MeetingAudio.Header());
        file.Flush(flushToDisk: true);
        thread = new Thread(Work) { IsBackground = true, Name = "meeting-audio" };
        thread.Start();
    }

    public double Seconds { get { lock (gate) return (double)samples / MeetingAudio.Rate; } }
    public float Level { get { lock (gate) return level; } }
    public IReadOnlyList<MeetingGap> Gaps { get { lock (gate) return [.. gaps]; } }
    public IReadOnlyList<float> Peaks { get { lock (gate) return MeetingAudio.Shrink(levels); } }
    public Exception? Failure { get { lock (gate) return failure; } }
    /// <summary>When the last sound came in; null while paused.</summary>
    public DateTime? LastSound { get { lock (gate) return last; } }

    /// <summary>From the microphone's thread; the array is not used again by the caller.</summary>
    public void Append(short[] sound, DateTime? now = null)
    {
        if (sound.Length == 0) return;
        // (a piece that comes after the end has no place any more)
        try { pieces.Add((sound, now ?? DateTime.UtcNow, null)); } catch (InvalidOperationException) { }
    }

    /// <summary>Waits until all that came in is written. The next silence is wanted (a pause), so it is no gap.</summary>
    public void Pause()
    {
        var reached = new TaskCompletionSource();
        try { pieces.Add((null, default, reached)); } catch (InvalidOperationException) { return; }
        reached.Task.Wait();
        lock (gate) { last = null; level = 0; }
    }

    private void Work()
    {
        foreach (var (sound, now, reached) in pieces.GetConsumingEnumerable())
        {
            if (sound != null && Failure == null) Write(sound, now);
            reached?.SetResult();
        }
    }

    private void Write(short[] sound, DateTime now)
    {
        try { file.Write(MemoryMarshal.AsBytes(sound.AsSpan())); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lock (gate) failure = e; return; }
        float loud = MeetingAudio.Level(sound);
        double length = (double)sound.Length / MeetingAudio.Rate;
        bool sync;
        lock (gate)
        {
            // the time between two pieces of sound, less what this piece itself holds
            if (last is { } before && (now - before).TotalSeconds - length > 1.5) gaps.Add(new((double)samples / MeetingAudio.Rate, (now - before).TotalSeconds - length));
            last = now;
            samples += sound.Length;
            level = loud;
            // four a second is plenty for a drawing
            int place = (int)(samples * 4 / MeetingAudio.Rate);
            if (place < levels.Count) levels[^1] = Math.Max(levels[^1], loud);
            else while (levels.Count <= place) levels.Add(loud);
            sync = samples - synced > 10 * MeetingAudio.Rate;
            if (sync) synced = samples;
        }
        // a power cut takes at most the last ten seconds
        if (sync) try { file.Flush(flushToDisk: true); } catch (IOException e) { lock (gate) failure = e; }
    }

    /// <summary>Everything that came in is on disk and the file has its length. Returns the length in seconds.</summary>
    public double Finish()
    {
        Dispose();
        MeetingAudio.Close(path);
        return Seconds;
    }

    public void Dispose()
    {
        lock (gate) { if (closed) return; closed = true; }
        pieces.CompleteAdding();
        thread.Join();
        try { file.Flush(flushToDisk: true); } catch (IOException e) { lock (gate) failure ??= e; }
        file.Dispose();
    }
}
