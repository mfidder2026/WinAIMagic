using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinAIMagic.Studio.Meetings;

/// <summary>What stands on a sheet: shapes, lines and letters at their places. It is drawn as a picture by Windows and written as a PDF here,
/// from the same list, so that both show the same.</summary>
internal sealed class Paper(double width)
{
    internal readonly record struct Ink(byte R, byte G, byte B)
    {
        public static Ink Of(double r, double g, double b) => new((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
        /// <summary>This much white over it.</summary>
        public Ink Lighter(double white) => new((byte)(R + (255 - R) * white), (byte)(G + (255 - G) * white), (byte)(B + (255 - B) * white));
        public static readonly Ink White = new(255, 255, 255), Black = new(0, 0, 0);
    }

    internal abstract record Mark;
    internal sealed record Box(Rect At, double Round, Ink Fill, Ink? FillTo = null) : Mark;
    /// <summary>A line with round ends.</summary>
    internal sealed record Stroke(IReadOnlyList<Point> Points, double Wide, Ink Colour) : Mark;
    internal sealed record Letters(GlyphTypeface Font, double Size, double X, double Baseline, ushort[] Glyphs, string[] Text, Ink Colour) : Mark;

    public double Width { get; } = width;
    public double Height { get; set; }
    public List<Mark> Marks { get; } = [];

    // MARK: - letters

    internal enum Face { Regular, Italic, Semibold, Bold }
    internal sealed record Run(string Text, Face Face, double Size, Ink Colour);

    /// <summary>Segoe UI may be put into a document; what it does not have comes from the others.</summary>
    internal static class Fonts
    {
        private static readonly Dictionary<string, GlyphTypeface?> known = [];
        private static readonly string[] others = ["seguisym.ttf", "seguiemj.ttf", "msyh.ttc", "YuGothM.ttc", "malgun.ttf", "Nirmala.ttc", "LeelawUI.ttf", "segoeui.ttf"];

        private static GlyphTypeface? Load(string name)
        {
            lock (known)
            {
                if (known.TryGetValue(name, out var f)) return f;
                try
                {
                    var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), name);
                    f = File.Exists(file) ? new GlyphTypeface(new Uri(file)) : null;
                    if (f?.EmbeddingRights is FontEmbeddingRight.RestrictedLicense) f = null;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileFormatException or NotSupportedException or ArgumentException) { f = null; }
                return known[name] = f;
            }
        }

        public static GlyphTypeface For(Face face) => Load(face switch { Face.Regular => "segoeui.ttf", Face.Italic => "segoeuii.ttf", Face.Semibold => "seguisb.ttf", _ => "segoeuib.ttf" })
            ?? Load("arial.ttf") ?? throw new NotSupportedException("no font");

        public static (GlyphTypeface Font, ushort Glyph) Find(Face face, int letter)
        {
            var own = For(face);
            if (own.CharacterToGlyphMap.TryGetValue(letter, out ushort g)) return (own, g);
            foreach (var o in others) if (Load(o) is { } f && f.CharacterToGlyphMap.TryGetValue(letter, out g)) return (f, g);
            return (own, 0);
        }
    }

    internal static double Measure(string text, Face face, double size)
    {
        double w = 0;
        foreach (var r in text.EnumerateRunes())
        {
            var (f, g) = Fonts.Find(face, r.Value);
            w += f.AdvanceWidths[g] * size;
        }
        return w;
    }

    /// <summary>One line; returns where it ends.</summary>
    internal static double Write(List<Mark> to, string text, Face face, double size, Ink colour, double x, double baseline)
    {
        GlyphTypeface? font = null;
        var glyphs = new List<ushort>();
        var letters = new List<string>();
        double from = x;
        void Flush() { if (font != null && glyphs.Count > 0) to.Add(new Letters(font, size, from, baseline, [.. glyphs], [.. letters], colour)); glyphs.Clear(); letters.Clear(); from = x; }
        foreach (var r in text.EnumerateRunes())
        {
            var (f, g) = Fonts.Find(face, r.Value);
            if (f != font) { Flush(); font = f; }
            glyphs.Add(g);
            letters.Add(r.ToString());
            x += f.AdvanceWidths[g] * size;
        }
        Flush();
        return x;
    }

    internal sealed record Row(IReadOnlyList<(string Text, Run Run)> Pieces, double Height, double Baseline);

    private enum Join { Start, Space, Soft, Tight }
    private sealed record Atom(string Text, Join Before, Run Run);

    /// <summary>Divides text over lines of this width. A word that is wider than a line is divided too: at its soft hyphens, or else anywhere.
    /// Nothing is ever cut off.</summary>
    internal static List<Row> Rows(IReadOnlyList<Run> runs, double width, double extra = 0)
    {
        var atoms = new List<Atom>();
        var join = Join.Start;
        foreach (var run in runs)
        {
            var now = new StringBuilder();
            void Done(Join next) { if (now.Length > 0) { atoms.Add(new(now.ToString(), join, run)); now.Clear(); join = next; } else if (next == Join.Space && join != Join.Start) join = next; }
            foreach (char c in run.Text)
            {
                if (char.IsWhiteSpace(c) && c != '\u00A0') Done(Join.Space);
                else if (c == '\u00AD') Done(Join.Soft);
                else { now.Append(c); if (c is '-' or '/') Done(Join.Tight); }
            }
            Done(Join.Tight);
        }
        var rows = new List<Row>();
        var line = new List<(string Text, Run Run)>();
        double used = 0;
        void Put(string s, Run run)
        {
            if (line.Count > 0 && ReferenceEquals(line[^1].Run, run)) line[^1] = (line[^1].Text + s, run); else line.Add((s, run));
            used += Measure(s, run.Face, run.Size);
        }
        void End()
        {
            if (line.Count == 0) return;
            double size = line.Max(p => p.Run.Size);
            var font = Fonts.For(Face.Regular);
            rows.Add(new([.. line], font.Height * size + extra, font.Baseline * size));
            line.Clear();
            used = 0;
        }
        for (int i = 0; i < atoms.Count; i++)
        {
            var a = atoms[i];
            double own = Measure(a.Text, a.Run.Face, a.Run.Size), hyphen = i + 1 < atoms.Count && atoms[i + 1].Before == Join.Soft ? Measure("-", a.Run.Face, a.Run.Size) : 0;
            double space = a.Before == Join.Space && line.Count > 0 ? Measure(" ", a.Run.Face, a.Run.Size) : 0;
            if (line.Count > 0 && used + space + own + hyphen > width)
            {
                if (a.Before == Join.Soft) Put("-", atoms[i - 1].Run);
                End();
                space = 0;
            }
            if (space > 0) Put(" ", a.Run);
            if (own + hyphen <= width) { Put(a.Text, a.Run); continue; }
            foreach (var r in a.Text.EnumerateRunes())
            {
                var s = r.ToString();
                if (line.Count > 0 && used + Measure(s, a.Run.Face, a.Run.Size) + hyphen > width) End();
                Put(s, a.Run);
            }
        }
        End();
        return rows;
    }

    internal static void Draw(List<Mark> to, Row row, double x, double top)
    {
        foreach (var (text, run) in row.Pieces) x = Write(to, text, run.Face, run.Size, run.Colour, x, top + row.Baseline);
    }

    /// <summary>Writes text here and returns how high it is.</summary>
    internal double Text(IReadOnlyList<Run> runs, double x, double top, double width, double extra = 0)
    {
        double y = top;
        foreach (var row in Rows(runs, width, extra)) { Draw(Marks, row, x, y); y += row.Height; }
        return y - top;
    }

    // MARK: - a picture

    /// <summary>A PNG with this many pixels for each point. Drawing wants a thread of a certain kind, so it gets one.</summary>
    internal byte[] Png(double scale)
    {
        byte[]? made = null;
        Exception? wrong = null;
        var thread = new Thread(() =>
        {
            try { made = Paint(scale); }
            catch (Exception e) { wrong = e; }
            finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true, Name = "picture" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (wrong != null) throw new InvalidOperationException(wrong.Message, wrong);
        return made!;
    }

    private byte[] Paint(double scale)
    {
        static Color C(Ink i) => Color.FromRgb(i.R, i.G, i.B);
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            d.PushTransform(new ScaleTransform(scale, scale));
            foreach (var m in Marks)
                switch (m)
                {
                    case Box b:
                        Brush fill = b.FillTo is { } to ? new LinearGradientBrush(C(b.Fill), C(to), new Point(0, 0), new Point(1, 1)) : new SolidColorBrush(C(b.Fill));
                        d.DrawRoundedRectangle(fill, null, b.At, b.Round, b.Round);
                        break;
                    case Stroke s:
                        var shape = new StreamGeometry();
                        using (var g = shape.Open()) { g.BeginFigure(s.Points[0], false, false); g.PolyLineTo([.. s.Points.Skip(1)], true, true); }
                        d.DrawGeometry(null, new Pen(new SolidColorBrush(C(s.Colour)), s.Wide) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, shape);
                        break;
                    case Letters l:
                        d.DrawGlyphRun(new SolidColorBrush(C(l.Colour)), new GlyphRun(l.Font, 0, false, l.Size, (float)scale, l.Glyphs, new Point(l.X, l.Baseline),
                            [.. l.Glyphs.Select(g => l.Font.AdvanceWidths[g] * l.Size)], null, null, null, null, null, null));
                        break;
                }
        }
        var image = new RenderTargetBitmap((int)Math.Round(Width * scale), (int)Math.Ceiling(Height * scale), 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        // without a see-through layer the file is smaller, and every program shows it the same
        var solid = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(solid));
        using var stream = new MemoryStream();
        png.Save(stream);
        return stream.ToArray();
    }

    // MARK: - a PDF

    /// <param name="pages">Each sheet, with the size of its page and how large it is drawn; null: the sheet's own size.</param>
    internal static byte[] Pdf(IEnumerable<(Paper Sheet, Size? Page)> pages, string title)
    {
        var file = new MemoryStream();
        var places = new List<long>();
        void Raw(string s) => file.Write(Encoding.Latin1.GetBytes(s));
        static string N(double v) => Math.Round(v, 3).ToString("0.###", CultureInfo.InvariantCulture);
        int Next() { places.Add(0); return places.Count; }
        void Object(int number, string body) { places[number - 1] = file.Position; Raw($"{number} 0 obj\n{body}\nendobj\n"); }
        void Stream(int number, byte[] data, string more = "")
        {
            using var packed = new MemoryStream();
            using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
            places[number - 1] = file.Position;
            Raw($"{number} 0 obj\n<</Length {packed.Length}/Filter/FlateDecode{more}>>\nstream\n");
            packed.Position = 0;
            packed.CopyTo(file);
            Raw("\nendstream\nendobj\n");
        }
        Raw("%PDF-1.7\n%âãÏÓ\n");
        int catalog = Next(), tree = Next(), info = Next();
        var fonts = new Dictionary<GlyphTypeface, (int Number, string Name, SortedDictionary<ushort, string> Used)>();
        var sheets = new List<int>();
        static string Colour(Ink i, string op) => $"{N(i.R / 255.0)} {N(i.G / 255.0)} {N(i.B / 255.0)} {op}\n";

        foreach (var (sheet, size) in pages)
        {
            var page = size ?? new Size(sheet.Width, sheet.Height);
            double scale = Math.Min(page.Width / sheet.Width, page.Height / sheet.Height);
            var c = new StringBuilder();
            var shades = new List<string>();
            var used = new HashSet<string>();
            // from the top left corner down, as the sheet counts
            c.Append($"q {N(scale)} 0 0 {N(-scale)} {N((page.Width - sheet.Width * scale) / 2)} {N(page.Height - (page.Height - sheet.Height * scale) / 2)} cm\n");
            foreach (var m in sheet.Marks)
                switch (m)
                {
                    case Box b:
                        string path;
                        double x = b.At.X, y = b.At.Y, w = b.At.Width, h = b.At.Height, r = Math.Min(b.Round, Math.Min(w, h) / 2), k = r * 0.44772;
                        if (r <= 0) path = $"{N(x)} {N(y)} {N(w)} {N(h)} re";
                        else path = $"{N(x + r)} {N(y)} m {N(x + w - r)} {N(y)} l {N(x + w - k)} {N(y)} {N(x + w)} {N(y + k)} {N(x + w)} {N(y + r)} c {N(x + w)} {N(y + h - r)} l "
                            + $"{N(x + w)} {N(y + h - k)} {N(x + w - k)} {N(y + h)} {N(x + w - r)} {N(y + h)} c {N(x + r)} {N(y + h)} l {N(x + k)} {N(y + h)} {N(x)} {N(y + h - k)} {N(x)} {N(y + h - r)} c "
                            + $"{N(x)} {N(y + r)} l {N(x)} {N(y + k)} {N(x + k)} {N(y)} {N(x + r)} {N(y)} c h";
                        if (b.FillTo is { } to)
                        {
                            c.Append($"q {path} W n /S{shades.Count} sh Q\n");
                            shades.Add($"/S{shades.Count}<</ShadingType 2/ColorSpace/DeviceRGB/Extend[true true]/Coords[{N(x)} {N(y)} {N(x + w)} {N(y + h)}]/Function<</FunctionType 2/Domain[0 1]/N 1"
                                + $"/C0[{Colour(b.Fill, "").Trim()}]/C1[{Colour(to, "").Trim()}]>>>>");
                        }
                        else c.Append(Colour(b.Fill, "rg")).Append(path).Append(" f\n");
                        break;
                    case Stroke s:
                        c.Append(Colour(s.Colour, "RG")).Append($"{N(s.Wide)} w 1 J 1 j {N(s.Points[0].X)} {N(s.Points[0].Y)} m ");
                        foreach (var p in s.Points.Skip(1)) c.Append($"{N(p.X)} {N(p.Y)} l ");
                        c.Append("S\n");
                        break;
                    case Letters l:
                        if (!fonts.TryGetValue(l.Font, out var font)) fonts[l.Font] = font = (Next(), $"F{fonts.Count}", []);
                        used.Add($"/{font.Name} {font.Number} 0 R");
                        for (int i = 0; i < l.Glyphs.Length; i++) font.Used.TryAdd(l.Glyphs[i], l.Text[i]);
                        c.Append(Colour(l.Colour, "rg")).Append($"BT /{font.Name} 1 Tf {N(l.Size)} 0 0 {N(-l.Size)} {N(l.X)} {N(l.Baseline)} Tm <");
                        foreach (ushort g in l.Glyphs) c.Append(g.ToString("X4", CultureInfo.InvariantCulture));
                        c.Append("> Tj ET\n");
                        break;
                }
            c.Append('Q');
            int content = Next(), leaf = Next();
            Stream(content, Encoding.Latin1.GetBytes(c.ToString()));
            Object(leaf, $"<</Type/Page/Parent {tree} 0 R/MediaBox[0 0 {N(page.Width)} {N(page.Height)}]/Contents {content} 0 R/Resources<</Font<<{string.Concat(used)}>>/Shading<<{string.Concat(shades)}>>>>>>");
            sheets.Add(leaf);
        }

        foreach (var (face, (number, _, used)) in fonts)
        {
            // only the letters that are used go along
            var data = face.ComputeSubset([.. used.Keys]);
            var name = "WAMAIM+" + string.Concat((face.Win32FamilyNames.Values.FirstOrDefault() ?? "Font").Where(char.IsAsciiLetterOrDigit)) + face.Weight.ToOpenTypeWeight() + (face.Style == FontStyles.Normal ? "" : "Italic");
            int child = Next(), about = Next(), bytes = Next(), unicode = Next();
            Stream(bytes, data, $"/Length1 {data.Length}");
            string M(double v) => N(v * 1000);
            Object(about, $"<</Type/FontDescriptor/FontName/{name}/Flags 4/FontBBox[-500 {M(face.Baseline - face.Height)} 2000 {M(face.Baseline)}]/ItalicAngle {(face.Style == FontStyles.Normal ? 0 : -12)}"
                + $"/Ascent {M(face.Baseline)}/Descent {M(face.Baseline - face.Height)}/CapHeight {M(face.CapsHeight)}/StemV 80/FontFile2 {bytes} 0 R>>");
            Object(child, $"<</Type/Font/Subtype/CIDFontType2/BaseFont/{name}/CIDSystemInfo<</Registry(Adobe)/Ordering(Identity)/Supplement 0>>/FontDescriptor {about} 0 R/CIDToGIDMap/Identity/DW 1000/W["
                + string.Concat(used.Keys.Select(g => $"{g}[{M(face.AdvanceWidths[g])}]")) + "]>>");
            var map = new StringBuilder("/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /U def /CMapType 2 def 1 begincodespacerange <0000> <FFFF> endcodespacerange\n");
            foreach (var part in used.Chunk(100))
                map.Append($"{part.Length} beginbfchar\n").Append(string.Concat(part.Select(u => $"<{u.Key:X4}> <{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(u.Value))}>\n"))).Append("endbfchar\n");
            Stream(unicode, Encoding.Latin1.GetBytes(map.Append("endcmap end end").ToString()));
            Object(number, $"<</Type/Font/Subtype/Type0/BaseFont/{name}/Encoding/Identity-H/DescendantFonts[{child} 0 R]/ToUnicode {unicode} 0 R>>");
        }
        Object(catalog, $"<</Type/Catalog/Pages {tree} 0 R/ViewerPreferences<</DisplayDocTitle true>>>>");
        Object(tree, $"<</Type/Pages/Count {sheets.Count}/Kids[{string.Join(" ", sheets.Select(s => $"{s} 0 R"))}]>>");
        Object(info, $"<</Title<FEFF{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(title))}>/Producer(WinAIMagic)>>");
        long start = file.Position;
        Raw($"xref\n0 {places.Count + 1}\n0000000000 65535 f \n" + string.Concat(places.Select(p => $"{p:0000000000} 00000 n \n")) + $"trailer\n<</Size {places.Count + 1}/Root {catalog} 0 R/Info {info} 0 R>>\nstartxref\n{start}\n%%EOF\n");
        return file.ToArray();
    }
}
