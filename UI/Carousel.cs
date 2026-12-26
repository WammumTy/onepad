using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace GameApp.UI;

/// <summary>One cover in the carousel.</summary>
public sealed class GameCard : Button;

/// <summary>
/// A row of covers with the chosen one in front. It loops when there are enough games to fill it,
/// and only keeps cards for the covers in view, so a big library costs no more than a small one.
/// </summary>
public sealed class Carousel : Panel
{
    public static readonly StyledProperty<IReadOnlyList<GameItem>> ItemsProperty =
        AvaloniaProperty.Register<Carousel, IReadOnlyList<GameItem>>(nameof(Items), []);
    public static readonly StyledProperty<GameItem?> SelectedProperty =
        AvaloniaProperty.Register<Carousel, GameItem?>(nameof(Selected), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<double> UnitProperty = AvaloniaProperty.Register<Carousel, double>(nameof(Unit), 1);

    /// <summary>Card width when <see cref="Unit"/> is 1. Covers are one and a half times as tall.</summary>
    public const double CardWidth = 158;
    private const double Step = 126, Push = 24, Ring = 4;
    private const int KeptCovers = 30;
    private const double Glide = 0.075; // Seconds to cover about two thirds of the way.

    private readonly Dictionary<GameItem, GameCard> _cards = [];
    private readonly Stack<GameCard> _spare = [];
    private readonly List<GameItem> _leftBehind = [];
    private double _position;
    private double _target;
    private TimeSpan? _lastFrame;
    private bool _moving;
    private GameItem? _frontAtFirstClick;

    public Carousel() => SetMoving(false);

    /// <summary>Raised when the cover in front is double-clicked.</summary>
    public event Action<GameItem>? Opened;

    public IReadOnlyList<GameItem> Items { get => GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public GameItem? Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }

    /// <summary>How much bigger than the design everything is drawn.</summary>
    public double Unit { get => GetValue(UnitProperty); set => SetValue(UnitProperty, value); }

    /// <summary>How many games fit on either side of the one in front.</summary>
    private double Reach => Math.Ceiling((Bounds.Width / Unit / 2 + CardWidth / 2 - Push) / Step);
    private bool Loops => Items.Count > 2 * Reach;

    /// <summary>Moves by a number of games. <paramref name="wrap"/> lets it go past the ends.</summary>
    public void Move(int by, bool wrap)
    {
        if (Items.Count == 0) return;
        var index = IndexOf(Selected) + by;
        Selected = Items[wrap && Loops
            ? (index % Items.Count + Items.Count) % Items.Count
            : Math.Clamp(index, 0, Items.Count - 1)];
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsProperty)
        {
            _position = _target = Math.Max(0, IndexOf(Selected));
            Place();
        }
        else if (change.Property == SelectedProperty)
        {
            foreach (var (item, card) in _cards) card.Classes.Set("selected", item == Selected);
            var index = IndexOf(Selected);
            if (index < 0) return;
            _target = _position + Shortest(index - _position);
            if (!Motion.Enabled) _position = _target;
            Place();
            Animate();
        }
        else if (change.Property == UnitProperty || change.Property == BoundsProperty)
        {
            InvalidateMeasure();
            Place();
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        var card = CardSize();
        foreach (var child in Children) child.Measure(card);
        return new Size(0, card.Height + 2 * Ring);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var card = CardSize();
        var corner = new Point(Math.Round((final.Width - card.Width) / 2), Ring);
        foreach (var child in Children) child.Arrange(new Rect(corner, card));
        return final;
    }

    private Size CardSize() => new(Math.Round(CardWidth * Unit), Math.Round(CardWidth * 1.5 * Unit));

    private int IndexOf(GameItem? item)
    {
        for (var i = 0; i < Items.Count; i++)
            if (Items[i] == item) return i;
        return -1;
    }

    private double Shortest(double distance) =>
        Loops ? distance - Items.Count * Math.Round(distance / Items.Count) : distance;

    private void Place()
    {
        if (Bounds.Width <= 0) return;
        var seen = new HashSet<GameItem>();
        for (var i = 0; i < Items.Count; i++)
        {
            var distance = Shortest(i - _position);
            var away = Math.Abs(distance);
            if (away > Reach) continue;

            seen.Add(Items[i]);
            var card = CardFor(Items[i]);
            var scale = away < 1 ? 1 - 0.145 * away : Math.Max(0.62, 0.9 - away * 0.045);
            var x = Math.Sign(distance) * (Math.Min(away, 1) * Push + away * Step) * Unit;
            card.RenderTransform = new MatrixTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(Math.Round(x), 0));
            card.ZIndex = 100 - (int)(away * 2);
        }
        foreach (var (item, card) in _cards.Where(c => !seen.Contains(c.Key)).ToList())
        {
            _cards.Remove(item);
            Children.Remove(card); // Hiding it instead would leave screen readers with an outdated list.
            card.DataContext = null;
            _spare.Push(card);
            _leftBehind.Remove(item);
            _leftBehind.Add(item);
        }

        // Covers that went out of view stay ready for a while, then give their memory back.
        while (_leftBehind.Count > KeptCovers)
        {
            if (!_cards.ContainsKey(_leftBehind[0])) _leftBehind[0].ReleaseCover();
            _leftBehind.RemoveAt(0);
        }
    }

    private GameCard CardFor(GameItem item)
    {
        if (_cards.TryGetValue(item, out var card)) return card;
        if (!_spare.TryPop(out card))
        {
            card = new GameCard { Focusable = false };
            card.Click += OnCardClick;
            card.AddHandler(PointerPressedEvent, OnCardPressed, RoutingStrategies.Tunnel);
        }
        card.DataContext = item;
        card.Classes.Set("selected", item == Selected);
        Children.Add(card);
        return _cards[item] = card;
    }

    private void OnCardPressed(object? sender, PointerPressedEventArgs e)
    {
        // The row slides after a click, so a quick second click may land on another game.
        // Only a double-click that began on the cover in front starts anything.
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var item = (sender as GameCard)?.DataContext as GameItem;
        if (e.ClickCount == 1) _frontAtFirstClick = item == Selected ? item : null;
        else if (e.ClickCount == 2 && item is not null && item == _frontAtFirstClick) Opened?.Invoke(item);
    }

    private void OnCardClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as GameCard)?.DataContext is GameItem item) Selected = item;
    }

    private void Animate()
    {
        if (_moving || _position == _target || TopLevel.GetTopLevel(this) is not { } top) return;
        SetMoving(true);
        _lastFrame = null;
        top.RequestAnimationFrame(Frame);
    }

    // Covers are smoothed more carefully once they stand still, where it can be seen.
    private void SetMoving(bool moving)
    {
        _moving = moving;
        RenderOptions.SetBitmapInterpolationMode(this, moving ? BitmapInterpolationMode.LowQuality : BitmapInterpolationMode.MediumQuality);
    }

    private void Frame(TimeSpan now)
    {
        var seconds = _lastFrame is { } last ? Math.Min(0.05, (now - last).TotalSeconds) : 1 / 60.0;
        _lastFrame = now;
        _position += (_target - _position) * (1 - Math.Exp(-seconds / Glide));
        if (Math.Abs(_target - _position) < 0.004)
        {
            // Back to a number inside the list, after going around any number of times.
            SetMoving(false);
            _position = _target = Items.Count == 0 ? 0 : (Math.Round(_target) % Items.Count + Items.Count) % Items.Count;
        }
        Place();
        if (_moving) TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Frame);
    }
}
