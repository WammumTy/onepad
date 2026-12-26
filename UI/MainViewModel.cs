using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia.Media;
using Avalonia.Threading;
using GameApp.Core;

namespace GameApp.UI;

public sealed class Filter(string name, string icon, string emptyText, Func<GameItem, bool> matches) : INotifyPropertyChanged
{
    private int _count;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; } = name;
    public Geometry Icon { get; } = Geometry.Parse(icon);
    /// <summary>What to say when no game is in this place.</summary>
    public string EmptyText { get; } = emptyText;
    public bool HasBadge => Name == "Updates" && Count > 0;

    /// <summary>The tile with waiting updates is beside the art here.</summary>
    public bool ShowsTile { get; init; } = true;
    public Func<GameItem, bool> Matches { get; } = matches;

    public int Count
    {
        get => _count;
        set
        {
            if (_count == value) return;
            _count = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }
}

public sealed partial class MainViewModel : INotifyPropertyChanged
{
    private static readonly TimeSpan StoreCheckInterval = TimeSpan.FromHours(1);

    private const int TileGames = 3;

    private readonly Preferences _preferences = Storage.LoadPreferences();
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly DispatcherTimer _rescanSoon;
    private readonly DispatcherTimer _storeTimer;

    // Where the user was in each place, to go back to.
    private readonly Dictionary<Filter, GameItem?> _left = [];

    // Favorites come first, but a game only moves there the next time a place is opened, not from under the mouse.
    private HashSet<string> _favoritesFirst = [];

    private List<GameItem> _all = [];
    private Filter _selectedFilter;
    private IReadOnlyList<GameItem> _games = [];
    private GameItem? _selected;
    private string _search = "";
    private string _notice = "";
    private bool _isScanning;
    private bool _scanAgain;
    private bool _checkStoreAgain;

    public event PropertyChangedEventHandler? PropertyChanged;

    public MainViewModel()
    {
        Filters =
        [
            new Filter("All", "M4,4H10.5V10.5H4Z M13.5,4H20V10.5H13.5Z M4,13.5H10.5V20H4Z M13.5,13.5H20V20H13.5Z",
                "No games here.", g => g.IsInstalled),
            new Filter("Updates", "M12,4V15 M7.5,10.5L12,15L16.5,10.5 M5,20H19",
                "Everything is up to date.", g => g.NeedsUpdate) { ShowsTile = false }, // It already lists them.
            new Filter("Favorites", "M12,20C9,17.5 4,14.5 4,9.3A4.3,4.3 0 0 1 12,7A4.3,4.3 0 0 1 20,9.3C20,14.5 15,17.5 12,20Z",
                "Press the heart on a game to keep it here.", g => g.IsFavorite),
            new Filter("Not installed", "M7,18.500H17A4,4 0 0 0 17.500,10.550A6,6 0 0 0 6.200,10.100A4.250,4.250 0 0 0 7,18.500Z",
                "Games you can install show up here.", g => !g.IsInstalled),
        ];
        Places = new(Filters);
        _selectedFilter = Filters[0];

        // Show what we knew last time straight away; Start() then looks for changes.
        var known = Storage.LoadLibrary();
        _all = known.DistinctBy(g => g.Key).Select(NewItem).ToList();
        _selected = Listed.FirstOrDefault(i => i.Game.Key == _preferences.LastPlayed);
        OpenView(null);

        _rescanSoon = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            _rescanSoon!.Stop();
            _ = ScanAsync(checkStore: false);
        });
        _rescanSoon.Stop();
        _storeTimer = new DispatcherTimer(StoreCheckInterval, DispatcherPriority.Background,
            (_, _) => _ = ScanAsync(checkStore: true));
        _storeTimer.Stop();
    }

    public IReadOnlyList<Filter> Filters { get; }

    /// <summary>What the dock shows now.</summary>
    public ObservableCollection<Filter> Places { get; }

    public IReadOnlyList<GameItem> Games
    {
        get => _games;
        private set { _games = value; Changed(); }
    }

    /// <summary>The game in front, whose art fills the window.</summary>
    public GameItem? Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Changed();
        }
    }

    /// <summary>The first few updates, for the tile beside the art.</summary>
    public IReadOnlyList<GameItem> Waiting { get; private set; } = [];
    public string WaitingTitle => Updates.Count == 1 ? "1 update waiting" : $"{Updates.Count} updates waiting";
    public string MoreWaiting => $"See all {Updates.Count}";
    public bool HasMoreWaiting => Updates.Count > TileGames;

    public bool ShowsTile => Waiting.Count > 0 && SelectedFilter.ShowsTile;
    public bool CanCheckAgain => IsEmpty && !IsScanning && SelectedFilter == Updates;

    private Filter Updates => Filters[1];

    public Filter SelectedFilter
    {
        get => _selectedFilter;
        set
        {
            if (value is null || _selectedFilter == value) return;
            if (_search == "") _left[_selectedFilter] = Selected;
            _selectedFilter = value;
            _search = "";
            Changed();
            Changed(nameof(Search));
            Changed(nameof(SearchHint));
            OpenView(_left.GetValueOrDefault(value));
        }
    }

    /// <summary>The long list of games to install is searched on its own. Anywhere else, a search looks through everything.</summary>
    public bool SearchesOwnPlace => SelectedFilter.Name == "Not installed";
    public string SearchHint => SelectedFilter.Name switch
    {
        "Not installed" => "Search not installed",
        _ => "Search all games",
    };

    public string Search
    {
        get => _search;
        set
        {
            if (_search == value) return;
            if (_search == "") _left[SelectedFilter] = Selected;
            _search = value ?? "";
            Changed();
            // After a search the game that was found stays in front, if this place has it.
            OpenView(_search == "" && (Selected is null || !SelectedFilter.Matches(Selected)) ? _left.GetValueOrDefault(SelectedFilter) : null);
        }
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set { _isScanning = value; Changed(); Changed(nameof(EmptyText)); Changed(nameof(CanCheckAgain)); }
    }

    /// <summary>A line at the bottom of the window; empty when there is nothing worth saying.</summary>
    public string Notice
    {
        get => _notice;
        private set { _notice = value; Changed(); Changed(nameof(HasNotice)); }
    }

    public bool HasNotice => Notice != "";
    public bool IsEmpty => Games.Count == 0;

    public string EmptyText =>
        _all.Count == 0 ? (IsScanning ? "Looking for your games…" : "No games found on this PC. Press Add game to choose one.")
        : Search != "" ? $"Nothing matches “{Search}”."
        : SelectedFilter.EmptyText;

    public void Start()
    {
        _storeTimer.Start();
        _ = ScanAsync(checkStore: true);
        _ = Task.Run(WatchSteam);
    }

    public async Task ScanAsync(bool checkStore)
    {
        if (IsScanning)
        {
            _scanAgain = true;
            _checkStoreAgain |= checkStore;
            return;
        }

        IsScanning = true;
        try
        {
            var known = _all.ToDictionary(i => i.Game.Key, i => i.Game);
            var added = _preferences.Added.ToList();
            List<Game> ScanAll() => GameLibrary.Scan(added).Select(g => KeepStoreState(g, known)).ToList();
            var (games, steamRunning) = await Task.Run(() => (ScanAll(), GameLauncher.IsSteamRunning()));
            Apply(games);

            var storeFailed = false;
            if (checkStore)
            {
                if (await Task.Run(LearnStoreGamesAsync))
                {
                    games = await Task.Run(ScanAll);
                    Apply(games);
                }

                var ids = games.Where(g => g is { Source: GameSource.Xbox, StoreId: not null, State: not GameState.NotInstalled })
                    .Select(g => g.StoreId!).ToList();
                if (ids.Count > 0)
                {
                    var results = await Task.Run(() => XboxSource.CheckUpdatesAsync(ids));
                    storeFailed = results.Count < ids.Count;
                    games = games.Select(g => g.StoreId is { } id && results.TryGetValue(id, out var hasUpdate)
                        ? g with { State = hasUpdate ? GameState.UpdateAvailable : GameState.Ready }
                        : g).ToList();
                    Apply(games);
                }
            }

            Notice = storeFailed ? "Couldn't check every Xbox game for updates. Press F5 to try again."
                : !steamRunning && games.Any(g => g.Source == GameSource.Steam)
                    ? "Steam isn't running, so its update info may be out of date."
                    : "";
            Save(games);
        }
        catch (Exception e)
        {
            Notice = "Couldn't refresh your games: " + e.Message;
        }
        finally
        {
            IsScanning = false;
        }

        if (_scanAgain)
        {
            var store = _checkStoreAgain;
            _scanAgain = _checkStoreAgain = false;
            await ScanAsync(store);
        }
    }

    private static async Task<bool> LearnStoreGamesAsync()
    {
        try { return await StoreLibrary.LearnAsync(); }
        // Offline, or an answer in a new shape. Asked again at the next check.
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException
                                      or KeyNotFoundException or InvalidOperationException) { return false; }
    }

    public void ToggleFavorite(GameItem item) => Toggle(_preferences.Favorites, item);

    /// <summary>Remembers the game for next time.</summary>
    public void Played(GameItem item)
    {
        _preferences.LastPlayed = item.Game.Key;
        Storage.SavePreferences(_preferences);
    }

    public void ReloadCovers()
    {
        foreach (var item in _all) item.ReloadCover();
    }

    // Takes a game off the user's lists.
    private void ForgetTraces(string key)
    {
        _preferences.Favorites.Remove(key);
        if (_preferences.LastPlayed == key) _preferences.LastPlayed = null;
    }

    private void Save(List<Game> games)
    {
        Storage.SaveLibrary(games);
    }

    private static string KeyOf(CustomGame game) => "added:" + game.Id;

    private GameItem NewItem(Game game) => new(game, _preferences);

    public bool HasAdded(string path) =>
        _preferences.Added.Any(g => g.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    public Task AddAsync(string path, string name)
    {
        _preferences.Added.Add(new CustomGame { Id = Guid.NewGuid().ToString("N"), Name = name, Path = path });
        return SaveAddedAsync();
    }

    public Task RenameAsync(GameItem item, string name)
    {
        var (list, index) = FindAdded(item);
        if (index < 0) return Task.CompletedTask;
        list[index] = list[index] with { Name = name };
        return SaveAddedAsync();
    }

    /// <summary>Takes a game the user added off the list. Its files are left alone.</summary>
    public Task RemoveAsync(GameItem item)
    {
        var (list, index) = FindAdded(item);
        if (index < 0) return Task.CompletedTask;
        list.RemoveAt(index);
        ForgetTraces(item.Game.Key);
        return SaveAddedAsync();
    }

    private (List<CustomGame> List, int Index) FindAdded(GameItem item)
    {
        var list = _preferences.Added;
        return (list, list.FindIndex(g => KeyOf(g) == item.Game.Key));
    }

    private Task SaveAddedAsync()
    {
        Storage.SavePreferences(_preferences);
        return ScanAsync(checkStore: false);
    }

    /// <summary>Runs something that opens another program, and reports it when Windows can't.</summary>
    public void Try(Action action, GameItem item)
    {
        try { action(); }
        catch (Exception e) { Notice = $"Couldn't open {item.Name}: {e.Message}"; }
    }

    // The Store answer arrives after the scan, so keep the last one until the installed version changes.
    private static Game KeepStoreState(Game game, Dictionary<string, Game> known) =>
        game is { Source: GameSource.Xbox, State: not GameState.NotInstalled } && known.TryGetValue(game.Key, out var old) && old.Version == game.Version
            ? game with { State = old.State }
            : game;

    private void Toggle(HashSet<string> set, GameItem item)
    {
        if (!set.Remove(item.Game.Key)) set.Add(item.Game.Key);
        Storage.SavePreferences(_preferences);
        item.Refresh();
        UpdateView();
    }

    private void Apply(List<Game> games)
    {
        var existing = _all.ToDictionary(i => i.Game.Key);
        _all = games.Select(game =>
        {
            if (!existing.TryGetValue(game.Key, out var item)) return NewItem(game);
            item.Replace(game);
            return item;
        }).ToList();
        UpdateView();
    }

    /// <summary>Shows another list of games, with <paramref name="place"/> in front if it is there.</summary>
    private void OpenView(GameItem? place)
    {
        _favoritesFirst = [.. _preferences.Favorites];
        var wanted = WantedGames();
        Selected = place is not null && wanted.Contains(place) ? place
            : Selected is not null && wanted.Contains(Selected) ? Selected
            : wanted.FirstOrDefault();
        UpdateView();
    }

    /// <summary>The game to show when the one in front left the list: the next one, or else the one before.</summary>
    private GameItem? Nearest(List<GameItem> wanted)
    {
        var index = Selected is null ? -1 : Games.ToList().IndexOf(Selected);
        return index < 0 ? wanted.FirstOrDefault()
            : Games.Skip(index).FirstOrDefault(wanted.Contains) ?? Games.Take(index).LastOrDefault(wanted.Contains) ?? wanted.FirstOrDefault();
    }

    /// <summary>The games that <see cref="Filters"/> and searches choose from.</summary>
    private IEnumerable<GameItem> Listed =>
        _all;

    private List<GameItem> WantedGames()
    {
        var games = Listed;
        // A search looks through everything: games that are ready to play first, then owned, then Game Pass.
        var search = Search.Trim();
        var searchesAll = search != "" && SelectedFilter == Filters[0];
        return games.Where(i => searchesAll || SelectedFilter.Matches(i))
            .Where(i => MatchesSearch(i, search))
            .OrderBy(i => i.IsInstalled ? 0 : i.IsGamePass ? 2 : 1)
            .ThenByDescending(i => _favoritesFirst.Contains(i.Game.Key))
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void UpdateView()
    {
        foreach (var filter in Filters) filter.Count = Listed.Count(filter.Matches);

        var wanted = WantedGames();
        if (Selected is null || !wanted.Contains(Selected)) Selected = Nearest(wanted);
        if (!wanted.SequenceEqual(Games)) Games = wanted;

        Waiting = Listed.Where(Updates.Matches).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Take(TileGames).ToList();
        foreach (var name in new[] { nameof(IsEmpty), nameof(EmptyText), nameof(Waiting), nameof(WaitingTitle),
                                     nameof(MoreWaiting), nameof(HasMoreWaiting), nameof(ShowsTile), nameof(CanCheckAgain) })
            Changed(name);
    }

    // "steam" or "xbox" finds everything from that store.
    private static bool MatchesSearch(GameItem item, string search) =>
        item.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
        || (search.Length >= 3 && item.SourceName.StartsWith(search, StringComparison.OrdinalIgnoreCase));

    private void WatchSteam()
    {
        var folders = SteamSource.ManifestFolders().Select(f => (Folder: f, Files: "appmanifest_*.acf")).ToList();
        if (EpicSource.ManifestFolder() is { } epic && Directory.Exists(epic)) folders.Add((epic, "*.item"));
        foreach (var (folder, files) in folders)
        {
            var watcher = new FileSystemWatcher(folder, files);
            FileSystemEventHandler rescan = (_, _) => Dispatcher.UIThread.Post(() =>
            {
                // Launchers write in bursts; wait for a quiet second.
                _rescanSoon.Stop();
                _rescanSoon.Start();
            });
            watcher.Changed += rescan;
            watcher.Created += rescan;
            watcher.Deleted += rescan;
            watcher.Renamed += (s, e) => rescan(s, e);
            watcher.EnableRaisingEvents = true;
            lock (_watchers) _watchers.Add(watcher);
        }
    }

    private void Changed([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
