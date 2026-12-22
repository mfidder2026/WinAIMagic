namespace WinAIMagic.Chat;

/// <summary>An engine writes as many answers at once as it has slots: one, unless the Studio runs agents side by side (Capacity).
/// Conversations take turns here, first come first served, and only while the model writes: a conversation that waits for the
/// user's approval, or runs a command, leaves the model to the others. Each engine has its own gate, so the second engine can
/// answer while the main one writes.</summary>
public sealed class ModelGate
{
    private readonly object sync = new();
    private readonly LinkedList<(Guid Owner, TaskCompletionSource<bool> Go)> queue = new();
    private readonly List<Guid> holders = [];
    private int capacity = 1;

    /// <summary>The conversations the model writes for now.</summary>
    public IReadOnlyList<Guid> Holders { get { lock (sync) return [.. holders]; } }

    /// <summary>The first of them (the only one with one slot).</summary>
    public Guid? Holder { get { lock (sync) return holders.Count > 0 ? holders[0] : null; } }

    /// <summary>How many answers the engine writes at once (its --parallel).</summary>
    public int Capacity
    {
        get { lock (sync) return capacity; }
        set
        {
            lock (sync) capacity = Math.Max(1, value);
            Admit();
        }
    }

    /// <summary>The conversations waiting their turn, in order.</summary>
    public IReadOnlyList<Guid> Waiting
    {
        get { lock (sync) return [.. queue.Select(q => q.Owner)]; }
    }

    /// <summary>The holders or the queue changed; on whatever thread made the change.</summary>
    public event Action? Changed;

    /// <summary>Waits for the model. True: it is yours, call Release when the answer is written. False: cancelled while waiting.</summary>
    public async Task<bool> AcquireAsync(Guid owner, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return false;
        LinkedListNode<(Guid, TaskCompletionSource<bool>)>? node = null;
        lock (sync)
        {
            if (holders.Count < capacity) holders.Add(owner);
            else node = queue.AddLast((owner, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)));
        }
        Changed?.Invoke();
        if (node == null) return true;
        using var leave = ct.Register(() => Leave(node));
        return await node.Value.Item2.Task.ConfigureAwait(false);
    }

    /// <summary>The answer of `owner` is written (without an owner: the oldest holder's, as with one slot).</summary>
    public void Release(Guid? owner = null)
    {
        lock (sync)
        {
            int i = owner is { } o ? holders.IndexOf(o) : -1;
            if (i < 0) i = 0;
            if (i < holders.Count) holders.RemoveAt(i);
        }
        Admit();
    }

    /// <summary>Lets waiting conversations in while there is a free slot.</summary>
    private void Admit()
    {
        var next = new List<TaskCompletionSource<bool>>();
        lock (sync)
        {
            while (holders.Count < capacity && queue.First is { } first)
            {
                queue.RemoveFirst();
                holders.Add(first.Value.Owner);
                next.Add(first.Value.Go);
            }
        }
        foreach (var go in next) go.TrySetResult(true);
        Changed?.Invoke();
    }

    /// <summary>A cancelled wait leaves the queue (if it was still in it).</summary>
    private void Leave(LinkedListNode<(Guid, TaskCompletionSource<bool>)> node)
    {
        lock (sync)
        {
            if (node.List != queue) return;
            queue.Remove(node);
        }
        node.Value.Item2.TrySetResult(false);
        Changed?.Invoke();
    }
}
