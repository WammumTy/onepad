using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using GameApp.Core;

namespace GameApp.UI;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Cards.Opened += Play;
        Cards.AddHandler(ContextRequestedEvent, OnCardMenu);
        _sharpen = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => FitCovers());
        _sharpen.Stop();
        _padTimer = new DispatcherTimer(Asleep, DispatcherPriority.Input, (_, _) => ReadPads());
        _padTimer.Stop();
        Opened += (_, _) => RequestAnimationFrame(_ =>
        {
            // The library is on screen; everything slower starts now.
            StartupTimer.FirstFrame();
            Model.Start();
            _padTimer.Start();
        });
    }

    private const double DesignHeight = 720, DesignWidth = 1180;

    private readonly DispatcherTimer _sharpen;

    // Controllers are only read while this window is in front, often only once one has answered.
    private static readonly TimeSpan Asleep = TimeSpan.FromMilliseconds(500), Waiting = TimeSpan.FromMilliseconds(250),
        Playing = TimeSpan.FromMilliseconds(16);
    private readonly Pads _pads = new();
    private readonly PadRepeater _padPresses = new();
    private readonly Stopwatch _padClock = Stopwatch.StartNew();
    private readonly DispatcherTimer _padTimer;
    private bool _padsAwake;
    private double _wheel;

    private MainViewModel Model => (MainViewModel)DataContext!;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ClientSizeProperty) FitLayout();
    }

    /// <summary>Grows and shrinks the whole design with the window.</summary>
    private void FitLayout()
    {
        if (Cards is null) return;
        var unit = Math.Clamp(ClientSize.Height / DesignHeight, 0.75, 1.7);
        var text = Math.Clamp(Math.Min(unit, ClientSize.Width / DesignWidth), 0.7, 1.5);
        Cards.Unit = unit;
        Cards.Margin = new Thickness(0, 0, 0, 55 * unit);
        About.Margin = new Thickness(44 * text, 0, 44 * text, 332 * unit);
        GameTitle.FontSize = 56 * text;
        GameTitle.LineHeight = 70 * text; // Room for the tails of letters like g and p.

        var width = (int)Math.Ceiling(Carousel.CardWidth * unit * RenderScaling);
        if (!IsVisible) GameItem.CoverWidth = width;
        else if (width != GameItem.CoverWidth)
        {
            _sharpen.Stop();
            _sharpen.Start();
        }
    }

    /// <summary>Redraws the covers for their new size once the window stops changing.</summary>
    private void FitCovers()
    {
        _sharpen.Stop();
        GameItem.CoverWidth = (int)Math.Ceiling(Carousel.CardWidth * Cards.Unit * RenderScaling);
        Model.ReloadCovers();
    }

    private static GameItem? ItemOf(object? source) => (source as StyledElement)?.DataContext as GameItem;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        var typing = SearchBox.IsFocused;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.F when e.KeyModifiers == KeyModifiers.Control: OpenSearch(); break;
            case Key.F5: _ = Model.ScanAsync(checkStore: true); break;
            case Key.Escape: GoBack(); break;
            case Key.Enter when typing: Focus(); break;
            case Key.Enter when e.Source is not Button: Play(Model.Selected); break;
            case Key.Left when !typing: Cards.Move(-1, wrap: true); break;
            case Key.Right when !typing: Cards.Move(1, wrap: true); break;
            case Key.Home when !typing: Cards.Move(-Model.Games.Count, wrap: false); break;
            case Key.End when !typing: Cards.Move(Model.Games.Count, wrap: false); break;
            default: e.Handled = false; break;
        }
    }

    /// <summary>Esc, or B on a controller.</summary>
    private void GoBack()
    {
        if (SearchBox.IsEnabled) CloseSearch();
    }

    private void ReadPads()
    {
        var inFront = WindowState != WindowState.Minimized && TryGetPlatformHandle() is { } handle && OneWindow.IsForeground(handle.Handle);
        if (!inFront)
        {
            if (!_padsAwake) return;
            _padsAwake = false;
            _pads.Pause();
            _padTimer.Interval = Asleep;
            return;
        }

        var held = _pads.Read();
        _padTimer.Interval = _pads.AnyConnected ? Playing : Waiting;
        if (!_padsAwake)
        {
            _padsAwake = true;
            _padPresses.Reset(held);
            return;
        }
        var pressed = _padPresses.Step(held, _padClock.Elapsed);
        if (pressed != PadButtons.None) OnPad(pressed);
    }

    private void OnPad(PadButtons pressed)
    {
        if (pressed.HasFlag(PadButtons.Left)) Cards.Move(-1, wrap: true);
        if (pressed.HasFlag(PadButtons.Right)) Cards.Move(1, wrap: true);
        if (pressed.HasFlag(PadButtons.JumpBack)) Cards.Move(-10, wrap: false);
        if (pressed.HasFlag(PadButtons.JumpAhead)) Cards.Move(10, wrap: false);
        if (pressed.HasFlag(PadButtons.PreviousPlace)) MovePlace(-1);
        if (pressed.HasFlag(PadButtons.NextPlace)) MovePlace(1);
        if (pressed.HasFlag(PadButtons.Favorite) && Model.Selected is { CanFavorite: true } favorite) Model.ToggleFavorite(favorite);
        if (pressed.HasFlag(PadButtons.Extra) && Model.Selected is { CanUpdate: true } update)
            Model.Try(() => GameLauncher.ShowUpdate(update.Game), update);
        if (pressed.HasFlag(PadButtons.Back)) GoBack();
        else if (pressed.HasFlag(PadButtons.Accept)) Play(Model.Selected);
    }

    private void MovePlace(int step)
    {
        var count = Model.Places.Count;
        var here = Model.Places.IndexOf(Model.SelectedFilter);
        Model.SelectedFilter = Model.Places[((here + step) % count + count) % count];
    }

    /// <summary>Typing anywhere starts a search.</summary>
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || SearchBox.IsFocused || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
        OpenSearch();
        Model.Search = e.Text;
        SearchBox.CaretIndex = e.Text.Length;
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        // Touchpads send many small steps; add them up to whole games.
        _wheel += e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        var games = (int)_wheel;
        _wheel -= games;
        if (games != 0) Cards.Move(-games, wrap: true);
    }

    private void OnSearchButton(object? sender, RoutedEventArgs e)
    {
        if (SearchBox.IsEnabled) CloseSearch();
        else OpenSearch();
    }

    private void OpenSearch()
    {
        if (!SearchBox.IsEnabled && !Model.SearchesOwnPlace) Model.SelectedFilter = Model.Filters[0];
        SearchBox.IsEnabled = true;
        SearchBox.Width = 220;
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void CloseSearch()
    {
        SearchBox.IsEnabled = false;
        SearchBox.Width = 0;
        Model.Search = "";
        Focus();
    }

    private void OnPlaceChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (SearchBox is { IsEnabled: true, IsFocused: false }) CloseSearch();
    }

    private void OnSeeUpdates(object? sender, RoutedEventArgs e) => Model.SelectedFilter = Model.Filters[1];

    private void OnRefresh(object? sender, RoutedEventArgs e) => _ = Model.ScanAsync(checkStore: true);

    private void OnPlay(object? sender, RoutedEventArgs e) => Play(ItemOf(sender));

    private void OnCardMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (ItemOf(e.Source) is not { } item) return;
        Model.Selected = item;
        var menu = new ContextMenu { DataContext = item };
        void Add(string text, EventHandler<RoutedEventArgs> action, bool show = true)
        {
            if (!show) return;
            var entry = new MenuItem { Header = text };
            entry.Click += action;
            menu.Items.Add(entry);
        }

        Add("Play", OnPlay, item.CanPlay);
        Add("Install", OnPlay, item.CanInstall);
        Add(item.UpdateLabel, OnUpdate, item.CanUpdate);
        Add(item.FavoriteLabel, OnFavorite, item.CanFavorite);
        Add("Open install folder", OnOpenFolder, item.IsInstalled);
        Add("Choose cover picture…", OnChooseCover, item.IsAdded);
        Add("Rename…", OnRename, item.IsAdded);
        Add("Remove from this app", OnRemove, item.IsAdded);
        menu.Open((Control)e.Source!);
        e.Handled = true;
    }

    private void OnUpdate(object? sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) Model.Try(() => GameLauncher.ShowUpdate(item.Game), item);
    }

    private void OnOpenFolder(object? sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) Model.Try(() => GameLauncher.OpenFolder(item.Game), item);
    }

    private void OnFavorite(object? sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) Model.ToggleFavorite(item);
    }

    private async void OnAddGame(object? sender, RoutedEventArgs e)
    {
        var path = await PickAsync("Choose the file that starts the game", "Games and shortcuts", "*.exe", "*.lnk", "*.url", "*.bat");
        if (path is null || Model.HasAdded(path)) return;
        var name = await new NameDialog("Add game", "Add", GameLibrary.SuggestName(path)).ShowDialog<string?>(this);
        if (name is not null) await Model.AddAsync(path, name);
    }

    private async void OnRename(object? sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        var name = await new NameDialog("Rename game", "Rename", item.Name).ShowDialog<string?>(this);
        if (name is not null) await Model.RenameAsync(item, name);
    }

    private async void OnChooseCover(object? sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        var picture = await PickAsync($"Choose a cover for {item.Name}", "Pictures", "*.jpg", "*.jpeg", "*.png", "*.webp");
        if (picture is null) return;
        Model.Try(() => Covers.Choose(item.Game, picture), item);
        item.ReloadCover();
    }

    private async void OnRemove(object? sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) await Model.RemoveAsync(item);
    }

    private async Task<string?> PickAsync(string title, string kind, params string[] patterns)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            FileTypeFilter = [new FilePickerFileType(kind) { Patterns = patterns }],
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    private void Play(GameItem? item)
    {
        if (item is null) return;
        Model.Try(() =>
        {
            if (item.CanPlay)
            {
                GameLauncher.Play(item.Game);
                Model.Played(item);
            }
            else if (item.CanInstall) GameLauncher.Install(item.Game);
            else if (item.CanUpdate) GameLauncher.ShowUpdate(item.Game);
        }, item);
    }
}
