using System.Globalization;
using System.Text;
using System.Windows;
using WinAIMagic.Core.Support;
using WinAIMagic.Documents;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

/// <summary>A report or text as a file to pass on. Nothing here reads anything but what is handed over.</summary>
public static class MeetingExport
{
    public enum Format { Word, Pdf, Markdown, Picture, Subtitles, Sound }

    public static string Name(this Format f) => f switch
    {
        Format.Word => L("Afbeelding, verslag en transcript als Word-document…"),
        Format.Pdf => L("Afbeelding, verslag en transcript als PDF…"),
        Format.Markdown => L("Verslag en transcript als Markdown…"),
        Format.Picture => L("Afbeelding als PNG…"),
        Format.Subtitles => L("Transcript als ondertitels (SRT)…"),
        _ => L("Geluid…"),
    };

    public static string Ending(this Format f) => f switch
    {
        Format.Word => "docx", Format.Pdf => "pdf", Format.Markdown => "md", Format.Picture => "png", Format.Subtitles => "srt", _ => "m4a",
    };

    /// <summary>Whether there is what it needs.</summary>
    public static bool Fits(this Format f, bool report, bool transcript, bool sound) => f switch
    {
        Format.Word or Format.Pdf or Format.Picture => report,
        Format.Markdown => report || transcript,
        Format.Subtitles => transcript,
        _ => sound,
    };

    internal static string Made => L("Automatisch gemaakt uit een opname, op de eigen pc. Controleer wat belangrijk is.");

    // MARK: - the report as lines

    internal abstract record Line;
    internal sealed record Heading(string Text) : Line;
    internal sealed record TitleLine(string Text) : Line;
    internal sealed record Small(string Text) : Line;
    internal sealed record Lead(string Text) : Line;
    internal sealed record Body(string Text) : Line;
    internal sealed record Strong(string Text) : Line;
    /// <summary>A paragraph of the conversation.</summary>
    internal sealed record Spoken(string Who, string At, string Text) : Line;
    /// <param name="Done">A box, ticked or not; null: a plain point.</param>
    internal sealed record Point(bool? Done, string Lead, string Text, string After) : Line;

    private static string Flat(string s) => string.Join(' ', s.Pieces());

    internal static string Facts(Meeting m, MeetingTranscript? t) => string.Join(" · ", new[]
    {
        MeetingText.LongDay(m.Date) + " " + m.Date.ToString("HH:mm", MeetingText.Culture), MeetingText.Clock(m.Duration),
        t == null ? "" : string.Join(", ", t.Speakers.Select(s => Flat(t.Name(s.Id)))), m.Informed == true ? L("deelnemers geïnformeerd") : "",
    }.Where(s => s.Length > 0));

    internal static List<Line> Lines(MeetingReport r, Meeting m, MeetingTranscript? t)
    {
        string Times(List<int> sources, bool unfounded)
        {
            if (unfounded) return "(" + L("niet teruggevonden") + ")";
            var all = sources.Take(3).Select(s => t?[s]).OfType<MeetingTranscript.Segment>().Select(s => MeetingText.Clock(s.Start)).ToList();
            return all.Count == 0 ? "" : "(" + string.Join(", ", all) + ")";
        }
        IEnumerable<Line> Points(List<MeetingReport.Point> all) => all.Select(p => new Point(null, Flat(p.Lead), Flat(p.Text), Times(p.Sources, p.IsUnfounded)));
        List<Line> o = [new TitleLine(Flat(m.Title)), new Small(Facts(m, t))];
        if (r.Outcome.Length > 0) o.Add(new Lead(Flat(r.Outcome)));
        if (r.Intro.Length > 0) o.Add(new Body(Flat(r.Intro)));
        foreach (var c in r.Chapters) { o.Add(new Heading(Flat(c.Title))); o.AddRange(Points(c.Points)); }
        if (r.Decisions.Count > 0) { o.Add(new Heading(L("Besluiten"))); o.AddRange(Points(r.Decisions)); }
        if (r.Actions.Count > 0)
        {
            o.Add(new Heading(L("Acties")));
            foreach (var (name, actions) in r.ActionsPerPerson(t))
            {
                o.Add(new Strong(Flat(name ?? L("Nog niemand"))));
                foreach (var a in actions)
                {
                    var due = a.Due ?? "";
                    if (a.Day is { } day) due += " (" + MeetingText.LongDay(day) + ")";
                    o.Add(new Point(a.Done, "", Flat(a.Text) + (due.Length == 0 ? "" : ", " + Flat(due)), Times(a.Sources, a.IsUnfounded)));
                }
            }
        }
        if (r.OpenQuestions.Count > 0) { o.Add(new Heading(L("Open vragen"))); o.AddRange(Points(r.OpenQuestions)); }
        o.Add(new Small(Made));
        return o;
    }

    /// <summary>The whole conversation, nothing left out.</summary>
    internal static List<Line> Lines(MeetingTranscript t, Meeting m) =>
        [new Heading(L("Volledig transcript")), .. t.Places(m.Gaps).Select(p => p.Said is { } s ? (Line)new Spoken(Flat(t.Name(s.Speaker)), MeetingText.Clock(s.Start), Flat(s.Text)) : new Small(p.Note ?? ""))];

    // MARK: - Markdown and Word

    internal static string Markdown(IEnumerable<Line> lines, bool boxes = true)
    {
        var o = new StringBuilder();
        bool list = false;
        foreach (var l in lines)
        {
            // Word gets a sign: a task list is no list there
            var text = l switch
            {
                TitleLine x => "# " + x.Text,
                Small x => "*" + x.Text + "*",
                Heading x => "## " + x.Text,
                Lead x => "**" + x.Text + "**",
                Strong x => "**" + x.Text + "**",
                Body x => x.Text,
                Spoken x => $"**{x.Who}** ({x.At})\n\n{x.Text}",
                Point x => "- " + (x.Done is not { } d ? "" : boxes ? d ? "[x] " : "[ ] " : d ? "☑ " : "☐ ") + (x.Lead.Length == 0 ? "" : $"**{x.Lead}:** ") + x.Text + (x.After.Length == 0 ? "" : " " + x.After),
                _ => "",
            };
            o.Append(o.Length == 0 ? "" : l is Point && list ? "\n" : "\n\n").Append(text);
            list = l is Point;
        }
        return o.Append('\n').ToString();
    }

    /// <summary>The picture, the report and the whole conversation.</summary>
    private static void Word(MeetingReport r, Meeting m, MeetingTranscript? t, string to)
    {
        const string name = "afbeelding.png";
        var picture = new Infographic(r, m, t).Png();
        var text = $"![{L("Afbeelding van het verslag")}]({name})\n\n" + Markdown([.. Lines(r, m, t), .. t == null ? [] : Lines(t, m)], boxes: false);
        var made = DocxCompose.Build(null, text, to, s => s == name ? (picture, "png") : null, cover: false);
        if (made.Problems.Count > 0) throw new MeetingException(made.Problems[0]);
    }

    // MARK: - subtitles

    /// <summary>Pieces of at most two lines of 42 letters, with the time divided by the letters. The speaker is named where it changes.</summary>
    internal static string Srt(MeetingTranscript t)
    {
        static string Stamp(double s)
        {
            long ms = (long)Math.Round(Math.Max(s, 0) * 1_000);
            return string.Create(CultureInfo.InvariantCulture, $"{ms / 3_600_000:00}:{ms / 60_000 % 60:00}:{ms / 1_000 % 60:00},{ms % 1_000:000}");
        }
        var o = new StringBuilder();
        int n = 0;
        var last = "";
        foreach (var s in t.Segments)
        {
            var rows = new List<string>();
            foreach (var w in ((s.Speaker == last ? "" : t.Name(s.Speaker) + ": ") + s.Text).Pieces())
                if (rows.Count > 0 && rows[^1].Length + w.Length + 1 <= 42) rows[^1] += " " + w; else rows.Add(w);
            last = s.Speaker;
            double all = Math.Max(rows.Sum(r => r.Length), 1), length = Math.Max(s.End - s.Start, 0.5), at = s.Start;
            foreach (var part in rows.Chunk(2))
            {
                double end = at + length * part.Sum(r => r.Length) / all;
                o.Append($"{++n}\n{Stamp(at)} --> {Stamp(end)}\n{string.Join("\n", part)}\n\n");
                at = end;
            }
        }
        return o.ToString();
    }

    // MARK: - PDF

    /// <summary>A4 pages with numbers, after a page with the picture. A very high picture gets a page of its own height: on A4 its letters would be
    /// too small.</summary>
    internal static byte[] Pdf(IReadOnlyList<Line> lines, Infographic? picture = null)
    {
        const double width = 595, height = 842, side = 60, top = 64, room = width - 2 * side, low = height - top;
        Paper.Ink black = Paper.Ink.Black, grey = Paper.Ink.Of(0.38, 0.38, 0.38);
        Paper.Run Say(string s, double size, Paper.Face face = Paper.Face.Regular, Paper.Ink? c = null) => new(Infographic.Breakable(s), face, size, c ?? black);
        // every row of every paragraph: the space above it, and whether it stays with the next (a heading or a name does not stand alone at the bottom)
        var rows = new List<(Paper.Row Row, double Above, bool Stays, double Indent, string? Sign)>();
        double next = 0;
        void Add(double before, double after, bool stays, double indent, string? sign, params Paper.Run[] runs)
        {
            bool first = true;
            foreach (var row in Paper.Rows(runs, room - indent, 2)) { rows.Add((row, first ? before : 0, stays, indent, first ? sign : null)); first = false; }
            next = after;
        }
        foreach (var l in lines)
        {
            double gap = next;
            switch (l)
            {
                case TitleLine x: Add(gap, 4, false, 0, null, Say(x.Text, 24, Paper.Face.Bold)); break;
                case Small x: Add(gap + 4, 10, false, 0, null, Say(x.Text, 9.5, c: grey)); break;
                case Heading x: Add(gap + 14, 5, true, 0, null, Say(x.Text, 15, Paper.Face.Semibold)); break;
                case Lead x: Add(gap + 2, 6, false, 0, null, Say(x.Text, 12, Paper.Face.Semibold)); break;
                case Strong x: Add(gap + 6, 3, true, 0, null, Say(x.Text, 11, Paper.Face.Semibold)); break;
                case Body x: Add(gap, 6, false, 0, null, Say(x.Text, 11)); break;
                case Spoken x:
                    Add(gap + 6, 1, true, 0, null, Say(x.Who, 11, Paper.Face.Semibold), Say(" " + x.At, 9.5, c: grey));
                    Add(next, 6, false, 0, null, Say(x.Text, 11));
                    break;
                case Point x:
                    List<Paper.Run> runs = [Say(x.Text, 11)];
                    if (x.Lead.Length > 0) runs.Insert(0, Say(x.Lead + ": ", 11, Paper.Face.Semibold));
                    if (x.After.Length > 0) runs.Add(Say(" " + x.After, 9.5, c: grey));
                    Add(gap, 4, false, 18, x.Done switch { null => "•", true => "☑", _ => "☐" }, [.. runs]);
                    break;
            }
        }
        var pages = new List<(Paper, Size?)>();
        if (picture != null)
        {
            var sheet = picture.Draw();
            double fits = Math.Min((width - 40) / sheet.Width, (height - 40) / sheet.Height);
            if (fits * sheet.Width < width * 0.6) pages.Add((sheet, new Size(width, sheet.Height * width / sheet.Width)));
            else
            {
                // the same marks on a sheet as wide as the paper, with its white around it
                var around = new Paper(width / fits) { Height = height / fits };
                double dx = (around.Width - sheet.Width) / 2, dy = (around.Height - sheet.Height) / 2;
                around.Marks.AddRange(sheet.Marks.Select(m => m switch
                {
                    Paper.Box b => b with { At = new Rect(b.At.X + dx, b.At.Y + dy, b.At.Width, b.At.Height) },
                    Paper.Stroke s => s with { Points = [.. s.Points.Select(p => new System.Windows.Point(p.X + dx, p.Y + dy))] },
                    Paper.Letters s => s with { X = s.X + dx, Baseline = s.Baseline + dy },
                    _ => m,
                }));
                pages.Add((around, new Size(width, height)));
            }
        }
        for (int at = 0; at < rows.Count;)
        {
            int end = at;
            double y = top;
            while (end < rows.Count && y + (end == at ? 0 : rows[end].Above) + rows[end].Row.Height <= low) { y += (end == at ? 0 : rows[end].Above) + rows[end].Row.Height; end++; }
            if (end < rows.Count)
            {
                int back = end;
                while (back > at && rows[back - 1].Stays) back--;
                if (back > at) end = back;
            }
            end = Math.Max(end, at + 1);
            var sheet = new Paper(width) { Height = height };
            y = top;
            for (int i = at; i < end; i++)
            {
                var (row, above, _, indent, sign) = rows[i];
                if (i > at) y += above;
                if (sign != null) Paper.Write(sheet.Marks, sign, Paper.Face.Regular, 11, black, side, y + row.Baseline);
                Paper.Draw(sheet.Marks, row, side + indent, y);
                y += row.Height;
            }
            var number = (pages.Count + 1).ToString(CultureInfo.InvariantCulture);
            Paper.Write(sheet.Marks, number, Paper.Face.Regular, 9, grey, (width - Paper.Measure(number, Paper.Face.Regular, 9)) / 2, height - 34);
            pages.Add((sheet, null));
            at = end;
        }
        return Paper.Pdf(pages, lines.OfType<TitleLine>().FirstOrDefault()?.Text ?? "");
    }

    // MARK: - where it goes

    public static string FileName(string title)
    {
        var bad = Path.GetInvalidFileNameChars();
        var bare = Flat(string.Concat(title.Select(c => c is '\r' or '\n' or '\t' ? ' ' : Array.IndexOf(bad, c) >= 0 ? '-' : c)));
        var safe = bare.TrimStart('.').First(120).TrimEnd('.', ' ');
        return safe.Length == 0 ? L("Gesprek") : safe;
    }

    private static readonly string[] Clouds = ["OneDrive", "Dropbox", "Google Drive", "GoogleDrive", "iCloudDrive", "iCloud Drive", "Nextcloud", "ownCloud", "Proton Drive", "Box Sync", "SynologyDrive"];

    /// <summary>A folder that a cloud service copies: one that Windows knows as such, or one with the name of such a service.</summary>
    public static bool IsCloud(string file)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(file)) ?? "";
        foreach (var name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } root && (folder + "\\").StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return true;
        if (folder.Split('\\').Any(part => Clouds.Any(c => part.Equals(c, StringComparison.OrdinalIgnoreCase) || part.StartsWith(c + " ", StringComparison.OrdinalIgnoreCase)))) return true;
        try
        {
            if (!Directory.Exists(folder)) return false;
            var at = Windows.Storage.StorageFolder.GetFolderFromPathAsync(folder).AsTask().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            return Windows.Storage.Provider.StorageProviderSyncRootManager.GetSyncRootInformationForFolder(at) != null;
        }
        // (Windows answers with an error for a folder that is no cloud's)
        catch (Exception) { return false; }
    }

    public static async Task Write(Format format, Meeting m, MeetingReport? r, MeetingTranscript? t, string? sound, string to, CancellationToken ct = default, string? others = null)
    {
        // beside it first: what stood there goes only when the new one is whole
        var part = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(to))!, "." + Guid.NewGuid().ToString("N") + "." + format.Ending());
        try
        {
            switch (format)
            {
                case Format.Word when r != null: Word(r, m, t, part); break;
                case Format.Pdf when r != null: File.WriteAllBytes(part, Pdf([.. Lines(r, m, t), .. t == null ? [] : Lines(t, m)], new Infographic(r, m, t))); break;
                case Format.Picture when r != null: File.WriteAllBytes(part, new Infographic(r, m, t).Png()); break;
                case Format.Markdown when r != null || t != null:
                    var text = r != null ? Markdown(Lines(r, m, t)) : $"# {Flat(m.Title)}\n\n*{Facts(m, t)}*\n";
                    if (t != null) text += "\n" + Markdown(Lines(t, m));
                    File.WriteAllText(part, text);
                    break;
                case Format.Subtitles when t != null: File.WriteAllText(part, Srt(t)); break;
                case Format.Sound when sound != null:
                    if (others != null || sound.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) await MeetingAudio.Compress(sound, part, ct, others).ConfigureAwait(false);
                    else File.Copy(sound, part);
                    break;
                default: return;
            }
            File.Move(part, to, overwrite: true);
        }
        finally
        {
            try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
