using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace WinAIMagic.Chat;

/// <summary>A sprite as a grid of letters: "." is transparent, A, B and C are its colours. The Studio's image tool makes one from a
/// picture of the image model, and the agent that asked for it cleans it up and writes it in the project's own format.
/// Colors: the C64 colour (0-15) of A, B and C, as many as the format has.</summary>
public sealed record PixelSprite(SpriteFormat Format, IReadOnlyList<int> Colors, IReadOnlyList<string> Rows)
{
    /// <summary>The grid with its colours, as the agent reads it.</summary>
    public string Text => Format.Legend(Colors) + "\n" + string.Join("\n", Rows);

    /// <summary>The sprite in the C64's own bytes: 3 per row, 63 in all. Multicolour: 00 transparent, 01 A ($D025), 10 B ($D027),
    /// 11 C ($D026); hires: 1 is the sprite's colour.</summary>
    public byte[] Bytes
    {
        get
        {
            var bytes = new List<byte>();
            foreach (var row in Rows)
            {
                var bits = new List<int>();
                foreach (var ch in row)
                {
                    if (Format.PixelWidth == 2)
                        bits.AddRange(ch switch { 'A' => [0, 1], 'B' => [1, 0], 'C' => [1, 1], _ => new[] { 0, 0 } });
                    else bits.Add(ch == '.' ? 0 : 1);
                }
                while (bits.Count < 24) bits.Add(0);
                for (int b = 0; b < 3; b++) bytes.Add((byte)bits.Skip(b * 8).Take(8).Aggregate(0, (sum, bit) => sum << 1 | bit));
            }
            return [.. bytes];
        }
    }
}

/// <summary>The shape of a sprite: columns of pixels that are one or two screen pixels wide, rows and colours.</summary>
public sealed record SpriteFormat(string Name, int Columns, int PixelWidth, int Rows, int ColorCount)
{
    public static readonly SpriteFormat C64Multicolor = new("c64-multicolor", 12, 2, 21, 3);
    public static readonly SpriteFormat C64Hires = new("c64-hires", 24, 1, 21, 1);
    public static readonly IReadOnlyList<SpriteFormat> All = [C64Multicolor, C64Hires];

    public static SpriteFormat? Named(string name)
    {
        var n = name.ToLowerInvariant().Replace(' ', '-').Replace('_', '-');
        return All.FirstOrDefault(f => n.StartsWith(f.Name, StringComparison.Ordinal));
    }

    /// <summary>Screen pixels across.</summary>
    public int Width => Columns * PixelWidth;

    public string Legend(IReadOnlyList<int> colors)
    {
        var names = colors.Select(c => $"{c} {C64Palette.Names[c]}").ToList();
        return ColorCount == 1
            ? $". = transparent, A = {names.FirstOrDefault() ?? "?"} (the sprite's colour, $D027+n)"
            : $". = transparent (00), A = {names[0]} (01, shared $D025), B = {names[1]} (10, the sprite's own $D027+n), C = {names[2]} (11, shared $D026)";
    }
}

/// <summary>A colour as three numbers from 0 to 255.</summary>
public readonly record struct Rgb(double R, double G, double B)
{
    public double Distance(Rgb o) => (R - o.R) * (R - o.R) + (G - o.G) * (G - o.G) + (B - o.B) * (B - o.B);
}

/// <summary>Pepto's PAL palette of the C64, in the order of its colour numbers.</summary>
public static class C64Palette
{
    public static readonly IReadOnlyList<Rgb> Colors =
    [
        new(0, 0, 0), new(255, 255, 255), new(104, 55, 43), new(112, 164, 178), new(111, 61, 134), new(88, 141, 67), new(53, 40, 121), new(184, 199, 111),
        new(111, 79, 37), new(67, 57, 0), new(154, 103, 89), new(68, 68, 68), new(108, 108, 108), new(154, 210, 132), new(108, 94, 181), new(149, 149, 149),
    ];
    public static readonly IReadOnlyList<string> Names =
        ["black", "white", "red", "cyan", "purple", "green", "blue", "yellow",
         "orange", "brown", "light red", "dark grey", "grey", "light green", "light blue", "light grey"];
}

/// <summary>The pixels of a picture, row by row.</summary>
public sealed record SpritePicture(int Width, int Height, Rgb[] Pixels)
{
    public Rgb this[int x, int y] => Pixels[y * Width + x];

    /// <summary>A picture from a file; null when it is not an image.</summary>
    public static async Task<SpritePicture?> LoadAsync(string file)
    {
        try
        {
            var data = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
            using var input = new InMemoryRandomAccessStream();
            await input.WriteAsync(data.AsBuffer());
            input.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(input);
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
            var raw = new byte[4 * w * h];
            bitmap.CopyToBuffer(raw.AsBuffer());
            var pixels = new Rgb[w * h];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Rgb(raw[i * 4 + 2], raw[i * 4 + 1], raw[i * 4]);
            return new SpritePicture(w, h, pixels);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }   // WIC reports an unknown format with its own HRESULTs
    }
}

/// <summary>From a picture of one object on a plain background to a sprite. The object is cropped and fitted into the sprite, a cell with at
/// least 45% of the object is solid, the colours are the combination of the palette that is nearest to the object's pixels, and a cell takes
/// the colour most of its pixels have. The limits come from the Mac, which tried them on FLUX.2 klein's pictures of a hero.</summary>
public static class SpriteConverter
{
    /// <summary>What the image model is asked: one object, flat colours, on magenta, which no sprite uses.</summary>
    public static string Prompt(string description, SpriteFormat format) =>
        $"8-bit pixel art game sprite of {description}. Commodore 64 style, very low resolution, big chunky pixels, only "
        + $"{format.ColorCount + 1} flat colors, no gradients, no outline glow, a single object centered and filling the frame, "
        + "on a plain solid magenta background, no text, no shadow";

    /// <summary>The sprite in a picture, or null when the picture holds nothing but its background.</summary>
    public static PixelSprite? Convert(SpritePicture p, SpriteFormat format)
    {
        // the background: the median colour of the four corners
        var corners = new List<Rgb>();
        int edge = Math.Min(8, Math.Min(p.Width / 4, p.Height / 4));
        if (edge < 1) return null;
        foreach (var (cx, cy) in new[] { (0, 0), (p.Width - edge, 0), (0, p.Height - edge), (p.Width - edge, p.Height - edge) })
            for (int y = cy; y < cy + edge; y++)
                for (int x = cx; x < cx + edge; x++) corners.Add(p[x, y]);
        double Median(Func<Rgb, double> part) => corners.Select(part).Order().ElementAt(corners.Count / 2);
        var background = new Rgb(Median(c => c.R), Median(c => c.G), Median(c => c.B));
        const double limit = 66.0 * 66.0;
        var mask = new bool[p.Width * p.Height];
        int x0 = p.Width, x1 = 0, y0 = p.Height, y1 = 0;
        for (int y = 0; y < p.Height; y++)
            for (int x = 0; x < p.Width; x++)
            {
                if (p[x, y].Distance(background) <= limit) continue;
                mask[y * p.Width + x] = true;
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x + 1); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y + 1);
            }
        if (x1 <= x0 || y1 <= y0) return null;
        int w = x1 - x0, h = y1 - y0;
        // fitted into the sprite's screen pixels, centred across and standing on the bottom
        double scale = Math.Min((double)format.Width / w, (double)format.Rows / h);
        static int Round(double v) => Math.Max(1, (int)Math.Round(v, MidpointRounding.AwayFromZero));
        int ox = (format.Width - Round(w * scale)) / 2, oy = format.Rows - Round(h * scale);
        (int X0, int X1, int Y0, int Y1)? Area(int row, int column)
        {
            double fx0 = (column * format.PixelWidth - ox) / scale, fx1 = ((column + 1) * format.PixelWidth - ox) / scale;
            double fy0 = (row - oy) / scale, fy1 = (row + 1 - oy) / scale;
            int ix0 = (int)Math.Max(0, fx0), ix1 = (int)Math.Min(w, Math.Max(fx0 + 1, fx1));
            int iy0 = (int)Math.Max(0, fy0), iy1 = (int)Math.Min(h, Math.Max(fy0 + 1, fy1));
            return ix1 > ix0 && iy1 > iy0 ? (x0 + ix0, x0 + ix1, y0 + iy0, y0 + iy1) : null;
        }
        // the object's pixels, at most some 6000 of them, for the choice of colours
        var pixels = new List<Rgb>();
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (mask[y * p.Width + x]) pixels.Add(p[x, y]);
        if (pixels.Count > 6000)
        {
            double step = pixels.Count / 6000.0;
            pixels = [.. Enumerable.Range(0, 6000).Select(i => pixels[(int)(i * step)])];
        }
        var distances = pixels.Select(px => C64Palette.Colors.Select(px.Distance).ToArray()).ToArray();
        int[] best = [];
        double bestScore = double.PositiveInfinity;
        foreach (var combination in Combinations(16, format.ColorCount))
        {
            double score = 0;
            foreach (var d in distances)
            {
                double least = double.PositiveInfinity;
                foreach (var c in combination) least = Math.Min(least, d[c]);
                score += least;
            }
            if (score < bestScore) { bestScore = score; best = combination; }
        }
        var rows = new List<string>();
        for (int r = 0; r < format.Rows; r++)
        {
            var line = new char[format.Columns];
            for (int c = 0; c < format.Columns; c++)
            {
                line[c] = '.';
                if (Area(r, c) is not { } a) continue;
                var votes = new int[best.Length];
                int covered = 0;
                for (int y = a.Y0; y < a.Y1; y++)
                    for (int x = a.X0; x < a.X1; x++)
                    {
                        if (!mask[y * p.Width + x]) continue;
                        covered++;
                        int nearest = 0;
                        for (int i = 1; i < best.Length; i++)
                            if (p[x, y].Distance(C64Palette.Colors[best[i]]) < p[x, y].Distance(C64Palette.Colors[best[nearest]])) nearest = i;
                        votes[nearest]++;
                    }
                if (covered < 0.45 * (a.X1 - a.X0) * (a.Y1 - a.Y0)) continue;
                line[c] = "ABC"[Array.IndexOf(votes, votes.Max())];
            }
            rows.Add(new string(line));
        }
        return new PixelSprite(format, best, rows);
    }

    /// <summary>The clean-up, without a model: a pixel with no neighbour goes, a hole inside the figure is filled, and a pixel whose four
    /// neighbours all have one other colour takes that colour. On the Mac a model that thought this through took 8 minutes a sprite and
    /// still gave nothing; this takes no time.</summary>
    public static PixelSprite Tidy(PixelSprite sprite)
    {
        var g = sprite.Rows.Select(r => r.ToCharArray()).ToArray();
        int h = g.Length, w = h == 0 ? 0 : g[0].Length;
        char At(int r, int c) => r >= 0 && r < h && c >= 0 && c < w ? g[r][c] : '.';
        char[] Around(int r, int c) => [At(r - 1, c), At(r + 1, c), At(r, c - 1), At(r, c + 1)];
        var next = g.Select(r => (char[])r.Clone()).ToArray();
        for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                if (g[r][c] == '.') continue;
                var n = Around(r, c);
                if (n.All(x => x == '.')) next[r][c] = '.';
                else if (n[0] != '.' && n[0] != g[r][c] && n.All(x => x == n[0])) next[r][c] = n[0];
            }
        g = next;
        next = g.Select(r => (char[])r.Clone()).ToArray();
        for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                if (g[r][c] != '.') continue;
                var n = Around(r, c);
                if (!n.Contains('.')) next[r][c] = n.GroupBy(x => x).MaxBy(x => x.Count())!.Key;
            }
        return sprite with { Rows = [.. next.Select(r => new string(r))] };
    }

    /// <summary>Every way to pick `k` of `n`, in order.</summary>
    public static IReadOnlyList<int[]> Combinations(int n, int k)
    {
        var all = new List<int[]>();
        void Walk(int start, int[] picked)
        {
            if (picked.Length == k) { all.Add(picked); return; }
            for (int i = start; i < n; i++) Walk(i + 1, [.. picked, i]);
        }
        Walk(0, []);
        return all;
    }

    /// <summary>The sprite as the C64 shows it, `scale` times enlarged, on the C64's blue: a PNG.</summary>
    public static async Task<byte[]> PngAsync(PixelSprite s, int scale = 8)
    {
        int w = s.Format.Width * scale, h = s.Format.Rows * scale;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int letter = "ABC".IndexOf(s.Rows[y / scale][x / (s.Format.PixelWidth * scale)]);
                var color = C64Palette.Colors[letter >= 0 && letter < s.Colors.Count ? s.Colors[letter] : 6];
                int i = (y * w + x) * 4;
                pixels[i] = (byte)color.B; pixels[i + 1] = (byte)color.G; pixels[i + 2] = (byte)color.R; pixels[i + 3] = 255;
            }
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)w, (uint)h, 96, 96, pixels);
        await encoder.FlushAsync();
        var result = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(result.AsBuffer(), (uint)result.Length, InputStreamOptions.None);
        return result;
    }
}
