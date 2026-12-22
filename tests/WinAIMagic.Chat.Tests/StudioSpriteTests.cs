using System.Text.Json.Nodes;
using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Chat.Tests;

/// <summary>draw_image: a picture of the image model to a C64 sprite. The names follow the Mac's tests.</summary>
public class StudioSpriteTests : ChatTest
{
    /// <summary>A picture on magenta with rectangles of a colour.</summary>
    private static SpritePicture Picture(int w, int h, params (int X, int Y, int W, int H, Rgb Color)[] parts)
    {
        var pixels = Enumerable.Repeat(new Rgb(255, 0, 255), w * h).ToArray();
        foreach (var p in parts)
            for (int y = p.Y; y < p.Y + p.H; y++)
                for (int x = p.X; x < p.X + p.W; x++) pixels[y * w + x] = p.Color;
        return new SpritePicture(w, h, pixels);
    }

    private static List<string> Rows(int columns, params (int Row, string Text)[] rows)
    {
        var all = Enumerable.Repeat(new string('.', columns), 21).ToList();
        foreach (var (row, text) in rows) all[row] = text;
        return all;
    }

    [Fact]
    public void AFigureBecomesAMulticolourSprite()
    {
        // a green body with a yellow head and black feet, in the middle of a 240 x 240 picture
        var p = Picture(240, 240, (90, 40, 60, 40, new Rgb(190, 200, 110)), (80, 80, 80, 100, new Rgb(90, 140, 70)), (80, 180, 80, 20, new Rgb(0, 0, 0)));
        var s = SpriteConverter.Convert(p, SpriteFormat.C64Multicolor)!;
        Assert.Equal(21, s.Rows.Count);
        Assert.All(s.Rows, r => Assert.Equal(12, r.Length));
        Assert.Equal([0, 5, 7], s.Colors.Order());   // black, green and yellow of the 16
        char Letter(int color) => "ABC"[s.Colors.ToList().IndexOf(color)];
        Assert.All(s.Rows[0].Where(c => c != '.'), c => Assert.Equal(Letter(7), c));   // the head on top is yellow
        Assert.Contains(Letter(0), s.Rows[20]);   // the feet at the bottom are black
        Assert.Contains(Letter(5), s.Rows[10]);
        Assert.StartsWith(".", s.Rows[10]);   // the narrow figure is centred: transparent at the sides
        Assert.Equal(63, s.Bytes.Length);
    }

    [Fact]
    public void TheBytesFollowTheC64()
    {
        // one row: A B C . then transparent; 01 10 11 00 = $6c
        var s = new PixelSprite(SpriteFormat.C64Multicolor, [0, 5, 7], Rows(12, (0, "ABC.........")));
        Assert.Equal([0x6c, 0, 0], s.Bytes.Take(3));
        Assert.All(s.Bytes.Skip(3), b => Assert.Equal(0, b));
        Assert.Equal([0x80, 0xff, 0x01], new PixelSprite(SpriteFormat.C64Hires, [1], Rows(24, (0, "A.......AAAAAAAA.......A"))).Bytes.Take(3));
        Assert.Contains("01, shared $D025", s.Text);
    }

    [Fact]
    public void TidyingRemovesLoosePixelsAndFillsHoles()
    {
        var t = SpriteConverter.Tidy(new PixelSprite(SpriteFormat.C64Multicolor, [0, 5, 7], Rows(12,
            (0, "A..........."),     // alone: goes
            (5, "...BBB......"),
            (6, "...B.B......"),     // a hole inside: filled with B
            (7, "...BCB......"),     // C with B on three sides only: stays
            (8, "...BBB......"))));
        Assert.Equal(new string('.', 12), t.Rows[0]);
        Assert.Equal("...BBB......", t.Rows[6]);
        var speck = Rows(12, (1, "BBB........."), (2, "BCB........."), (3, "BBB........."));
        Assert.Equal("BBB.........", SpriteConverter.Tidy(new PixelSprite(SpriteFormat.C64Multicolor, [0, 5, 7], speck)).Rows[2]);
    }

    [Fact]
    public void AnEmptyPictureHasNoSprite()
    {
        Assert.Null(SpriteConverter.Convert(Picture(64, 64), SpriteFormat.C64Multicolor));
        Assert.Equal(560, SpriteConverter.Combinations(16, 3).Count);
        Assert.Equal(SpriteFormat.C64Multicolor, SpriteFormat.Named("C64 multicolor"));
        Assert.Equal(SpriteFormat.C64Hires, SpriteFormat.Named("c64_hires"));
        Assert.Null(SpriteFormat.Named("nes"));
    }

    /// <summary>The Mac's fixture, a hero FLUX.2 klein drew: the same three colours as the Mac's converter chooses.</summary>
    [Fact]
    public async Task AFluxPicture()
    {
        var p = await SpritePicture.LoadAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "flux-hero.png"));
        var s = SpriteConverter.Convert(p!, SpriteFormat.C64Multicolor)!;
        Assert.Equal([0, 5, 7], s.Colors.Order());
        Assert.InRange(string.Concat(s.Rows).Count(c => c != '.'), 81, 199);   // a figure, not a few dots, and not the whole box
        var png = await SpriteConverter.PngAsync(s);
        Assert.Equal([0x89, 0x50, 0x4e, 0x47], png.Take(4));
        // and the picture of the sprite reads back at its own size
        var file = Path.Combine(Root, "sprite.png");
        File.WriteAllBytes(file, png);
        var back = await SpritePicture.LoadAsync(file);
        Assert.Equal((192, 168), (back!.Width, back.Height));
        Assert.Null(await SpritePicture.LoadAsync(Path.Combine(Root, "none.png")));
    }

    /// <summary>The designer may draw only where it may write.</summary>
    [Fact]
    public void DrawingKeepsToTheRolesFiles()
    {
        var designer = StudioDefaults.Roles.First(r => r.Id == "vormgever");
        var run = new StudioRun(designer, Guid.NewGuid(), false) { ImageModel = "FLUX" };
        ToolCall Call(string path) => new("1", StudioTools.Draw, new JsonObject { ["description"] = "a hero", ["path"] = path }.ToJsonString());
        WorkspaceTools.Current = NewFolder("project");
        Assert.Null(run.Refusal(Call("gfx/hero.png")));
        Assert.NotNull(run.Refusal(Call("src/hero.png")));
        Assert.Contains("draw_image", designer.Prompt);
    }
}
