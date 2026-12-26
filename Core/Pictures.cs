using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace GameApp.Core;

/// <summary>
/// Draws each picture once, at the exact size it is shown, with corners, blur and shading included.
/// Moving the finished picture around is then a plain copy, which keeps the app smooth without a graphics card.
/// </summary>
public static class Pictures
{
    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private static readonly SKSamplingOptions Softest = new(SKCubicResampler.Mitchell);

    /// <summary>A cover with round corners. An icon sits on a soft glow of its own colors.</summary>
    public static Bitmap Card(SKImage? picture, bool isIcon, int width)
    {
        var height = width * 3 / 2;
        using var surface = Canvas(width, height);
        var canvas = surface.Canvas;
        using var shape = new SKRoundRect(new SKRect(0, 0, width, height), width * 0.114f);
        canvas.ClipRoundRect(shape, antialias: true);

        if (picture is null || isIcon) canvas.Clear(new SKColor(0x22, 0x24, 0x29));
        if (picture is not null && !isIcon) canvas.DrawImage(picture, Fill(picture, width, height, 0.5f), Smooth);
        if (picture is not null && isIcon)
        {
            DrawSoft(canvas, picture, new SKRect(width * -0.45f, height * -0.2f, width * 1.45f, height * 1.2f), 0.62f);
            var size = width * 0.56f;
            canvas.DrawImage(picture, SKRect.Create((width - size) / 2, height * 0.42f - size / 2, size, size), Smooth);
        }
        return Finish(surface);
    }

    /// <summary>The full window behind a game: its art on top, melting into a dark color taken from the cover.</summary>
    public static Bitmap Backdrop(SKImage? wide, SKImage? cover, int width, int height)
    {
        using var surface = Canvas(width, height);
        var canvas = surface.Canvas;
        var ground = Ground(cover ?? wide);
        canvas.Clear(ground);

        var art = new SKRect(0, 0, width, height * 0.79f);
        canvas.Save();
        canvas.ClipRect(art);
        if (wide is not null) canvas.DrawImage(wide, Fill(wide, art.Width, art.Height, 0.22f), Smooth);
        else if (cover is not null) DrawSoft(canvas, cover, Fill(cover, art.Width, art.Height, 0.3f), 0.8f);
        canvas.Restore();

        Shade(canvas, width, height, new SKPoint(0, height),
            [SKColors.Black.WithAlpha(110), SKColors.Black.WithAlpha(0), ground.WithAlpha(0), ground], [0, 0.25f, 0.25f, 0.78f]);
        Shade(canvas, width, height, new SKPoint(width, 0), [ground.WithAlpha(215), ground.WithAlpha(0)], [0, 0.6f]);
        return Finish(surface);
    }

    /// <summary>A very dark version of the picture's main color.</summary>
    private static SKColor Ground(SKImage? picture)
    {
        if (picture is null) return new SKColor(0x12, 0x13, 0x15);
        using var small = Shrink(picture, 24);
        double x = 0, y = 0, strength = 0;
        foreach (var color in small.Pixels)
        {
            color.ToHsl(out var hue, out var saturation, out var light);
            var weight = saturation / 100 * (1 - Math.Abs(light / 50 - 1)) * color.Alpha / 255;
            x += Math.Cos(hue * Math.PI / 180) * weight;
            y += Math.Sin(hue * Math.PI / 180) * weight;
            strength += weight;
        }
        var main = (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
        return SKColor.FromHsl((float)main, (float)Math.Min(34, 180 * strength / small.Pixels.Length), 8);
    }

    // Blurs a tiny copy and stretches it, which looks the same as a wide blur and costs almost nothing.
    private static void DrawSoft(SKCanvas canvas, SKImage picture, SKRect target, float brightness)
    {
        using var small = Shrink(picture, 48);
        using var blurred = new SKBitmap(small.Info);
        using (var draw = new SKCanvas(blurred))
        using (var blur = SKImageFilter.CreateBlur(3.5f, 3.5f, SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { ImageFilter = blur })
        {
            draw.Clear();
            draw.DrawBitmap(small, 0, 0, paint);
        }
        using var image = SKImage.FromBitmap(blurred);
        using var dim = SKColorFilter.CreateColorMatrix(
            [brightness, 0, 0, 0, 0, 0, brightness, 0, 0, 0, 0, 0, brightness, 0, 0, 0, 0, 0, 1, 0]);
        using var soft = new SKPaint { ColorFilter = dim, IsDither = true };
        canvas.DrawImage(image, target, Softest, soft);
    }

    private static SKBitmap Shrink(SKImage picture, int width)
    {
        var small = new SKBitmap(width, Math.Max(1, width * picture.Height / picture.Width), SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(small);
        canvas.Clear();
        canvas.DrawImage(picture, new SKRect(0, 0, small.Width, small.Height), Smooth);
        return small;
    }

    private static void Shade(SKCanvas canvas, int width, int height, SKPoint end, SKColor[] colors, float[] stops)
    {
        using var shader = SKShader.CreateLinearGradient(SKPoint.Empty, end, colors, stops, SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader, IsDither = true };
        canvas.DrawRect(0, 0, width, height, paint);
    }

    /// <summary>Where to draw a picture so it covers the whole area; <paramref name="down"/> picks which part stays in view.</summary>
    private static SKRect Fill(SKImage picture, float width, float height, float down)
    {
        var scale = Math.Max(width / picture.Width, height / picture.Height);
        float w = picture.Width * scale, h = picture.Height * scale;
        return SKRect.Create((width - w) / 2, (height - h) * down, w, h);
    }

    private static SKSurface Canvas(int width, int height) =>
        SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));

    private static Bitmap Finish(SKSurface surface)
    {
        using var pixels = surface.PeekPixels();
        return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, pixels.GetPixels(),
            new PixelSize(pixels.Width, pixels.Height), new Vector(96, 96), pixels.RowBytes);
    }
}
