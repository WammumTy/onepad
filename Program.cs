using System.Diagnostics;
using Avalonia;
using GameApp.Core;
using GameApp.UI;

namespace GameApp;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--scan"]) return PrintScan();
        if (!OneWindow.TryClaim()) return 0;

        // Drawing on the processor skips loading the graphics driver: the window opens about four times
        // sooner and uses far less memory, and a grid of still pictures scrolls well without it.
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
            .StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Prints what the app finds, without opening a window. For checking a scan: Onepad --scan | more</summary>
    private static int PrintScan()
    {
        var games = GameLibrary.Scan(Storage.LoadPreferences().Added);
        var updates = XboxSource.CheckUpdatesAsync(
            games.Where(g => g is { Source: GameSource.Xbox, StoreId: not null, State: not GameState.NotInstalled }).Select(g => g.StoreId!)).Result;
        foreach (var game in games)
        {
            var store = game.Source != GameSource.Xbox ? ""
                : updates.TryGetValue(game.StoreId ?? "", out var hasUpdate) ? $" store-update={hasUpdate}"
                : " store-update=unknown";
            Console.WriteLine($"{game.Key} | {game.Name} | {game.State} {game.UpdateBytes} | {game.LaunchId}{(game.LaunchArgs is null ? "" : " " + game.LaunchArgs)}" +
                              $" | cover={game.LocalCover is not null}{store}");
        }
        return 0;
    }
}

/// <summary>Set GAMEAPP_TIMING to a file path to record how long the app took to show its first frame.</summary>
internal static class StartupTimer
{
    public static void FirstFrame()
    {
        if (Environment.GetEnvironmentVariable("GAMEAPP_TIMING") is not { Length: > 0 } file) return;
        using var process = Process.GetCurrentProcess();
        File.AppendAllText(file, $"{(DateTime.Now - process.StartTime).TotalMilliseconds:0}\n");
    }
}
