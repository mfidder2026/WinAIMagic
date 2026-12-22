using Microsoft.Data.Sqlite;

namespace WinAIMagic.Chat;

/// <summary>Searching all conversations: a full-text index (SQLite FTS5) beside conversations.json. The JSON stays the only truth: the
/// index is made from it, is brought up to date when the user searches, and can be deleted at any time. (Files as the truth and an index
/// that can be thrown away is the design of github.com/tigerless-labs/agent-memory, MIT.) Its calls block: not for the UI thread.</summary>
public sealed class ConversationSearch(string file) : IDisposable
{
    /// <param name="Message">The message with the words; the conversation's own id for a hit in its title.</param>
    /// <param name="Snippet">The words found stand between \u0002 and \u0003.</param>
    public sealed record Hit(Guid Conversation, Guid Message, string Snippet, bool Mine);

    /// <summary>What the index takes of a conversation: a copy, so the reading happens away from the UI thread.</summary>
    /// <param name="Stamp">Changes whenever something in it changed.</param>
    public sealed record Source(Guid Id, string Title, string Stamp, IReadOnlyList<(Guid Message, bool Mine, string Text)> Texts)
    {
        /// <summary>Questions and answers; not the thinking, the tools' output and the app's own notes. Null: not to be found (a check
        /// of the heartbeat that is not in the sidebar either).</summary>
        public static Source? Of(Conversation c)
        {
            if (c.Hidden == true) return null;
            var texts = c.Messages.Where(m => m.Role is ChatRole.User or ChatRole.Assistant && m.Automatic != true && m.Text.Length > 0)
                .Select(m => (m.Id, m.Role == ChatRole.User, m.Text)).ToList();
            var title = c.DisplayTitle;
            return new Source(c.Id, title, $"{title}|{texts.Count}|{texts.Sum(t => (long)t.Text.Length)}|{(texts.Count > 0 ? texts[^1].Id : null)}", texts);
        }
    }

    public const char Start = '\u0002', End = '\u0003';

    private readonly object gate = new();
    private SqliteConnection? db;

    private SqliteConnection Open()
    {
        if (db != null) return db;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try { return db = Connect(); }
        catch (SqliteException)
        {
            // a damaged index: it holds nothing of its own, so it is made again
            Discard();
            return db = Connect();
        }
    }

    private SqliteConnection Connect()
    {
        // without the pool: a closed index leaves the file alone, so it can be deleted
        var made = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        try
        {
            made.Open();
            using var setup = made.CreateCommand();
            // what is deleted is overwritten, in the file and in the index
            // (the count first: it reads the file, so a damaged one fails here)
            setup.CommandText = """
                SELECT count(*) FROM sqlite_master;
                PRAGMA secure_delete = ON;
                CREATE TABLE IF NOT EXISTS seen (conversation TEXT PRIMARY KEY, stamp TEXT NOT NULL);
                CREATE VIRTUAL TABLE IF NOT EXISTS texts USING fts5(text, conversation UNINDEXED, message UNINDEXED, mine UNINDEXED,
                    tokenize = 'unicode61 remove_diacritics 2', prefix = '2 3');
                INSERT INTO texts(texts, rank) VALUES('secure-delete', 1);
                """;
            setup.ExecuteNonQuery();
            return made;
        }
        catch
        {
            made.Dispose();
            throw;
        }
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, params string[] values)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("$" + (i + 1), values[i]);
        return command;
    }

    /// <summary>Brings the index up to these conversations: only what changed is read again, and what is gone goes.</summary>
    public void Update(IReadOnlyList<Source> sources)
    {
        lock (gate)
        {
            var db = Open();
            var seen = new Dictionary<string, string>();
            using (var all = Command(db, "SELECT conversation, stamp FROM seen"))
            using (var rows = all.ExecuteReader())
                while (rows.Read()) seen[rows.GetString(0)] = rows.GetString(1);
            var changed = sources.Where(s => seen.GetValueOrDefault(s.Id.ToString()) != s.Stamp).ToList();
            var gone = seen.Keys.Except(sources.Select(s => s.Id.ToString())).ToList();
            if (changed.Count == 0 && gone.Count == 0) return;
            using var work = db.BeginTransaction();
            foreach (var id in gone.Concat(changed.Select(s => s.Id.ToString())).Where(seen.ContainsKey)) Forget(db, id);
            using var add = Command(db, "INSERT INTO texts(text, conversation, message, mine) VALUES($1, $2, $3, $4)", "", "", "", "");
            void Add(string text, Guid conversation, string message, string mine)
            {
                // (a zero byte would end the text for SQLite)
                add.Parameters[0].Value = text.Replace('\0', ' ');
                add.Parameters[1].Value = conversation.ToString();
                add.Parameters[2].Value = message;
                add.Parameters[3].Value = mine;
                add.ExecuteNonQuery();
            }
            foreach (var s in changed)
            {
                Add(s.Title, s.Id, "", "t");
                foreach (var (message, mine, text) in s.Texts) Add(text, s.Id, message.ToString(), mine ? "1" : "0");
                using var done = Command(db, "INSERT INTO seen VALUES($1, $2)", s.Id.ToString(), s.Stamp);
                done.ExecuteNonQuery();
            }
            work.Commit();
        }
    }

    private static void Forget(SqliteConnection db, string id)
    {
        foreach (var table in new[] { "texts", "seen" })
        {
            using var delete = Command(db, $"DELETE FROM {table} WHERE conversation = $1", id);
            delete.ExecuteNonQuery();
        }
    }

    /// <summary>A deleted conversation is out of the index at once, not at the next search.</summary>
    public void Remove(Guid id)
    {
        lock (gate)
        {
            if (!File.Exists(file)) return;
            try { Forget(Open(), id.ToString()); }
            catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Every word must be there; the last one may still be half typed. Null: too little to search for.</summary>
    public static string? Query(string typed)
    {
        var words = new List<string>();
        int start = -1;
        for (int i = 0; i <= typed.Length; i++)
        {
            bool part = i < typed.Length && char.IsLetterOrDigit(typed[i]);
            if (part && start < 0) start = i;
            if (!part && start >= 0) { words.Add(typed[start..i]); start = -1; }
        }
        if (words.Count == 0 || (words.Count == 1 && words[0].Length < 2)) return null;
        return string.Join(" ", words.Select(w => $"\"{w}\"")) + "*";
    }

    public IReadOnlyList<Hit> Find(string typed, int limit = 80)
    {
        if (Query(typed) is not { } query) return [];
        lock (gate)
        {
            var hits = new List<Hit>();
            using var find = Command(Open(), "SELECT conversation, message, snippet(texts, 0, char(2), char(3), '…', 14), mine FROM texts "
                + $"WHERE texts MATCH $1 ORDER BY rank LIMIT {limit}", query);
            using var rows = find.ExecuteReader();
            while (rows.Read())
            {
                if (!Guid.TryParse(rows.GetString(0), out var c)) continue;
                hits.Add(new Hit(c, Guid.TryParse(rows.GetString(1), out var m) ? m : c, rows.GetString(2), rows.GetString(3) == "1"));
            }
            return hits;
        }
    }

    /// <summary>The pieces of a snippet as one line, each with whether it was found.</summary>
    public static IReadOnlyList<(string Text, bool Found)> Marked(string snippet)
    {
        var pieces = new List<(string, bool)>();
        bool found = false;
        int from = 0;
        for (int i = 0; i <= snippet.Length; i++)
        {
            if (i < snippet.Length && snippet[i] is not (Start or End)) continue;
            if (i > from) pieces.Add((snippet[from..i].ReplaceLineEndings(" "), found));
            if (i < snippet.Length) found = snippet[i] == Start;
            from = i + 1;
        }
        return pieces;
    }

    /// <summary>Throws the index away, after a search that failed: the next one makes it again.</summary>
    public void Discard()
    {
        lock (gate)
        {
            Dispose();
            try { foreach (var end in new[] { "", "-journal" }) File.Delete(file + end); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Dispose()
    {
        lock (gate) { db?.Dispose(); db = null; }
    }
}
