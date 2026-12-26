using System.Collections.Concurrent;

namespace WinAIMagic.Chat;

/// <summary>What the user typed and added in a conversation and has not sent: it stays with that conversation while he looks at
/// another one, as long as the app is open.</summary>
public sealed class ChatDraft
{
    public string Text { get; set; } = "";
    public List<Attachment> Attachments { get; } = [];
    /// <summary>A question sent while the model is not loaded: it loads first, and the question goes when it is there.</summary>
    public bool WaitingForModel { get; set; }
    /// <summary>Why something that was dropped or pasted did not come in.</summary>
    public string? Notice { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Text) && Attachments.Count == 0;

    private static readonly ConcurrentDictionary<Guid, ChatDraft> All = new();
    public static ChatDraft Of(Guid conversation) => All.GetOrAdd(conversation, _ => new ChatDraft());
    public static void Forget(Guid conversation) => All.TryRemove(conversation, out _);
}

/// <summary>What the chat shows of the conversation: how far it is scrolled, how high the view is, and all of the text.</summary>
public readonly record struct ChatPlace(double Top, double View, double Height)
{
    /// <summary>Whether the chat goes along with its end after the view moved from one place to the next. At the end it does. Moving up
    /// while the text did not become shorter and the window kept its size is the user, and it lets go; a text that grows only moves the
    /// end further away.</summary>
    public static bool Follows(bool now, ChatPlace from, ChatPlace to)
    {
        if (to.Height - to.Top - to.View <= 24) return true;
        if (to.Top < from.Top - 1 && to.Height >= from.Height - 1 && Math.Abs(to.View - from.View) < 1) return false;
        return now;
    }
}
