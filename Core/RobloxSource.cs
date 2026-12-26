using Microsoft.Win32;

namespace GameApp.Core;

/// <summary>Finds Roblox, which installs per user and updates itself when it starts.</summary>
public static class RobloxSource
{
    public static List<Game> Scan()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\roblox-player\shell\open\command");
        if (key?.GetValue(null) is not string command) return [];

        // Looks like: "C:\...\RobloxPlayerBeta.exe" %1
        var parts = command.Split('"', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !File.Exists(parts[0])) return [];

        return
        [
            new Game
            {
                Key = "roblox",
                Name = "Roblox",
                Source = GameSource.Roblox,
                LaunchId = parts[0],
                InstallDir = Path.GetDirectoryName(parts[0]),
                StoreId = "9NBLGGGZM6WM",
            },
        ];
    }
}
