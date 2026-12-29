using Microsoft.UI.Dispatching;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace WinAIMagic.App;

/// <summary>Plays one recording, both tracks of an online one together; the page follows <see cref="Time"/>. For the UI thread.</summary>
public sealed class MeetingPlayer
{
    private readonly DispatcherQueue ui = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer clock;
    private MediaPlayer? player;
    private MediaSource? source;
    private FileStream? stream;
    private string? file, secondFile;
    /// <summary>The others, and the clock both run on.</summary>
    private MediaPlayer? second;
    private MediaSource? secondSource;
    private FileStream? secondStream;
    private Windows.Media.MediaTimelineController? both;
    /// <summary>Asked for before the file was open.</summary>
    private double? wanted;

    public bool Playing { get; private set; }
    public double Time { get; private set; }
    public double Duration { get; private set; }
    public string? Problem { get; private set; }
    /// <summary>The time, or playing or not.</summary>
    public event Action? Changed;

    public MeetingPlayer()
    {
        clock = ui.CreateTimer();
        clock.Interval = TimeSpan.FromMilliseconds(200);
        clock.Tick += (_, _) =>
        {
            if (player == null) return;
            Time = (both?.Position ?? player.PlaybackSession.Position).TotalSeconds;
            if (both != null && Duration > 0 && Time >= Duration) { Pause(); Seek(0); return; }
            Changed?.Invoke();
        };
    }

    /// <param name="others">The second track, when there is one.</param>
    public void Open(string? path, string? others = null)
    {
        if (path == file && others == secondFile) return;
        // the same recording in another file (the kept copy): it stays where it was
        double at = Time;
        Close();
        secondFile = others;
        if ((file = path) == null) return;
        var p = new MediaPlayer { AutoPlay = false, AudioCategory = MediaPlayerAudioCategory.Speech };
        p.CommandManager.IsEnabled = false;   // a conversation has no place on Windows' media keys and lock screen
        p.MediaOpened += (s, _) => ui.TryEnqueue(() =>
        {
            if (player != p) return;
            Duration = p.PlaybackSession.NaturalDuration.TotalSeconds;
            if (wanted is { } to) { wanted = null; Seek(to); }
            Changed?.Invoke();
        });
        p.MediaEnded += (_, _) => ui.TryEnqueue(() => { if (player == p) { Pause(); Seek(0); } });
        p.MediaFailed += (_, e) => ui.TryEnqueue(() => { if (player == p) { Pause(); Problem = string.IsNullOrWhiteSpace(e.ErrorMessage) ? e.Error.ToString() : e.ErrorMessage.Trim(); Changed?.Invoke(); } });
        player = p;
        if (at > 0) wanted = at;
        if (others != null)
        {
            both = new Windows.Media.MediaTimelineController();
            p.TimelineController = both;
            second = new MediaPlayer { AutoPlay = false, AudioCategory = MediaPlayerAudioCategory.Speech };
            second.CommandManager.IsEnabled = false;
            second.TimelineController = both;
        }
        // the app's own handle: Windows holds a file it opened itself for a while after the player is gone, and then the recording could not go
        try
        {
            (stream, source) = Read(path!);
            p.Source = source;
            if (others != null)
            {
                (secondStream, secondSource) = Read(others);
                second!.Source = secondSource;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = e.Message; }
        Changed?.Invoke();
    }

    private static (FileStream, MediaSource) Read(string path)
    {
        var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return (s, MediaSource.CreateFromStream(s.AsRandomAccessStream(), Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".wav" => "audio/wav", ".mp3" => "audio/mpeg", ".flac" => "audio/flac", ".aac" => "audio/aac", ".wma" => "audio/x-ms-wma", _ => "audio/mp4",
        }));
    }

    /// <summary>Lets go of the files.</summary>
    public void Close()
    {
        clock.Stop();
        if (player is { } p)
        {
            player = null;
            both?.Pause();
            if (both == null) p.Pause();
            p.Source = null;
            source?.Dispose();
            p.Dispose();
            stream?.Dispose();
            if (second != null) second.Source = null;
            secondSource?.Dispose();
            second?.Dispose();
            secondStream?.Dispose();
        }
        second = null;
        secondSource = null;
        secondStream = null;
        secondFile = null;
        both = null;
        source = null;
        stream = null;
        file = null;
        wanted = null;
        Playing = false;
        Problem = null;
        Time = Duration = 0;
        Changed?.Invoke();
    }

    public void Toggle() { if (Playing) Pause(); else Play(); }

    public void Play(double? from = null)
    {
        if (player == null || Problem != null) return;
        if (from is { } at) Seek(at);
        if (both != null) both.Resume(); else player.Play();
        Playing = true;
        clock.Start();
        Changed?.Invoke();
    }

    public void Pause()
    {
        if (both != null) both.Pause(); else player?.Pause();
        Playing = false;
        clock.Stop();
        Changed?.Invoke();
    }

    public void Seek(double at)
    {
        if (player == null) return;
        if (Duration <= 0) { wanted = at; return; }
        Time = Math.Clamp(at, 0, Duration);
        if (both != null) both.Position = TimeSpan.FromSeconds(Time); else player.PlaybackSession.Position = TimeSpan.FromSeconds(Time);
        Changed?.Invoke();
    }

    public void Skip(double seconds) => Seek(Time + seconds);
}
