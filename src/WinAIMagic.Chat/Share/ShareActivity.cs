namespace WinAIMagic.Chat.Share;

public enum PeerKind { Phone, Colleague, Program }

/// <summary>Somebody who uses the shared page or /v1 now. The name is the phone's, or the address a colleague or a program came from.</summary>
public sealed record Peer(string Id, string Name, PeerKind Kind, DateTimeOffset Last);

/// <summary>Who uses the shared page right now. The page asks something every 8 seconds while it is open and in front, so a phone or a
/// colleague whose last question is under 20 seconds old is connected. A phone that locks, or goes to another app, stops asking and
/// drops off after those 20 seconds.</summary>
public sealed class Connections
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(20);
    private readonly Dictionary<string, Peer> peers = [];

    public int Count => peers.Count;

    /// <summary>Notes a request. True when this one was not connected yet; a request from someone already connected only moves the time
    /// on, so the window is not drawn again for every question.</summary>
    public bool Saw(string id, string name, PeerKind kind, DateTimeOffset now)
    {
        bool isNew = !peers.TryGetValue(id, out var before) || before.Name != name;
        peers[id] = new Peer(id, name, kind, now);
        return isNew;
    }

    /// <summary>Who has been quiet for longer than the window: they are no longer connected.</summary>
    public IReadOnlyList<Peer> Prune(DateTimeOffset now)
    {
        var gone = peers.Values.Where(p => now - p.Last > Window).ToList();
        foreach (var p in gone) peers.Remove(p.Id);
        return gone;
    }

    public bool Forget(string id) => peers.Remove(id);

    /// <summary>Phones first, then colleagues, then programs, each by name.</summary>
    public IReadOnlyList<Peer> Connected => [.. peers.Values.OrderBy(p => p.Kind).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];

    public static string PhoneId(Guid device) => "phone:" + device;
}

/// <summary>The connections as the window shows them: Changed only when someone connects or drops off, not at every request.</summary>
public sealed class ShareActivity : IDisposable
{
    private readonly object sync = new();
    private readonly Connections list = new();
    private Timer? pruning;

    public IReadOnlyList<Peer> Connected { get; private set; } = [];
    /// <summary>On any thread.</summary>
    public event Action? Changed;
    /// <summary>Called with who dropped off, so a phone's "laatst" can say when it was last there. On any thread.</summary>
    public Action<IReadOnlyList<Peer>>? OnGone { get; set; }

    public void Saw(string id, string name, PeerKind kind)
    {
        bool isNew;
        lock (sync)
        {
            isNew = list.Saw(id, name, kind, DateTimeOffset.UtcNow);
            if (isNew) Connected = list.Connected;
            // the check runs only while somebody is there
            pruning ??= new Timer(_ => Prune(DateTimeOffset.UtcNow), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }
        if (isNew) Changed?.Invoke();
    }

    public void Forget(string id)
    {
        lock (sync)
        {
            if (!list.Forget(id)) return;
            Connected = list.Connected;
        }
        Changed?.Invoke();
    }

    public void Clear()
    {
        bool had;
        lock (sync)
        {
            pruning?.Dispose();
            pruning = null;
            had = list.Count > 0;
            list.Prune(DateTimeOffset.MaxValue);
            Connected = [];
        }
        if (had) Changed?.Invoke();
    }

    /// <summary>Drops who went quiet.</summary>
    internal void Prune(DateTimeOffset now)
    {
        IReadOnlyList<Peer> gone;
        lock (sync)
        {
            gone = list.Prune(now);
            if (gone.Count > 0) Connected = list.Connected;
            if (list.Count == 0) { pruning?.Dispose(); pruning = null; }
        }
        if (gone.Count == 0) return;
        OnGone?.Invoke(gone);
        Changed?.Invoke();
    }

    public void Dispose() => Clear();
}
