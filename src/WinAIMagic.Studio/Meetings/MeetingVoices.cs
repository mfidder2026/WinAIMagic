namespace WinAIMagic.Studio.Meetings;

/// <summary>The two models that tell voices apart; the app runs them, the tests play them.</summary>
public interface IVoiceModels
{
    /// <summary>Ten seconds of sound (16 kHz, −1 to 1): for each of <see cref="MeetingVoices.Frames"/> moments how likely each of the seven answers is:
    /// nobody, voice 1, 2, 3, 1+2, 1+3, 2+3.</summary>
    float[] Segment(float[] sound);
    /// <summary>What a voice is like: a row of numbers, close to those of the same voice. Gets <see cref="VoiceFeatures.Bands"/> numbers for each moment.</summary>
    float[] Embed(float[] features, int moments);
}

/// <summary>Who speaks when. The sound goes by in pieces of ten seconds that overlap; in each a model hears up to three voices, a second one says what
/// each voice is like, and the voices that are alike get one number. Pure arithmetic around two models, so the tests can check it without them.</summary>
public sealed class MeetingVoices(IVoiceModels models)
{
    public const int Rate = MeetingAudio.HearRate, Piece = 10 * Rate, Frames = 589;
    /// <summary>The samples from one moment to the next, and the middle of the first.</summary>
    internal const int Shift = 270, First = 991 / 2;
    private const int Local = 3;
    /// <summary>A new piece every two and a half seconds: every moment is heard four times.</summary>
    internal const int Step = 5 * Rate / 2;
    /// <summary>Voices further apart than this are two people: the value the makers of these two models found together.</summary>
    internal const double Apart = 0.7046;
    /// <summary>A voice heard in fewer pieces than this is no speaker of its own: a cough, or two people at once.</summary>
    private const int LeastPieces = 5;
    /// <summary>More voices than this are not compared all with all; the rest goes to the nearest.</summary>
    private const int Most = 3_000;
    /// <summary>Two seconds of a voice alone tell well enough who it is; below a quarter second nothing does.</summary>
    private const int Good = 200, Least = 25;

    private static readonly int[][] Answers = [[], [0], [1], [2], [0, 1], [0, 2], [1, 2]];

    internal sealed record Heard(int At, bool[,] Active, float[]?[] Voice, bool[] Clear);

    public IReadOnlyList<SpeakerTurn> Turns(string wav, int? speakers, Action<double>? progress = null, CancellationToken ct = default)
    {
        using var sound = MeetingAudio.Wav.Open(wav) ?? throw new IOException("no sound");
        if (sound.SampleRate != Rate) throw new IOException("not 16 kHz");
        var pieces = new List<Heard>();
        var samples = new short[Piece];
        long last = Math.Max(sound.Samples - Piece, 0);
        for (long at = 0; ; at += Step)
        {
            ct.ThrowIfCancellationRequested();
            int n = sound.Read(at, samples);
            if (n == 0) break;
            pieces.Add(Hear((int)(at / Step), samples.AsSpan(0, n)));
            progress?.Invoke(last == 0 ? 0.95 : Math.Min((double)at / last, 1) * 0.95);
            if (at >= last) break;
        }
        var number = Number(pieces, speakers);
        ct.ThrowIfCancellationRequested();
        var turns = Join(pieces, number, sound.Seconds);
        progress?.Invoke(1);
        return turns;
    }

    private Heard Hear(int at, ReadOnlySpan<short> part)
    {
        var sound = new float[Piece];
        for (int i = 0; i < part.Length; i++) sound[i] = part[i] / 32_768f;
        var said = models.Segment(sound);
        var active = new bool[Frames, Local];
        var alone = new bool[Frames];
        for (int f = 0; f < Frames; f++)
        {
            int best = 0;
            for (int a = 1; a < Answers.Length; a++) if (said[f * Answers.Length + a] > said[f * Answers.Length + best]) best = a;
            // (past the end of the sound there is nobody)
            if (First + f * Shift >= part.Length) best = 0;
            foreach (int v in Answers[best]) active[f, v] = true;
            alone[f] = Answers[best].Length == 1;
        }
        var voice = new float[]?[Local];
        var clear = new bool[Local];
        float[]? features = null;
        int moments = VoiceFeatures.Moments(part.Length);
        for (int v = 0; v < Local; v++)
        {
            // the moments with only this voice; when there are too few, all of its moments
            List<int> Moments(bool onlyAlone)
            {
                var o = new List<int>();
                for (int m = 0; m < moments; m++)
                {
                    int f = Math.Clamp((m * VoiceFeatures.Hop + VoiceFeatures.Window / 2 - First + Shift / 2) / Shift, 0, Frames - 1);
                    if (active[f, v] && (alone[f] || !onlyAlone)) o.Add(m);
                }
                return o;
            }
            var mine = Moments(true);
            clear[v] = mine.Count >= Good;
            if (mine.Count < Least) mine = Moments(false);
            if (mine.Count < Least) continue;
            features ??= VoiceFeatures.Of(part);
            var chosen = new float[mine.Count * VoiceFeatures.Bands];
            for (int i = 0; i < mine.Count; i++) Array.Copy(features, mine[i] * VoiceFeatures.Bands, chosen, i * VoiceFeatures.Bands, VoiceFeatures.Bands);
            voice[v] = Unit(models.Embed(chosen, mine.Count));
        }
        return new(at, active, voice, clear);
    }

    private static float[] Unit(float[] v)
    {
        double n = Math.Sqrt(v.Sum(x => (double)x * x));
        return n < 1e-9 ? v : [.. v.Select(x => (float)(x / n))];
    }

    /// <summary>For each voice of each piece the number of its speaker; −1: nobody can say.</summary>
    internal static int[][] Number(List<Heard> pieces, int? speakers)
    {
        var o = pieces.Select(_ => new[] { -1, -1, -1 }).ToArray();
        var all = new List<(int Piece, int Voice)>();
        for (int p = 0; p < pieces.Count; p++) for (int v = 0; v < Local; v++) if (pieces[p].Voice[v] != null) all.Add((p, v));
        if (all.Count == 0) return o;
        var good = all.Where(x => pieces[x.Piece].Clear[x.Voice]).ToList();
        // a short recording: what there is
        if (good.Count < Math.Max(speakers ?? 1, 2)) good = all;
        if (good.Count > Most) good = [.. Enumerable.Range(0, Most).Select(i => good[(int)((long)i * good.Count / Most)])];
        var centres = Centres([.. good.Select(x => pieces[x.Piece].Voice[x.Voice]!)], speakers);
        foreach (var (p, v) in all)
        {
            var mine = pieces[p].Voice[v]!;
            o[p][v] = Enumerable.Range(0, centres.Count).MinBy(c => Distance(mine, centres[c]));
        }
        return o;
    }

    private static double Distance(float[] a, float[] b)
    {
        double s = 0;
        for (int i = 0; i < a.Length; i++) { double d = a[i] - b[i]; s += d * d; }
        return s;
    }

    /// <summary>Puts the two groups that are closest together, again and again, until the closest are too far apart, or until the number the user
    /// gave is left. Groups of a few pieces are not people.</summary>
    internal static List<float[]> Centres(IReadOnlyList<float[]> voices, int? wanted)
    {
        int n = voices.Count, size = voices[0].Length;
        int least = Math.Clamp(n / 10, 1, LeastPieces);
        var d = new float[n, n];
        Parallel.For(0, n, i => { for (int j = 0; j < i; j++) d[i, j] = (float)Distance(voices[i], voices[j]); });
        for (int i = 0; i < n; i++) for (int j = 0; j < i; j++) d[j, i] = d[i, j];
        var count = Enumerable.Repeat(1, n).ToArray();
        var into = Enumerable.Range(0, n).ToArray();
        // the closest of each, and how close: when that one has gone or moved away, the old distance is still a lower limit, and it is looked up anew
        // only when it is its turn
        var near = new int[n];
        var limit = new float[n];
        void Nearest(int i)
        {
            near[i] = -1;
            limit[i] = float.MaxValue;
            for (int j = 0; j < n; j++) if (j != i && count[j] > 0 && d[i, j] < limit[i]) { near[i] = j; limit[i] = d[i, j]; }
        }
        for (int i = 0; i < n; i++) Nearest(i);
        // the groups as they were at the best moment to stop
        int[]? best = null;
        double bestBy = double.MaxValue;
        int Large() => count.Count(c => c >= least);
        void Look(double next)
        {
            // as many as asked for, and of those moments the one closest to where it would have stopped by itself
            double by = Math.Abs(Large() - wanted!.Value) * 1_000 + Math.Abs(Math.Sqrt(Math.Max(next, 0)) - Apart);
            if (by < bestBy) { bestBy = by; best = [.. into]; }
        }
        for (int left = n; left > 1; left--)
        {
            int a;
            while (true)
            {
                a = -1;
                for (int i = 0; i < n; i++) if (count[i] > 0 && (a < 0 || limit[i] < limit[a])) a = i;
                if (near[a] >= 0 && count[near[a]] > 0 && d[a, near[a]] == limit[a]) break;
                Nearest(a);
            }
            int b = near[a];
            double between = d[a, b];
            if (wanted == null) { if (between > Apart * Apart) break; }
            else Look(between);
            // b goes into a; the distance from the middle of the new group follows from the three old ones
            int x = count[a], y = count[b];
            for (int k = 0; k < n; k++)
            {
                if (count[k] == 0 || k == a || k == b) continue;
                d[k, a] = d[a, k] = (float)(((double)x * d[k, a] + (double)y * d[k, b]) / (x + y) - (double)x * y * between / ((double)(x + y) * (x + y)));
            }
            count[a] = x + y;
            count[b] = 0;
            for (int k = 0; k < n; k++) if (into[k] == b) into[k] = a;
            Nearest(a);
            for (int k = 0; k < n; k++) if (count[k] > 0 && k != a && d[k, a] < limit[k]) { near[k] = a; limit[k] = d[k, a]; }
        }
        if (wanted != null) { Look(double.MaxValue / 4); into = best!; }
        var groups = Enumerable.Range(0, n).GroupBy(i => into[i]).OrderByDescending(g => g.Count()).ToList();
        var large = groups.Where(g => g.Count() >= least).ToList();
        if (large.Count == 0) large = groups;
        if (wanted is { } w && large.Count > w) large = [.. large.Take(w)];
        return [.. large.Select(g =>
        {
            var c = new float[size];
            foreach (int i in g) for (int k = 0; k < size; k++) c[k] += voices[i][k];
            return Unit(c);
        })];
    }

    /// <summary>All pieces on one line of time: at each moment the voice most pieces heard, and nobody where most heard nobody.</summary>
    internal static List<SpeakerTurn> Join(List<Heard> pieces, int[][] number, double seconds)
    {
        int voices = number.Length == 0 ? 0 : number.Max(x => x.Max()) + 1;
        if (voices == 0) return [];
        int all = (int)(seconds * Rate / Shift) + 1;
        var votes = new byte[all, voices];
        var spoken = new byte[all];
        var heard = new byte[all];
        for (int p = 0; p < pieces.Count; p++)
        {
            int from = (int)Math.Round((double)pieces[p].At * Step / Shift);
            for (int f = 0; f < Frames && from + f < all; f++)
            {
                heard[from + f]++;
                bool any = false;
                for (int v = 0; v < Local; v++)
                {
                    if (!pieces[p].Active[f, v]) continue;
                    any = true;
                    if (number[p][v] >= 0) votes[from + f, number[p][v]]++;
                }
                if (any) spoken[from + f]++;
            }
        }
        var o = new List<SpeakerTurn>();
        int who = -1, since = 0;
        double Time(int f) => Math.Min((First + (f - 0.5) * Shift) / Rate, seconds);
        for (int f = 0; f <= all; f++)
        {
            int now = -1;
            if (f < all && spoken[f] * 2 >= heard[f] && spoken[f] > 0)
            {
                // who was speaking goes on when it is a draw
                for (int v = 0; v < voices; v++) if (votes[f, v] > 0 && (now < 0 || votes[f, v] > votes[f, now] || (votes[f, v] == votes[f, now] && v == who))) now = v;
            }
            if (now == who) continue;
            if (who >= 0) o.Add(new($"{who + 1}", Math.Max(Time(since), 0), Time(f)));
            who = now;
            since = f;
        }
        // a breath is no new turn
        var joined = new List<SpeakerTurn>();
        foreach (var t in o)
            if (joined.Count > 0 && joined[^1].Speaker == t.Speaker && t.Start - joined[^1].End < 0.5) joined[^1] = joined[^1] with { End = t.End };
            else joined.Add(t);
        return joined;
    }
}

/// <summary>Sound as the voice model takes it: the strength of 80 bands of tones, a hundred times a second, as the speech toolkit Kaldi counts them.</summary>
public static class VoiceFeatures
{
    public const int Bands = 80;
    internal const int Window = 400, Hop = 160;
    private const int Size = 512;

    public static int Moments(int samples) => samples < Window ? 0 : 1 + (samples - Window) / Hop;

    private static readonly double[] shape = [.. Enumerable.Range(0, Window).Select(i => 0.54 - 0.46 * Math.Cos(2 * Math.PI * i / (Window - 1)))];
    private static readonly (int From, double[] Weights)[] bands = MakeBands();

    private static double Mel(double hertz) => 1127 * Math.Log(1 + hertz / 700);

    private static (int, double[])[] MakeBands()
    {
        double low = Mel(20), step = (Mel(MeetingVoices.Rate / 2.0) - low) / (Bands + 1);
        return [.. Enumerable.Range(0, Bands).Select(b =>
        {
            double left = low + b * step, centre = left + step, right = centre + step;
            int from = -1;
            var w = new List<double>();
            for (int i = 0; i < Size / 2; i++)
            {
                double m = Mel((double)i * MeetingVoices.Rate / Size);
                if (m <= left || m >= right) { if (from >= 0) break; continue; }
                if (from < 0) from = i;
                w.Add(m <= centre ? (m - left) / (centre - left) : (right - m) / (right - centre));
            }
            return (Math.Max(from, 0), w.ToArray());
        })];
    }

    public static float[] Of(ReadOnlySpan<short> sound)
    {
        int n = Moments(sound.Length);
        var o = new float[n * Bands];
        var re = new double[Size];
        var im = new double[Size];
        for (int m = 0; m < n; m++)
        {
            var part = sound.Slice(m * Hop, Window);
            double mean = 0;
            foreach (short s in part) mean += s;
            mean /= Window;
            Array.Clear(re);
            Array.Clear(im);
            // without the constant part, the high tones lifted
            for (int i = Window - 1; i >= 0; i--) re[i] = (part[i] - mean - 0.97 * (part[Math.Max(i - 1, 0)] - mean)) * shape[i];
            Fourier(re, im);
            for (int b = 0; b < Bands; b++)
            {
                var (from, weights) = bands[b];
                double sum = 0;
                for (int i = 0; i < weights.Length; i++) sum += weights[i] * (re[from + i] * re[from + i] + im[from + i] * im[from + i]);
                o[m * Bands + b] = (float)Math.Log(Math.Max(sum, 1.1920929e-07));
            }
        }
        return o;
    }

    /// <summary>Each band less its own average: the room and the microphone go out.</summary>
    public static float[] Centred(float[] features)
    {
        int n = features.Length / Bands;
        var o = new float[features.Length];
        for (int b = 0; b < Bands; b++)
        {
            double mean = 0;
            for (int m = 0; m < n; m++) mean += features[m * Bands + b];
            mean /= Math.Max(n, 1);
            for (int m = 0; m < n; m++) o[m * Bands + b] = (float)(features[m * Bands + b] - mean);
        }
        return o;
    }

    internal static void Fourier(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double a = -2 * Math.PI / len;
            for (int k = 0; k < len / 2; k++)
            {
                double c = Math.Cos(a * k), s = Math.Sin(a * k);
                for (int i = k; i < n; i += len)
                {
                    int j = i + len / 2;
                    double x = re[j] * c - im[j] * s, y = re[j] * s + im[j] * c;
                    re[j] = re[i] - x; im[j] = im[i] - y;
                    re[i] += x; im[i] += y;
                }
            }
        }
    }
}
