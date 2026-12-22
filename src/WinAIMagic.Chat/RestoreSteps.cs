using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat;

public static class RestoreSteps
{
    /// <summary>Puts back what `change` did and adds that as a step to the answer `message` is part of, so it shows, can be undone, and is still
    /// there after a restart. The model hears of it with the next question (ChatClient.NoteChanges). Gives the files that could not be put
    /// back.</summary>
    public static async Task<List<string>> RestoreAsync(this ConversationStore store, FileChange change, Guid message, Guid conversation, FileSnapshots? snapshots = null)
    {
        var (made, failed) = await (snapshots ?? FileSnapshots.Shared).RestoreAsync(change);
        if (made == null) return failed;
        var names = made.Files.Select(f => f.Path).ToList();
        store.Update(conversation, c =>
        {
            if (c.Messages.Find(m => m.Id == message) is not { } m) return;
            m.Activities.Add(new ToolActivity
            {
                Label = names.Count == 1 ? L($"Teruggezet: {names[0]}") : L($"{names.Count} bestanden teruggezet"),
                Done = true, Output = string.Join("\n", names.Take(200)), Change = made,
            });
            c.Notes ??= [];
            var known = c.Notes.GetValueOrDefault("restored") is { Length: > 0 } text ? text.Split(", ").ToList() : [];
            known.AddRange(names.Take(40).Where(n => !known.Contains(n)));
            c.Notes["restored"] = string.Join(", ", known);
        });
        store.Save();
        return failed;
    }
}
