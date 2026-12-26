using System.Diagnostics;

namespace GameApp.Core;

/// <summary>Hands games over to the store that owns them.</summary>
public static class GameLauncher
{
    public static void Play(Game game)
    {
        switch (game.Source)
        {
            case GameSource.Steam: Open($"steam://rungameid/{game.LaunchId}"); break;
            case GameSource.Xbox: Explorer($@"shell:AppsFolder\{game.LaunchId}"); break;
            default: Open(game.LaunchId, game.LaunchArgs); break;
        }
    }

    /// <summary>Opens the page where the store shows its own Update button.</summary>
    public static void ShowUpdate(Game game)
    {
        switch (game.Source)
        {
            case GameSource.Steam: Open($"steam://nav/games/details/{game.LaunchId}"); break;
            case GameSource.Xbox: Open("ms-windows-store://downloadsandupdates"); break;
            // The other launchers finish an install or update when asked to start the game.
            default: Play(game); break;
        }
    }

    /// <summary>Opens the store's own install window, where the user confirms.</summary>
    public static void Install(Game game)
    {
        if (game.Source == GameSource.Steam) Open($"steam://install/{game.LaunchId}");
        else Open($"ms-windows-store://pdp/?ProductId={game.StoreId}");
    }

    public static void OpenFolder(Game game)
    {
        if (Directory.Exists(game.InstallDir)) Explorer(game.InstallDir);
    }

    public static bool IsSteamRunning()
    {
        var processes = Process.GetProcessesByName("steam");
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    private static void Open(string target, string? arguments = null) =>
        Process.Start(new ProcessStartInfo(target, arguments ?? "")
        {
            UseShellExecute = true,
            // Many games look for their files in the folder they were started from.
            WorkingDirectory = File.Exists(target) ? Path.GetDirectoryName(target) : "",
        })?.Dispose();

    private static void Explorer(string target) =>
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { target } })?.Dispose();
}
