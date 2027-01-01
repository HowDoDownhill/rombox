using Godot;
using System;
using System.IO;
using System.Runtime.InteropServices;

// Screenshot in the in-game menu: copies what the screen shows where the game's window is and
// saves it as a PNG in GillCube's screenshots folder. Windows only. The overlay is moved off the
// game first, so it isn't in the picture.
public static class GameScreenshot
{
    public static bool IsSupportedHere => OperatingSystem.IsWindows();

    // The game's window, in Godot's screen coordinates as GameWindowBounds gives them.
    // A shrink of 4 gives a picture a quarter as wide and high, for uses where detail doesn't matter.
    public static Image Capture(Rect2I bounds, int shrink = 1)
    {
        if (!IsSupportedHere || bounds.Size.X <= 0 || bounds.Size.Y <= 0)
        {
            return null;
        }

        int width = Math.Max(1, bounds.Size.X / shrink);
        int height = Math.Max(1, bounds.Size.Y / shrink);
        int left = bounds.Position.X + GetSystemMetrics(VirtualScreenLeft);
        int top = bounds.Position.Y + GetSystemMetrics(VirtualScreenTop);

        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr memory = CreateCompatibleDC(screen);
        IntPtr bitmap = CreateCompatibleBitmap(screen, width, height);
        IntPtr previous = SelectObject(memory, bitmap);
        var pixels = new byte[width * height * 4];

        try
        {
            bool copied = shrink == 1
                ? BitBlt(memory, 0, 0, width, height, screen, left, top, SourceCopy)
                : StretchBlt(memory, 0, 0, width, height, screen, left, top, bounds.Size.X, bounds.Size.Y, SourceCopy);

            if (!copied)
            {
                return null;
            }

            SelectObject(memory, previous);
            previous = IntPtr.Zero;

            // A negative height asks for the rows top to bottom.
            var header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32
            };

            if (GetDIBits(memory, bitmap, 0, (uint)height, pixels, ref header, 0) == 0)
            {
                return null;
            }
        }

        finally
        {
            if (previous != IntPtr.Zero)
            {
                SelectObject(memory, previous);
            }

            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }

        // Windows gives blue, green, red and an unused byte; Godot wants red, green, blue, alpha.
        for (int index = 0; index < pixels.Length; index += 4)
        {
            (pixels[index], pixels[index + 2]) = (pixels[index + 2], pixels[index]);
            pixels[index + 3] = 255;
        }

        return Image.CreateFromData(width, height, false, Image.Format.Rgba8, pixels);
    }

    // screenshots/<system>/<game> <date and time>.png under GillCube's folder. Returns the path, or
    // null when it couldn't be written.
    public static string Save(Image image, string gillCubeFolder, Game game)
    {
        string system = SafeName(game?.System?.Slug ?? "other");
        string name = SafeName(game?.Name ?? "Game");
        string folder = Path.Combine(gillCubeFolder, "screenshots", system);
        string path = Path.Combine(folder, $"{name} {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png");

        try
        {
            Directory.CreateDirectory(folder);
            return image.SavePng(path) == Error.Ok ? path : null;
        }

        catch (Exception failure)
        {
            GD.PrintErr($"[Overlay] the screenshot couldn't be saved: {failure.Message}");
            return null;
        }
    }

    private static string SafeName(string text)
    {
        foreach (char invalid in Path.GetInvalidFileNameChars())
        {
            text = text.Replace(invalid, ' ');
        }

        return text.Trim();
    }

    private const int VirtualScreenLeft = 76;
    private const int VirtualScreenTop = 77;
    private const uint SourceCopy = 0x00CC0020;

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr deviceContext);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr deviceContext);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr deviceContext, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr deviceContext, IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);

    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(IntPtr destination, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, uint operation);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr deviceContext, IntPtr bitmap, uint startLine, uint lines, byte[] bits, ref BitmapInfoHeader info, uint usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr deviceContext);
}
