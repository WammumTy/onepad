using System.Runtime.InteropServices;
using SkiaSharp;

namespace GameApp.Core;

/// <summary>Gets the large icon Windows shows for a file, shortcuts included.</summary>
public static unsafe class ShellIcon
{
    private const int Size = 256;
    private const int BiggerSizeOk = 1, IconOnly = 4;

    private static readonly EnumerationOptions ProgramSearch = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = true,
        MaxRecursionDepth = 2,
    };

    private static readonly string[] Helpers = ["crash", "unins", "setup", "redist", "report"];

    public static SKImage? Load(Game game) => FindProgram(game) is { } file ? Load(file) : null;

    /// <summary>The file that starts a game: the one the user added, or the biggest program in its folder.</summary>
    private static string? FindProgram(Game game)
    {
        if (File.Exists(game.LaunchId)) return game.LaunchId;
        if (!Directory.Exists(game.InstallDir)) return null;
        return new DirectoryInfo(game.InstallDir).EnumerateFiles("*.exe", ProgramSearch)
            .Where(f => !Helpers.Any(h => f.Name.Contains(h, StringComparison.OrdinalIgnoreCase)))
            .MaxBy(f => f.Length)?.FullName;
    }

    private static SKImage? Load(string file)
    {
        CoInitializeEx(0, 0);
        var factoryId = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"); // IShellItemImageFactory
        if (SHCreateItemFromParsingName(file, 0, in factoryId, out var factory) != 0) return null;

        nint bitmap = 0;
        try
        {
            var methods = *(nint**)factory;
            var getImage = (delegate* unmanaged[Stdcall]<nint, long, int, nint*, int>)methods[3];
            const long size = Size | (long)Size << 32;
            return getImage(factory, size, BiggerSizeOk | IconOnly, &bitmap) == 0 ? Copy(bitmap) : null;
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            Marshal.Release(factory);
        }
    }

    private static SKImage? Copy(nint bitmap)
    {
        BitmapInfo about;
        if (GetObject(bitmap, sizeof(BitmapInfo), &about) == 0) return null;
        var header = new BitmapHeader
        {
            Size = 40, Width = about.Width, Height = -about.Height, Planes = 1, BitCount = 32,
        };
        var info = new SKImageInfo(about.Width, about.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var pixels = new byte[info.BytesSize];
        var screen = GetDC(0);
        try
        {
            fixed (byte* p = pixels)
                return GetDIBits(screen, bitmap, 0, (uint)about.Height, p, &header, 0) == 0
                    ? null
                    : SKImage.FromPixelCopy(info, (nint)p);
        }
        finally
        {
            ReleaseDC(0, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Type, Width, Height, WidthBytes;
        public ushort Planes, BitsPixel;
        public nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public ushort Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
        public int Colors; // Room for the color table that GetDIBits may touch.
    }

    [DllImport("ole32.dll")] private static extern int CoInitializeEx(nint reserved, int model);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid id, out nint item);
    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(nint item, int size, BitmapInfo* result);
    [DllImport("gdi32.dll")] private static extern int DeleteObject(nint item);
    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte* bits, BitmapHeader* info, uint usage);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
}
