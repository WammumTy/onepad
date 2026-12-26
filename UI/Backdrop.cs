using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameApp.Core;

namespace GameApp.UI;

/// <summary>Fills the window with the chosen game's art, fading from one game to the next.</summary>
public sealed class Backdrop : Control
{
    public static readonly StyledProperty<GameItem?> ItemProperty = AvaloniaProperty.Register<Backdrop, GameItem?>(nameof(Item));

    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(90);
    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(180);

    private Bitmap? _current;
    private Bitmap? _previous;
    private GameItem? _shown;
    private double _fade = 1;
    private TimeSpan? _fadeStart;
    private int _version;

    static Backdrop() => AffectsRender<Backdrop>(BoundsProperty);

    public GameItem? Item
    {
        get => GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        if (_fade < 1 && _previous is not null) context.DrawImage(_previous, area);
        if (_current is null) return;
        using (context.PushOpacity(_fade)) context.DrawImage(_current, area);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemProperty || (change.Property == BoundsProperty && SizeInPixels() != _current?.PixelSize))
            _ = RedrawAsync();
    }

    private PixelSize SizeInPixels() => PixelSize.FromSize(Bounds.Size, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);

    private async Task RedrawAsync()
    {
        var version = ++_version;
        // Skip the games that only fly past while scrolling, and the sizes in between while resizing.
        if (_current is not null) await Task.Delay(Settle);
        var size = SizeInPixels();
        if (version != _version || size.Width < 1 || size.Height < 1) return;

        var item = Item;
        Bitmap? drawn = null;
        if (item is not null)
        {
            var game = item.Game;
            drawn = await Task.Run(async () =>
            {
                using var wide = await Covers.WideAsync(game);
                var (cover, _) = await Covers.CoverAsync(game);
                using (cover) return Pictures.Backdrop(wide, cover, size.Width, size.Height);
            });
        }
        if (version != _version)
        {
            drawn?.Dispose();
            return;
        }

        _previous?.Dispose();
        _previous = _current;
        _current = drawn;
        _fade = _shown == item || !Motion.Enabled ? 1 : 0;
        _fadeStart = null;
        _shown = item;
        if (_fade < 1) TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Fade);
        else DropPrevious();
        InvalidateVisual();
    }

    private void Fade(TimeSpan now)
    {
        if (_fade >= 1) return;
        _fadeStart ??= now;
        _fade = Math.Min(1, (now - _fadeStart.Value) / FadeTime);
        if (_fade >= 1) DropPrevious();
        else TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Fade);
        InvalidateVisual();
    }

    private void DropPrevious()
    {
        _previous?.Dispose();
        _previous = null;
    }
}
