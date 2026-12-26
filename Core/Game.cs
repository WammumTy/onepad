namespace GameApp.Core;

public enum GameSource
{
    Steam, Xbox, Roblox, Added, Epic, EA, Ubisoft, Gog, BattleNet,
}

public enum GameState { Ready, UpdateAvailable, Updating, Incomplete, Missing, NotInstalled }

/// <summary>One game, installed or only owned. Saved to the library cache.</summary>
public sealed record Game
{
    /// <summary>Stable id across scans, such as "steam:960090".</summary>
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required GameSource Source { get; init; }

    /// <summary>Steam app id, Xbox launch id (AUMID, or the product id until it is installed) or the path of an exe.</summary>
    public required string LaunchId { get; init; }

    /// <summary>What to pass the program in <see cref="LaunchId"/>, for launchers that start a game by name.</summary>
    public string? LaunchArgs { get; init; }
    public string? InstallDir { get; init; }
    public string? Version { get; init; }

    /// <summary>Microsoft Store product id, used for cover art and update checks.</summary>
    public string? StoreId { get; init; }

    /// <summary>Cover art that a launcher already keeps on this PC.</summary>
    public string? LocalCover { get; init; }

    /// <summary>Wide artwork that a launcher already keeps on this PC.</summary>
    public string? LocalWide { get; init; }

    /// <summary>Where a launcher publishes the cover, when it says so itself.</summary>
    public string? CoverUrl { get; init; }

    /// <summary>Not owned, but free to install while the user's Game Pass lasts.</summary>
    public bool GamePass { get; init; }

    public GameState State { get; init; }
    public long UpdateBytes { get; init; }
}

/// <summary>What the Microsoft Store says about a product. No package means it doesn't run on a PC.</summary>
public sealed record StoreProduct(string Name, string? Package);

/// <summary>The product ids in Game Pass for PC, and when they were last looked up.</summary>
public sealed record GamePassCatalog(DateTime Checked, HashSet<string> Ids);

/// <summary>A game the user added by pointing at its file.</summary>
public sealed record CustomGame
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Path { get; init; }
}

/// <summary>The user's own choices, kept apart from the cache so a rescan never touches them.</summary>
public sealed class Preferences
{
    public HashSet<string> Favorites { get; set; } = [];
    public List<CustomGame> Added { get; set; } = [];

    /// <summary>The game shown first when the app opens.</summary>
    public string? LastPlayed { get; set; }
}
