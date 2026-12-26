namespace WinAIMagic.Chat;

/// <summary>The chat as rows: a question of the user, or one answer with all its rounds. An answer of a model that works is many
/// messages (a round of thinking, text and tool calls each, and the app's own "go on" and pictures in between); shown as one, in the
/// order it came, the user can read along instead of seeing parts jump away.</summary>
public sealed record ChatItem(ChatMessage? Question, List<ChatMessage> Rounds)
{
    public Guid Id => Question?.Id ?? Rounds[0].Id;

    public bool IsAnswer => Question == null;

    public bool Contains(Guid id) => Question?.Id == id || Rounds.Exists(m => m.Id == id);

    /// <summary>Visible messages in order: each question of the user starts a new row, everything after it is the answer.</summary>
    public static List<ChatItem> Group(IEnumerable<ChatMessage> messages)
    {
        var items = new List<ChatItem>();
        var rounds = new List<ChatMessage>();
        foreach (var m in messages)
        {
            if (m.Role == ChatRole.User && m.Automatic != true)
            {
                if (rounds.Count > 0) { items.Add(new ChatItem(null, rounds)); rounds = []; }
                items.Add(new ChatItem(m, []));
            }
            else rounds.Add(m);
        }
        if (rounds.Count > 0) items.Add(new ChatItem(null, rounds));
        return items;
    }

    /// <summary>The row a message is in, for a search result that opens it: null when it is not in these messages.</summary>
    public static Guid? Row(Guid message, IEnumerable<ChatMessage> messages) => Group(messages).Find(i => i.Contains(message))?.Id;
}

public enum PartKind { Thought, Step, Text, Looked, Resumed, Error }

/// <summary>One piece of an answer, in the order it came.</summary>
public sealed record AnswerPart(PartKind Kind, string Id, string Text = "", bool Live = false, ToolActivity? Step = null, List<Attachment>? Attachments = null)
{
    /// <summary>The parts of the rounds; the last round's thinking is live while the model has not started its text.</summary>
    public static List<AnswerPart> Of(IReadOnlyList<ChatMessage> rounds, bool streaming)
    {
        var parts = new List<AnswerPart>();
        for (int n = 0; n < rounds.Count; n++)
        {
            var m = rounds[n];
            var key = m.Id.ToString();
            if (m.Role == ChatRole.User)
            {
                parts.Add(m.Attachments.Count == 0 ? new AnswerPart(PartKind.Resumed, key) : new AnswerPart(PartKind.Looked, key, Attachments: m.Attachments));
                continue;
            }
            if (m.Reasoning.Length > 0)
                parts.Add(new AnswerPart(PartKind.Thought, key + "r", m.Reasoning, streaming && n == rounds.Count - 1 && m.Text.Length == 0));
            // the text of a round comes before its tool calls: the model writes it, then asks for the tools
            if (m.Text.Length > 0) parts.Add(new AnswerPart(PartKind.Text, key + "t", m.Text));
            foreach (var a in m.Activities) parts.Add(new AnswerPart(PartKind.Step, a.Id.ToString(), a.Label, Step: a));
            if (m.Error is { } e) parts.Add(new AnswerPart(PartKind.Error, key + "e", e));
        }
        return parts;
    }

    /// <summary>Where the tail of a finished answer starts: its last text stays in view with what came after it, all before folds
    /// away. The steps after the answer, such as "WINAIMAGIC.md bijgewerkt" from learning, folded the answer itself away on the Mac
    /// in 1.14.10 (only "Gedachtegang en 28 stappen" was left). A text the model wrote before more work is no answer: then only a
    /// step or two may follow it, and no thinking.</summary>
    public static int TailStart(IReadOnlyList<AnswerPart> parts)
    {
        int t = -1;
        for (int i = parts.Count - 1; i >= 0; i--) if (parts[i].Kind == PartKind.Text) { t = i; break; }
        // (files put back afterwards are steps after the answer: they do not make it part of the work)
        if (t >= 0 && parts.Skip(t + 1).Count(p => p.Step?.Change?.Restore != true) <= 2 && !parts.Skip(t + 1).Any(p => p.Kind == PartKind.Thought)) return t;
        for (int i = parts.Count - 1; i >= 0; i--)
            if (parts[i].Kind is not (PartKind.Text or PartKind.Error)) return i + 1;
        return 0;
    }

    /// <summary>Lines of thinking shown while the model thinks, and how long a line of an earlier text may be.</summary>
    public const int GistLines = 4, GistWidth = 120;
    /// <summary>Lines of an earlier text while the model works (and of a text in the folded work).</summary>
    public const int PreviewLines = 3;
    /// <summary>Pictures under the folded work of a finished answer.</summary>
    public const int MaxPictures = 8;

    /// <summary>The id of the text shown whole while the model works: the newest. Earlier texts show their first lines; a card of
    /// several texts of code grew thousands of pixels high on the Mac and shrank by thousands when one left the window, and the chat
    /// scrolled into empty space.</summary>
    public static string? NewestText(IReadOnlyList<AnswerPart> parts) => parts.LastOrDefault(p => p.Kind == PartKind.Text)?.Id;

    /// <summary>The first lines of a text (without a code fence), and how many characters are not shown; null when it is short.</summary>
    public static (string Shown, int Hidden)? Preview(string text)
    {
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("```", StringComparison.Ordinal));
        var shown = string.Join("\n", lines.Take(PreviewLines).Select(l => l.Length > GistWidth ? l[..GistWidth] : l));
        int hidden = text.Length - shown.Length;
        return hidden > 200 ? (shown, hidden) : null;
    }

    /// <summary>The pictures among these parts, in order: what the steps made and what the model looked at, each file once (its newest
    /// copy, so a screenshot made again shows how it looks now).</summary>
    public static List<Attachment> Pictures(IEnumerable<AnswerPart> parts)
    {
        var list = new List<Attachment>();
        foreach (var p in parts)
        {
            var found = p.Kind == PartKind.Step ? p.Step?.Images ?? [] : p.Kind == PartKind.Looked ? p.Attachments ?? [] : [];
            foreach (var a in found)
            {
                list.RemoveAll(x => string.Equals(x.Filename, a.Filename, StringComparison.OrdinalIgnoreCase));
                list.Add(a);
            }
        }
        return list;
    }

    /// <summary>A text that stays as it is when the model goes on to the next one: folding a few lines away only made the chat jump.</summary>
    public bool IsShortText => Kind == PartKind.Text && Text.Length <= 1000 && Text.Count(c => c == '\n') <= 12;

    /// <summary>A finished thought without opening it: its start as one line. (While the model thinks: LiveThought.)</summary>
    public static string Gist(string text)
    {
        var flat = string.Join(" ", TextLimit.Prefix(text, 2000).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0));
        return TextLimit.Prefix(flat, 200);
    }

    /// <summary>The height of an answer that is being written: at least what it was, so the chat, which holds on to its end, does not
    /// fall down each time something in the answer folds and rise again at the next word. Never more than `most` above what is needed: a
    /// long piece that folds must not leave an empty screen.</summary>
    public static double SteadyHeight(double needed, double before, double most = 160) => Math.Max(needed, Math.Min(before, needed + most));
}

/// <summary>The thinking as it is written: always the same number of lines, so its box stands still. A long line is broken at the words,
/// from its start: what is on screen keeps its place while the model goes on.</summary>
public static class LiveThought
{
    /// <summary>The last lines of a text, broken at words after at most `columns` characters. Only the end of a long text is looked at,
    /// from a place that moves in large steps: were it to move with every word, all breaks would move too.</summary>
    public static List<string> Lines(string text, int columns, int count = AnswerPart.GistLines)
    {
        const int step = 4000;
        columns = Math.Max(20, columns);
        int at = 0;
        if (text.Length > 2 * step)
        {
            at = (text.Length / step - 1) * step;
            while (at < text.Length && !char.IsWhiteSpace(text[at])) at++;
            // (a wall without a space in it: from the place itself)
            if (at == text.Length) at = (text.Length / step - 1) * step;
        }
        var lines = new List<string>();
        var line = new System.Text.StringBuilder();
        foreach (var raw in text[at..].Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var part in raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                var word = part;
                if (line.Length > 0 && line.Length + 1 + word.Length > columns) End();
                while (word.Length > columns)
                {
                    var piece = TextLimit.Prefix(word, columns);
                    lines.Add(piece);
                    word = word[piece.Length..];
                }
                if (line.Length > 0) line.Append(' ');
                line.Append(word);
            }
            if (line.Length > 0) End();
        }
        return lines.Count <= count ? lines : lines.GetRange(lines.Count - count, count);

        void End() { lines.Add(line.ToString()); line.Clear(); }
    }
}
