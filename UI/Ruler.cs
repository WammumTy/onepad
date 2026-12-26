using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace GameApp.UI;

/// <summary>Shows where you are in the list: one tick per game, or per few games in a long list, amber for updates. Click or drag to jump.</summary>
public sealed class Ruler : Control
{
    public static readonly StyledProperty<IReadOnlyList<GameItem>> ItemsProperty =
        AvaloniaProperty.Register<Ruler, IReadOnlyList<GameItem>>(nameof(Items), []);
    public static readonly StyledProperty<GameItem?> SelectedProperty =
        AvaloniaProperty.Register<Ruler, GameItem?>(nameof(Selected), defaultBindingMode: BindingMode.TwoWay);

    private const double WidestGap = 16, NarrowestGap = 4, LongestRuler = 480, TickWidth = 3;

    private static readonly IBrush Plain = new ImmutableSolidColorBrush(Color.Parse("#70FFFFFF"));
    private static readonly IBrush Attention = new ImmutableSolidColorBrush(Color.Parse("#FFB648"));

    private int _hover = -1;

    static Ruler()
    {
        AffectsMeasure<Ruler>(ItemsProperty);
        AffectsRender<Ruler>(ItemsProperty, SelectedProperty);
    }

    public IReadOnlyList<GameItem> Items { get => GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public GameItem? Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }

    private double Gap => Math.Min(WidestGap, LongestRuler / Math.Max(1, Items.Count));

    private int GamesPerTick => (int)Math.Ceiling(NarrowestGap / Gap);

    protected override Size MeasureOverride(Size available) => new(Gap * Items.Count, 26);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // Makes the gaps clickable too.
        for (var i = 0; i < Items.Count; i++)
            if (Items[i] != Selected && (i % GamesPerTick == 0 || i == _hover || Items[i].NeedsAttention)) Tick(context, i, i == _hover ? 16 : 9);
        for (var i = 0; i < Items.Count; i++)
            if (Items[i] == Selected) Tick(context, i, 24);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Hover(IndexAt(e));
        if (_hover >= 0 && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) Selected = Items[_hover];
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (IndexAt(e) is >= 0 and var index) Selected = Items[index];
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover(-1);
    }

    private void Tick(DrawingContext context, int index, double height)
    {
        var item = Items[index];
        var width = item == Selected ? TickWidth : Math.Min(TickWidth, Gap * GamesPerTick * 0.6);
        var brush = item.NeedsAttention ? Attention : item == Selected ? Brushes.White : Plain;
        var shape = new Rect(Gap * (index + 0.5) - width / 2, Bounds.Height - height, width, height);
        context.DrawRectangle(brush, null, shape, width / 2, width / 2);
    }

    private int IndexAt(PointerEventArgs e) =>
        Items.Count == 0 ? -1 : Math.Clamp((int)(e.GetPosition(this).X / Gap), 0, Items.Count - 1);

    private void Hover(int index)
    {
        if (_hover == index) return;
        _hover = index;
        ToolTip.SetTip(this, index < 0 ? null : Items[index].Name);
        InvalidateVisual();
    }
}
