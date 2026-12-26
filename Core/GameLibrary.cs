using System.Diagnostics;

namespace GameApp.Core;

/// <summary>Every game from every source. A new store is added here.</summary>
public static class GameLibrary
{
    public static List<Game> Scan(IReadOnlyList<CustomGame> added)
    {
        var games = SteamSource.Scan()
            .Concat(XboxSource.Scan())
            .Concat(RobloxSource.Scan())
            .Concat(EpicSource.Scan())
            .Concat(EaSource.Scan())
            .Concat(UbisoftSource.Scan())
            .Concat(GogSource.Scan())
            .Concat(BattleNetSource.Scan())
            .Concat(added.Select(ToGame))
            // Last, so a game that is installed counts as installed.
            .Concat(SteamLibrary.Scan())
            .Concat(StoreLibrary.Scan())
            .DistinctBy(g => g.Key)
            .ToList();
        // Not every Store product says which package it installs, but an installed game names its product.
        var installed = games.Where(g => g is { StoreId: not null, State: not GameState.NotInstalled })
            .Select(g => g.StoreId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        games.RemoveAll(g => g is { StoreId: { } id, State: GameState.NotInstalled } && installed.Contains(id));
        return games;
    }

    /// <summary>A game the user pointed at. It stays listed if its file goes missing, marked as such.</summary>
    private static Game ToGame(CustomGame added) => new()
    {
        Key = "added:" + added.Id,
        Name = added.Name,
        Source = GameSource.Added,
        LaunchId = added.Path,
        InstallDir = Path.GetDirectoryName(added.Path),
        State = File.Exists(added.Path) ? GameState.Ready : GameState.Missing,
    };

    /// <summary>A sensible first name for a game file, which the user can change.</summary>
    public static string SuggestName(string path)
    {
        if (Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            var product = FileVersionInfo.GetVersionInfo(path).ProductName?.Trim();
            if (!string.IsNullOrEmpty(product)) return product;
        }
        return Path.GetFileNameWithoutExtension(path);
    }
}
