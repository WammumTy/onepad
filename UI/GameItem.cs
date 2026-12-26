using System.ComponentModel;
using Avalonia.Media.Imaging;
using GameApp.Core;

namespace GameApp.UI;

/// <summary>One game, as the window shows it.</summary>
public sealed partial class GameItem(Game game, Preferences preferences) : INotifyPropertyChanged
{
    private Bitmap? _cover;
    private bool _coverRequested;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Game Game { get; private set; } = game;

    public string Name => Game.Name;
    public bool IsFavorite => preferences.Favorites.Contains(Game.Key);
    public bool IsInstalled => Game.State != GameState.NotInstalled;
    public bool CanFavorite =>
        true;
    public bool CanInstall => !IsInstalled;
    public bool IsGamePass => Game.GamePass;
    public bool CanPlay => Game.State is not (GameState.Incomplete or GameState.Missing or GameState.NotInstalled);
    public bool IsAdded => Game.Source == GameSource.Added;
    public bool CanUpdate => NeedsAttention && !IsAdded;
    public bool NeedsUpdate => Game.State is GameState.UpdateAvailable or GameState.Updating;
    public bool NeedsAttention => Game.State is not (GameState.Ready or GameState.NotInstalled);

    public string UpdateLabel => CanPlay ? "Update" : "Finish install";
    public string FavoriteLabel => IsFavorite ? "Remove from favorites" : "Add to favorites";

    /// <summary>The store's name, which search understands too.</summary>
    public string SourceName => Game.Source switch
    {
        _ when IsGamePass => "Game Pass",
        GameSource.Epic => "Epic Games",
        GameSource.EA => "EA app",
        GameSource.Ubisoft => "Ubisoft Connect",
        GameSource.Gog => "GOG",
        GameSource.BattleNet => "Battle.net",
        GameSource.Added => "Added by you",
        var store => store.ToString(),
    };

    public string Status => Game.State switch
    {
        GameState.UpdateAvailable => "Update needed" + Size,
        GameState.Updating => "Updating" + Size,
        GameState.Incomplete => "Install not finished",
        GameState.Missing => "File not found",
        GameState.NotInstalled => "Not installed · " + SourceName,
        _ => SourceName,
    };

    /// <summary>What a screen reader says for this card.</summary>
    public string SpokenName => $"{Name}, {Status}";

    private string Size => Game.UpdateBytes switch
    {
        <= 0 => "",
        < 1_000_000_000 => $" · {Math.Max(1, Game.UpdateBytes / 1_000_000)} MB",
        _ => $" · {Game.UpdateBytes / 1e9:0.0} GB",
    };

    /// <summary>How many pixels wide covers are on screen now, so none is bigger in memory than it looks.</summary>
    public static int CoverWidth { get; set; } = 158;

    public Bitmap? Cover
    {
        get
        {
            if (!_coverRequested)
            {
                _coverRequested = true;
                _ = LoadCoverAsync();
            }
            return _cover;
        }
    }

    /// <summary>The picture doesn't show the game's name, so the card has to.</summary>
    public bool NeedsTitle { get; private set; }

    public void Replace(Game game)
    {
        if (Game == game) return;
        var coverChanged = Game.LocalCover != game.LocalCover;
        Game = game;
        if (coverChanged) _coverRequested = false;
        Refresh();
    }

    /// <summary>Tells the card that everything about it may have changed.</summary>
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    public void ReloadCover()
    {
        if (!_coverRequested) return;
        _coverRequested = false;
        Refresh();
    }

    /// <summary>Frees the cover's memory. It is loaded again when the card comes back.</summary>
    public void ReleaseCover()
    {
        if (NeedsAttention) return; // The updates tile may be showing it.
        _cover?.Dispose();
        _cover = null;
        _coverRequested = false;
    }

    private async Task LoadCoverAsync()
    {
        var (game, width) = (Game, CoverWidth);
        (_cover, NeedsTitle) = await Task.Run(async () =>
        {
            var (picture, isIcon) = await Covers.CoverAsync(game);
            using (picture) return (Pictures.Card(picture, isIcon, width), isIcon);
        });
        Refresh();
    }
}
