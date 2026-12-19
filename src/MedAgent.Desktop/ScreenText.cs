using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace MedAgent.Desktop;

/// <summary>
/// Il testo di una finestra letto dall'immagine, con l'OCR di Windows (FR-332): serve con i programmi vecchi
/// che non dichiarano i loro controlli. L'immagine resta in memoria il tempo di leggerla, mai su disco.
/// </summary>
internal static class ScreenText
{
    private const uint RenderFullContent = 2;
    private const int SourceCopy = 0x00CC0020;

    /// <summary>Due scritte sulla stessa riga ma lontane sono due cose diverse: due colonne, due pulsanti.</summary>
    private const double GapInHeights = 1.2;

    /// <summary>Le scritte della finestra con la loro posizione sullo schermo; vuoto se l'OCR non c'è.</summary>
    public static async Task<IReadOnlyList<(string Text, Rect Box)>> ReadAsync(nint window)
    {
        if (OcrEngine.TryCreateFromUserProfileLanguages() is not { } engine || Capture(window) is not { } image)
        {
            return [];
        }

        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(
            image.Pixels.AsBuffer(), BitmapPixelFormat.Bgra8, image.Width, image.Height, BitmapAlphaMode.Ignore);
        var found = new List<(string, Rect)>();
        foreach (var line in (await engine.RecognizeAsync(bitmap)).Lines)
        {
            var text = "";
            var box = Rect.Empty;
            foreach (var word in line.Words)
            {
                var place = new Rect(word.BoundingRect.X, word.BoundingRect.Y, word.BoundingRect.Width, word.BoundingRect.Height);
                if (!box.IsEmpty && place.Left - box.Right > GapInHeights * Math.Max(place.Height, box.Height))
                {
                    Add(text, box);
                    (text, box) = ("", Rect.Empty);
                }

                text = text.Length == 0 ? word.Text : text + " " + word.Text;
                box.Union(place);
            }

            Add(text, box);
        }

        return found;

        void Add(string text, Rect box)
        {
            if (text.Length > 0)
            {
                found.Add((text, new Rect(image.Left + (box.X / image.Scale), image.Top + (box.Y / image.Scale), box.Width / image.Scale, box.Height / image.Scale)));
            }
        }
    }

    /// <summary>L'immagine della finestra, anche se è coperta da un'altra; i caratteri piccoli si leggono meglio ingranditi.</summary>
    private static Image? Capture(nint window)
    {
        if (!GetWindowRect(window, out var place) || place.Right <= place.Left || place.Bottom <= place.Top)
        {
            return null;
        }

        var width = place.Right - place.Left;
        var height = place.Bottom - place.Top;
        var scale = Math.Max(width, height) * 2 <= OcrEngine.MaxImageDimension ? 2 : 1;
        if (Math.Max(width, height) > OcrEngine.MaxImageDimension)
        {
            return null;
        }

        var screen = GetDC(0);
        var source = CreateCompatibleDC(screen);
        var target = CreateCompatibleDC(screen);
        var original = CreateCompatibleBitmap(screen, width, height);
        var header = new BitmapHeader
        {
            Size = Marshal.SizeOf<BitmapHeader>(), Width = width * scale, Height = -height * scale, Planes = 1, BitCount = 32,
        };
        var large = CreateDIBSection(target, ref header, 0, out var bits, 0, 0);
        try
        {
            if (original == 0 || large == 0)
            {
                return null;
            }

            SelectObject(source, original);
            SelectObject(target, large);
            if (!PrintWindow(window, source, RenderFullContent))
            {
                return null;
            }

            _ = SetStretchBltMode(target, 4);   // media dei punti vicini
            StretchBlt(target, 0, 0, width * scale, height * scale, source, 0, 0, width, height, SourceCopy);
            _ = GdiFlush();
            var pixels = new byte[width * scale * height * scale * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return new Image(pixels, width * scale, height * scale, place.Left, place.Top, scale);
        }
        finally
        {
            DeleteDC(source);
            DeleteDC(target);
            DeleteObject(original);
            DeleteObject(large);
            _ = ReleaseDC(0, screen);
        }
    }

    private sealed record Image(byte[] Pixels, int Width, int Height, int Left, int Top, double Scale);

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out Place place);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(nint window, nint context, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint context);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint context);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint context, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint context, ref BitmapHeader header, uint usage, out nint bits, nint section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint context, nint value);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(nint context, int mode);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StretchBlt(
        nint target, int x, int y, int width, int height, nint source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, int operation);

    [DllImport("gdi32.dll")]
    private static extern int GdiFlush();

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint context);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint value);
}
