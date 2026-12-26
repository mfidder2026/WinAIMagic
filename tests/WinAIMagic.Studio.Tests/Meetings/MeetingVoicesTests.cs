using WinAIMagic.Studio.Meetings;
using Xunit;

namespace WinAIMagic.Studio.Tests;

/// <summary>Who speaks when, with tones for voices and stand-ins for the two models: what is checked here is the arithmetic around them.</summary>
public sealed class MeetingVoicesTests : MeetingTestBase
{
    private static readonly double[] Tones = [300, 700, 1_500, 3_100];

    /// <summary>Hears which tones there are, as the real model hears voices: numbered anew in every piece.</summary>
    private sealed class FakeModels : IVoiceModels
    {
        public int Embeds;
        private static double Strength(float[] s, int at, double hertz)
        {
            double re = 0, im = 0;
            int n = Math.Min(400, s.Length - at);
            for (int i = 0; i < n; i++) { double a = 2 * Math.PI * hertz * i / 16_000; re += s[at + i] * Math.Cos(a); im += s[at + i] * Math.Sin(a); }
            return Math.Sqrt(re * re + im * im) / 200;
        }
        public float[] Segment(float[] sound)
        {
            Assert.Equal(MeetingVoices.Piece, sound.Length);
            var o = new float[MeetingVoices.Frames * 7];
            var seen = new List<int>();
            for (int f = 0; f < MeetingVoices.Frames; f++)
            {
                var now = Enumerable.Range(0, Tones.Length).Where(t => Strength(sound, f * MeetingVoices.Shift + 295, Tones[t]) > 0.1).ToList();
                foreach (int t in now) if (!seen.Contains(t)) seen.Add(t);
                var local = now.Select(t => seen.IndexOf(t)).Where(i => i < 3).Order().ToList();
                int answer = local.Count switch { 0 => 0, 1 => 1 + local[0], _ => local[0] == 0 ? 3 + local[1] : 6 };
                o[f * 7 + answer] = 1;
            }
            return o;
        }
        public float[] Embed(float[] features, int moments)
        {
            Interlocked.Increment(ref Embeds);
            Assert.Equal(moments * VoiceFeatures.Bands, features.Length);
            // the average strength of each band says which tone it is
            return [.. Enumerable.Range(0, VoiceFeatures.Bands).Select(b => (float)Math.Max(Enumerable.Range(0, moments).Average(m => features[m * VoiceFeatures.Bands + b]) - 12, 0))];
        }
    }

    /// <summary>A file in which tone `who` sounds from `from` to `to`.</summary>
    private string Sound(double seconds, params (int Who, double From, double To)[] said)
    {
        var s = new short[(int)(seconds * 16_000)];
        foreach (var (who, from, to) in said)
            for (int i = (int)(from * 16_000); i < Math.Min((int)(to * 16_000), s.Length); i++) s[i] += (short)(8_000 * Math.Sin(2 * Math.PI * Tones[who] * i / 16_000));
        var file = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".wav");
        using var f = File.Create(file);
        f.Write(MeetingAudio.Header(s.Length * 2L, 16_000));
        f.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(s.AsSpan()));
        return file;
    }

    private static void Same((int Who, double From, double To)[] said, IReadOnlyList<SpeakerTurn> turns)
    {
        Assert.Equal(said.Length, turns.Count);
        var names = new Dictionary<int, string>();
        for (int i = 0; i < said.Length; i++)
        {
            if (!names.TryAdd(said[i].Who, turns[i].Speaker)) Assert.Equal(names[said[i].Who], turns[i].Speaker);
            Assert.Equal(said[i].From, turns[i].Start, 0.06);
            Assert.Equal(said[i].To, turns[i].End, 0.06);
        }
        Assert.Equal(names.Count, names.Values.Distinct().Count());
    }

    [Fact]
    public void EveryVoiceKeepsItsNumber()
    {
        (int, double, double)[] said = [(1, 1, 9), (0, 9.5, 14), (1, 14.2, 21), (2, 23, 33), (0, 33.3, 41), (2, 41.2, 47), (1, 60, 68.5)];
        var parts = new List<double>();
        var turns = new MeetingVoices(new FakeModels()).Turns(Sound(70, said), null, parts.Add);
        Same(said, turns);
        Assert.Equal(1, parts[^1]);
        Assert.Equal(parts.Order(), parts);
    }

    [Fact]
    public void AShortRecordingAndSilence()
    {
        (int, double, double)[] said = [(0, 0.5, 2), (1, 2.6, 4)];
        Same(said, new MeetingVoices(new FakeModels()).Turns(Sound(4.5, said), null));
        Assert.Empty(new MeetingVoices(new FakeModels()).Turns(Sound(30), null));
        Assert.Empty(new MeetingVoices(new FakeModels()).Turns(Sound(0.01), null));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => new MeetingVoices(new FakeModels()).Turns(Sound(4.5, said), null, ct: stop.Token));
    }

    /// <summary>Two at once: the turn stays with one of them, and nobody new appears.</summary>
    [Fact]
    public void TalkingAtTheSameTimeMakesNoNewSpeaker()
    {
        var turns = new MeetingVoices(new FakeModels()).Turns(Sound(40, (0, 0, 16), (1, 14, 30), (0, 31, 40)), null);
        Assert.Equal(2, turns.Select(t => t.Speaker).Distinct().Count());
        Assert.Equal(turns[0].Speaker, turns[^1].Speaker);
        for (int i = 1; i < turns.Count; i++) Assert.True(turns[i].Start >= turns[i - 1].End - 0.001);      // one at a time
    }

    /// <summary>Groups of points around a few middles, with noise: found without a number, and with the number the user gave.</summary>
    [Fact]
    public void AlikeVoicesAreOnePerson()
    {
        var random = new Random(7);
        float[] Around(int who, double noise)
        {
            var v = new double[64];
            v[who * 7] = 1;
            for (int i = 0; i < v.Length; i++) v[i] += (random.NextDouble() - 0.5) * noise;
            double n = Math.Sqrt(v.Sum(x => x * x));
            return [.. v.Select(x => (float)(x / n))];
        }
        var voices = Enumerable.Range(0, 120).Select(i => Around(i % 4, 0.12)).ToList();
        voices.Add(Around(8, 0.1));      // heard once: no person
        Assert.Equal(4, MeetingVoices.Centres(voices, null).Count);
        Assert.Equal(4, MeetingVoices.Centres(voices, 4).Count);
        Assert.Equal(2, MeetingVoices.Centres(voices, 2).Count);
        Assert.Single(MeetingVoices.Centres(voices, 1));
        Assert.Single(MeetingVoices.Centres([Around(0, 0.1)], 3));
        // an hour with two people: some 2,000 voices
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(2, MeetingVoices.Centres([.. Enumerable.Range(0, 2_000).Select(i => Around(i % 2, 0.12))], null).Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"{watch.Elapsed}");
    }

    [Fact]
    public void TheFeaturesAreThoseOfTheTone()
    {
        Assert.Equal(98, VoiceFeatures.Moments(16_000));
        Assert.Equal(0, VoiceFeatures.Moments(399));
        int Loudest(double hertz)
        {
            var f = VoiceFeatures.Of([.. Enumerable.Range(0, 1_600).Select(i => (short)(10_000 * Math.Sin(2 * Math.PI * hertz * i / 16_000)))]);
            return Enumerable.Range(0, VoiceFeatures.Bands).MaxBy(b => f[3 * VoiceFeatures.Bands + b]);
        }
        // the band whose middle is nearest on the scale of tones: 1127·ln(1 + f/700), 80 of them between 20 and 8000 Hz
        static double Mel(double f) => 1127 * Math.Log(1 + f / 700);
        foreach (double f in new[] { 500.0, 1_000, 2_000, 4_000, 7_000 })
            Assert.InRange(Loudest(f) - ((Mel(f) - Mel(20)) / ((Mel(8_000) - Mel(20)) / 81) - 1), -1, 1);
        var centred = VoiceFeatures.Centred(VoiceFeatures.Of(Tone(1, 16_000)));
        Assert.Equal(0, Enumerable.Range(0, 98).Average(m => centred[m * VoiceFeatures.Bands + 20]), 0.001);
        // the transform itself, beside the sum it stands for
        var random = new Random(3);
        double[] re = [.. Enumerable.Range(0, 64).Select(_ => random.NextDouble())], im = new double[64], was = [.. re];
        VoiceFeatures.Fourier(re, im);
        for (int k = 0; k < 64; k++)
        {
            Assert.Equal(Enumerable.Range(0, 64).Sum(i => was[i] * Math.Cos(2 * Math.PI * k * i / 64)), re[k], 1e-9);
            Assert.Equal(-Enumerable.Range(0, 64).Sum(i => was[i] * Math.Sin(2 * Math.PI * k * i / 64)), im[k], 1e-9);
        }
    }
}
