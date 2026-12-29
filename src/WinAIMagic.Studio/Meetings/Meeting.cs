using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

public enum MeetingStage { Recording, Recorded, Transcribed, Reported }

/// <summary>Sound that is missing: the PC slept, or the microphone was gone. Where in the recording, and how long, in seconds.</summary>
/// <param name="Others">Of an online recording: the sound of the others was gone, not the microphone.</param>
public sealed record MeetingGap(double At, double Seconds, bool? Others = null)
{
    [JsonIgnore]
    public string Words => Others == true ? L($"Op {MeetingText.Clock(At)} ontbreekt {MeetingText.Clock(Seconds)} van de anderen: hun geluid kwam niet binnen.")
        : L($"Op {MeetingText.Clock(At)} ontbreekt {MeetingText.Clock(Seconds)}: de pc sliep of de microfoon was weg.");
}

/// <summary>One recorded conversation of the page Opnames. Never a <c>Conversation</c>: Telegram, the phone and the shared chat reach
/// those, and a recording must not be there. Its lists are replaced, never changed in place.</summary>
public sealed record Meeting
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public DateTime Date { get; set; } = DateTime.Now;
    public double Duration { get; set; }
    public MeetingStage Stage { get; set; } = MeetingStage.Recorded;
    /// <summary>Moments the user marked while recording, in seconds.</summary>
    public IReadOnlyList<double> Marks { get; set; } = [];
    public IReadOnlyList<MeetingGap> Gaps { get; set; } = [];
    public string? Microphone { get; set; }
    /// <summary>The sound came from a file, not from the microphone.</summary>
    public bool? Imported { get; set; }
    /// <summary>An online conversation: the sound of the others is a second track (others.wav). <see cref="App"/>: whose sound; null: every app's.</summary>
    public bool? Online { get; set; }
    public string? App { get; set; }
    /// <summary>More people sit at the microphone: they are told apart too, and nobody is "Ik".</summary>
    public bool? Crowd { get; set; }
    /// <summary>The user said that everybody knows of the recording.</summary>
    public bool? Informed { get; set; }
    /// <summary>The loudness over the whole recording (0…1), for the drawing of the sound.</summary>
    public IReadOnlyList<float>? Peaks { get; set; }
    /// <summary>What is spoken, and by how many people, when the user said so. (Online: how many others.)</summary>
    public string? Language { get; set; }
    public int? People { get; set; }
    /// <summary>Names and terms the report may need, as the user typed them.</summary>
    public string? Terms { get; set; }
    /// <summary>What sort of conversation it was, when the user chose; else the model says.</summary>
    public MeetingKind? Kind { get; set; }
    /// <summary>The sound was deleted after the time the user chose; the text is still there.</summary>
    public DateTime? SoundGone { get; set; }
    /// <summary>Why the last step did not work.</summary>
    public string? Problem { get; set; }
}

/// <summary>What the user reads when something with a recording does not work.</summary>
public sealed class MeetingException(string message) : Exception(message);

/// <summary>The files of a recording: the same shape as on the Mac.</summary>
public static class MeetingJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        Converters = { new Day(), new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>In the file in UTC, in the app the time of this PC.</summary>
    private sealed class Day : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            DateTime.Parse(reader.GetString() ?? "", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal).ToLocalTime();
        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
    }

    public static string Text<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T? Read<T>(string text) => JsonSerializer.Deserialize<T>(text, Options);
    public static T Copy<T>(T value) => Read<T>(Text(value))!;
    public static bool Same<T>(T a, T b) => Text(a) == Text(b);
}

public static class MeetingText
{
    /// <summary>Without capitals and accents.</summary>
    public static string Bare(string s)
    {
        var o = new StringBuilder(s.Length);
        foreach (char c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) o.Append(char.ToLowerInvariant(c));
        return o.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>The words: runs of letters and digits.</summary>
    public static List<string> Words(string s)
    {
        var o = new List<string>();
        int from = -1;
        for (int i = 0; i <= s.Length; i++)
        {
            bool part = i < s.Length && char.IsLetterOrDigit(s[i]);
            if (part && from < 0) from = i;
            if (!part && from >= 0) { o.Add(s[from..i]); from = -1; }
        }
        return o;
    }

    public static string First(this string s, int most)
    {
        if (s.Length <= most) return s;
        if (most > 0 && char.IsHighSurrogate(s[most - 1])) most--;
        return s[..most];
    }

    public static string[] Pieces(this string s) => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>1:02:03, or 2:03 under an hour.</summary>
    public static string Clock(double seconds)
    {
        long s = (long)Math.Max(seconds, 0);
        return s >= 3600 ? string.Create(CultureInfo.InvariantCulture, $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{s / 60}:{s % 60:00}");
    }

    public static CultureInfo Culture => AppLanguages.Current.Culture();
    public static string LongDay(DateTime d) => d.ToString(Culture.TwoLetterISOLanguageName == "de" ? "d. MMMM yyyy" : "d MMMM yyyy", Culture);
}
