using System.Numerics;
using System.Text;

namespace WinAIMagic.Chat.Share;

/// <summary>A QR code (ISO/IEC 18004) of a short text such as the pairing address: bytes, error correction M, versions 1 to 10 (at most
/// 213 bytes).</summary>
public sealed class QrCode
{
    /// <summary>Error correction M per version: all codewords, in how many blocks, and how many of each block correct errors.</summary>
    private static readonly (int Total, int Blocks, int Correction)[] Sizes =
        [(26, 1, 10), (44, 1, 16), (70, 1, 26), (100, 2, 18), (134, 2, 24), (172, 4, 16), (196, 4, 18), (242, 4, 22), (292, 5, 22), (346, 5, 26)];
    /// <summary>Where the centres of the small squares go, per version.</summary>
    private static readonly int[][] Alignment = [[], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50]];

    public int Version { get; }
    /// <summary>Modules per side, without the white border of 4 that a reader needs around it.</summary>
    public int Size { get; }
    public int Mask { get; }
    /// <summary>The dark modules, [row, column].</summary>
    public bool[,] Dark { get; }

    private readonly bool[,] taken;   // the patterns: not data, not masked

    /// <summary>Null when the text is too long.</summary>
    public static QrCode? Of(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        for (int version = 1; version <= Sizes.Length; version++)
            if (4 + (version < 10 ? 8 : 16) + 8 * bytes.Length <= 8 * DataBytes(version)) return new QrCode(version, bytes);
        return null;
    }

    private static int DataBytes(int version) => Sizes[version - 1] is var s ? s.Total - s.Blocks * s.Correction : 0;

    private QrCode(int version, byte[] text)
    {
        Version = version;
        Size = 17 + 4 * version;
        Dark = new bool[Size, Size];
        taken = new bool[Size, Size];
        DrawPatterns();
        Place(Codewords(Data(version, text), version));
        // the mask that leaves the fewest patterns a reader could take for something else
        int best = 0, least = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            Apply(mask);
            DrawFormat(mask);
            if (Penalty() is var p && p < least) (best, least) = (mask, p);
            Apply(mask);   // twice is as it was
        }
        Mask = best;
        Apply(best);
        DrawFormat(best);
    }

    // MARK: - the codewords

    /// <summary>Mode, length and the bytes, filled up to what the version holds.</summary>
    private static byte[] Data(int version, byte[] text)
    {
        var bits = new List<bool>();
        void Add(int value, int count) { for (int i = count - 1; i >= 0; i--) bits.Add((value >> i & 1) == 1); }
        Add(0b0100, 4);
        Add(text.Length, version < 10 ? 8 : 16);
        foreach (var b in text) Add(b, 8);
        int room = 8 * DataBytes(version);
        Add(0, Math.Min(4, room - bits.Count));
        Add(0, (8 - bits.Count % 8) % 8);
        for (int pad = 0xEC; bits.Count < room; pad ^= 0xEC ^ 0x11) Add(pad, 8);
        var data = new byte[bits.Count / 8];
        for (int i = 0; i < bits.Count; i++) if (bits[i]) data[i / 8] |= (byte)(0x80 >> i % 8);
        return data;
    }

    /// <summary>The data in blocks, each with its own correction, and the blocks woven together: a stain then takes a little of each.</summary>
    private static byte[] Codewords(byte[] data, int version)
    {
        var (total, count, correction) = Sizes[version - 1];
        int shorter = count - total % count, size = total / count - correction;
        var blocks = new List<byte[]>();
        for (int i = 0, at = 0; i < count; i++)
        {
            int length = size + (i < shorter ? 0 : 1);
            blocks.Add(data[at..(at + length)]);
            at += length;
        }
        var corrections = blocks.ConvertAll(b => Correction(b, correction));
        var o = new List<byte>(total);
        for (int i = 0; i <= size; i++) o.AddRange(blocks.Where(b => i < b.Length).Select(b => b[i]));
        for (int i = 0; i < correction; i++) o.AddRange(corrections.Select(c => c[i]));
        return [.. o];
    }

    /// <summary>Reed-Solomon over GF(256): the remainder of the data after division by (x - 1)(x - 2)(x - 4)…</summary>
    internal static byte[] Correction(byte[] data, int count)
    {
        var divisor = new byte[count];
        divisor[^1] = 1;
        byte root = 1;
        for (int i = 0; i < count; i++)
        {
            for (int j = 0; j < count; j++) divisor[j] = (byte)(Times(divisor[j], root) ^ (j + 1 < count ? divisor[j + 1] : 0));
            root = Times(root, 2);
        }
        var rest = new byte[count];
        foreach (var b in data)
        {
            byte factor = (byte)(b ^ rest[0]);
            for (int i = 0; i < count; i++) rest[i] = (byte)((i + 1 < count ? rest[i + 1] : 0) ^ Times(divisor[i], factor));
        }
        return rest;
    }

    private static byte Times(byte a, byte b)
    {
        int o = 0;
        for (int i = 7; i >= 0; i--) o = (o << 1) ^ ((o >> 7) * 0x11D) ^ ((b >> i & 1) * a);
        return (byte)o;
    }

    // MARK: - the drawing

    private void Set(int row, int column, bool dark)
    {
        Dark[row, column] = dark;
        taken[row, column] = true;
    }

    private void DrawPatterns()
    {
        for (int i = 0; i < Size; i++)
        {
            Set(6, i, i % 2 == 0);
            Set(i, 6, i % 2 == 0);
        }
        foreach (var (r, c) in new[] { (3, 3), (3, Size - 4), (Size - 4, 3) })
            for (int y = -4; y <= 4; y++)
                for (int x = -4; x <= 4; x++)
                    if (r + y >= 0 && r + y < Size && c + x >= 0 && c + x < Size) Set(r + y, c + x, Math.Max(Math.Abs(x), Math.Abs(y)) is not (2 or 4));
        var centres = Alignment[Version - 1];
        foreach (var r in centres)
            foreach (var c in centres)
            {
                if ((r == 6 && c == 6) || (r == 6 && c == centres[^1]) || (r == centres[^1] && c == 6)) continue;   // the large squares are there
                for (int y = -2; y <= 2; y++)
                    for (int x = -2; x <= 2; x++) Set(r + y, c + x, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
            }
        DrawFormat(0);   // keeps its place free
        if (Version < 7) return;
        int info = WithCheck(Version, 12, 0x1F25);
        for (int i = 0; i < 18; i++)
        {
            bool bit = (info >> i & 1) == 1;
            Set(i / 3, Size - 11 + i % 3, bit);
            Set(Size - 11 + i % 3, i / 3, bit);
        }
    }

    /// <summary>A value followed by the remainder of its division (BCH), so a reader can correct it.</summary>
    internal static int WithCheck(int value, int bits, int divisor)
    {
        int rest = value << bits, top = BitOperations.Log2((uint)divisor);
        for (int i = 31 - top; i >= 0; i--) if ((rest >> (i + top) & 1) == 1) rest ^= divisor << i;
        return value << bits | rest;
    }

    /// <summary>Which correction (M is 0) and which mask, twice.</summary>
    internal static int Format(int mask) => WithCheck(mask, 10, 0x537) ^ 0x5412;

    private void DrawFormat(int mask)
    {
        int info = Format(mask);
        for (int i = 0; i < 15; i++)
        {
            bool bit = (info >> i & 1) == 1;
            // around the square at the top left, past the timing line
            if (i < 6) Set(i, 8, bit);
            else if (i < 8) Set(i + 1, 8, bit);
            else Set(8, i == 8 ? 7 : 14 - i, bit);
            // and split over the other two
            if (i < 8) Set(8, Size - 1 - i, bit);
            else Set(Size - 15 + i, 8, bit);
        }
        Set(Size - 8, 8, true);
    }

    /// <summary>The bits in columns of two from the right, up and down in turn.</summary>
    private void Place(byte[] codewords)
    {
        int i = 0;
        bool up = true;
        for (int right = Size - 1; right > 0; right -= 2, up = !up)
        {
            if (right == 6) right = 5;   // the timing line
            for (int step = 0; step < Size; step++)
            {
                int row = up ? Size - 1 - step : step;
                for (int column = right; column > right - 2; column--)
                    if (!taken[row, column])
                    {
                        Dark[row, column] = i < 8 * codewords.Length && (codewords[i / 8] >> (7 - i % 8) & 1) == 1;
                        i++;
                    }
            }
        }
    }

    private void Apply(int mask)
    {
        for (int r = 0; r < Size; r++)
            for (int c = 0; c < Size; c++)
                if (!taken[r, c]) Dark[r, c] ^= mask switch
                {
                    0 => (r + c) % 2 == 0,
                    1 => r % 2 == 0,
                    2 => c % 3 == 0,
                    3 => (r + c) % 3 == 0,
                    4 => (r / 2 + c / 3) % 2 == 0,
                    5 => r * c % 2 + r * c % 3 == 0,
                    6 => (r * c % 2 + r * c % 3) % 2 == 0,
                    _ => ((r + c) % 2 + r * c % 3) % 2 == 0,
                };
    }

    private int Penalty()
    {
        int o = 0, dark = 0;
        for (int line = 0; line < Size; line++)
        {
            foreach (bool across in new[] { true, false })
            {
                bool At(int i) => across ? Dark[line, i] : Dark[i, line];
                for (int i = 0, run = 0; i < Size; i++)
                {
                    run = i > 0 && At(i) == At(i - 1) ? run + 1 : 1;
                    if (run == 5) o += 3;
                    else if (run > 5) o++;
                }
                // what looks like one of the large squares: 1011101 with four light ones before or after it
                for (int i = 0; i + 7 <= Size; i++)
                    if (At(i) && !At(i + 1) && At(i + 2) && At(i + 3) && At(i + 4) && !At(i + 5) && At(i + 6)
                        && (Light(i - 4) || Light(i + 7))) o += 40;
                bool Light(int from)
                {
                    for (int i = from; i < from + 4; i++) if (i >= 0 && i < Size && At(i)) return false;
                    return true;
                }
            }
            for (int c = 0; c < Size; c++)
            {
                if (Dark[line, c]) dark++;
                if (line > 0 && c > 0 && Dark[line, c] == Dark[line - 1, c] && Dark[line, c] == Dark[line, c - 1] && Dark[line, c] == Dark[line - 1, c - 1]) o += 3;
            }
        }
        return o + Math.Abs(dark * 20 - Size * Size * 10) / (Size * Size) * 10;
    }
}
