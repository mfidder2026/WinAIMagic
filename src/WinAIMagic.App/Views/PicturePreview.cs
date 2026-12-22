using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace WinAIMagic.App.Views;

/// <summary>A picture on a checkered ground, so what is transparent shows. A small one grows by whole steps and stays sharp: WinUI only
/// enlarges with blurring, so the pixels of a sprite of 24 x 21 are repeated here, on the pixels of the screen.</summary>
public sealed partial class PicturePreview : Grid
{
    private const int Cell = 8, Space = 12, MostSteps = 8, SmallPicture = 1_000_000;
    private readonly Image ground = new() { Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Opacity = 0.3 };
    private readonly Image picture = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private BitmapImage? whole;
    /// <summary>The pixels of a small picture (BGRA), and how many times each is repeated in what is shown.</summary>
    private byte[]? pixels;
    private int repeated, turn;

    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }

    public PicturePreview()
    {
        // a canvas does not make the panel as large as what lies in it
        var back = new Canvas();
        back.Children.Add(ground);
        Children.Add(back);
        Children.Add(picture);
        SizeChanged += (_, _) => Arrange();
    }

    /// <summary>Shows the file; false when Windows has no reader for it, or when it is no picture. The file is not kept open.</summary>
    public async Task<bool> Show(string path)
    {
        int mine = ++turn;
        try
        {
            var bytes = await Task.Run(() => Read(path));
            using var stream = new MemoryStream(bytes).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            var frame = await decoder.GetFrameAsync(0);
            // an icon holds the same picture in several sizes: the largest one
            if (decoder.DecoderInformation.CodecId == BitmapDecoder.IcoDecoderId)
                for (uint i = 1; i < decoder.FrameCount; i++)
                    if (await decoder.GetFrameAsync(i) is var f && f.PixelWidth > frame.PixelWidth) frame = f;
            bool moves = decoder.DecoderInformation.CodecId == BitmapDecoder.GifDecoderId && decoder.FrameCount > 1;
            byte[]? small = null;
            if (!moves && (long)frame.PixelWidth * frame.PixelHeight <= SmallPicture)
                small = (await frame.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
            stream.Seek(0);
            var image = new BitmapImage();
            if (frame.OrientedPixelWidth > 4096) image.DecodePixelWidth = 4096;
            await image.SetSourceAsync(stream);
            if (mine != turn) return true;
            (whole, pixels, repeated) = (image, small, 0);
            (PixelWidth, PixelHeight) = ((int)frame.OrientedPixelWidth, (int)frame.OrientedPixelHeight);
            Arrange();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException or OutOfMemoryException)
        {
            if (mine == turn) Clear();
            return false;
        }
    }

    public void Clear()
    {
        turn++;
        (whole, pixels, picture.Source, PixelWidth, PixelHeight) = (null, null, null, 0, 0);
    }

    private static byte[] Read(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var o = new MemoryStream();
        f.CopyTo(o);
        return o.ToArray();
    }

    private void Arrange()
    {
        Checkered();
        if (whole == null || PixelWidth == 0 || PixelHeight == 0 || ActualWidth <= 2 * Space || ActualHeight <= 2 * Space) return;
        double screen = XamlRoot?.RasterizationScale ?? 1;
        double fit = Math.Min((ActualWidth - 2 * Space) * screen / PixelWidth, (ActualHeight - 2 * Space) * screen / PixelHeight);
        double scale = fit < 1 ? fit : Math.Max(Math.Floor(Math.Min(fit, MostSteps * screen)), 1);
        picture.Width = PixelWidth * scale / screen;
        picture.Height = PixelHeight * scale / screen;
        if (fit < 1 || pixels == null)
        {
            repeated = 0;
            picture.Source = whole;
        }
        else if (repeated != (int)scale)
        {
            repeated = (int)scale;
            picture.Source = Enlarged(pixels, PixelWidth, PixelHeight, repeated);
        }
    }

    private static WriteableBitmap Enlarged(byte[] from, int width, int height, int times)
    {
        var to = new byte[from.Length * times * times];
        int row = width * 4 * times;
        for (int y = 0; y < height; y++)
        {
            int start = y * times * row;
            for (int x = 0; x < width * times; x++)
                from.AsSpan((y * width + x / times) * 4, 4).CopyTo(to.AsSpan(start + x * 4));
            for (int again = 1; again < times; again++) to.AsSpan(start, row).CopyTo(to.AsSpan(start + again * row));
        }
        return Bitmap(to, width * times, height * times);
    }

    /// <summary>The ground, drawn again only when the panel became larger than what there is.</summary>
    private void Checkered()
    {
        int width = (int)Math.Ceiling(ActualWidth), height = (int)Math.Ceiling(ActualHeight);
        if (width == 0 || height == 0 || ground.Source is WriteableBitmap now && now.PixelWidth >= width && now.PixelHeight >= height)
        {
            Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, width, height) };
            return;
        }
        (width, height) = ((width / 256 + 1) * 256, (height / 256 + 1) * 256);
        var o = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                if ((x / Cell + y / Cell) % 2 == 0) o.AsSpan((y * width + x) * 4, 4).Fill(0x80);
        ground.Source = Bitmap(o, width, height);
        Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, ActualWidth, ActualHeight) };
    }

    private static WriteableBitmap Bitmap(byte[] bgra, int width, int height)
    {
        var b = new WriteableBitmap(width, height);
        using (var s = b.PixelBuffer.AsStream()) s.Write(bgra);
        b.Invalidate();
        return b;
    }
}
