using System.Collections.Concurrent;
using Microsoft.Win32;

namespace GameApp.Core;

/// <summary>Finds Steam games and their update status from the files Steam keeps on disk.</summary>
public static class SteamSource
{
    private const string RedistributablesAppId = "228980";

    // Bits of "StateFlags" in an app manifest.
    private const long UpdateRequired = 2;
    private const long FullyInstalled = 4;
    private const long UpdateRunning = 256;
    private const long UpdateStarted = 1024;

    private static readonly ConcurrentDictionary<string, Game> LastRead = new();

    public static string? SteamPath()
    {
        // Lets a test point the app at a pretend Steam folder.
        if (Environment.GetEnvironmentVariable("GAMEAPP_STEAM") is { Length: > 0 } test) return test;

        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        return key?.GetValue("SteamPath") is string path ? Path.GetFullPath(path) : null;
    }

    /// <summary>The steamapps folder of every Steam library on this PC.</summary>
    public static List<string> ManifestFolders()
    {
        if (SteamPath() is not { } steam) return [];

        var folders = new List<string> { Path.Combine(steam, "steamapps") };
        var list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(list) && VdfNode.Parse(ReadShared(list))["libraryfolders"] is { } libraries)
            foreach (var library in libraries.Children.Values)
                if (library.Text("path") is { Length: > 0 } path)
                    folders.Add(Path.Combine(Path.GetFullPath(path), "steamapps"));

        return folders.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
    }

    public static List<Game> Scan()
    {
        var games = new List<Game>();
        var artFolder = Path.Combine(SteamPath() ?? "", "appcache", "librarycache");
        foreach (var folder in ManifestFolders())
            foreach (var file in Directory.EnumerateFiles(folder, "appmanifest_*.acf"))
            {
                Game? game = null;
                try
                {
                    if (VdfNode.Parse(ReadShared(file))["AppState"] is { } app) game = ToGame(app, folder, artFolder);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Steam is rewriting this file, which it does whenever a game starts or stops.
                }
                // The game is still there, so it stays listed as it was until the file can be read again.
                game ??= LastRead.GetValueOrDefault(file);
                if (game is null) continue;
                LastRead[file] = game;
                games.Add(game);
            }
        return games;
    }

    private static Game? ToGame(VdfNode app, string folder, string artFolder)
    {
        var id = app.Text("appid");
        if (id is "" or RedistributablesAppId) return null;

        var state = StateOf(app);
        return new Game
        {
            Key = "steam:" + id,
            Name = NameOf(app, id),
            Source = GameSource.Steam,
            LaunchId = id,
            InstallDir = Path.Combine(folder, "common", app.Text("installdir")),
            Version = app.Text("buildid"),
            LocalCover = FindArt(Path.Combine(artFolder, id), "library_600x900.jpg", "library_capsule.jpg"),
            LocalWide = FindArt(Path.Combine(artFolder, id), "library_hero.jpg"),
            State = state,
            UpdateBytes = state == GameState.Ready
                ? 0
                : Math.Max(0, app.Number("BytesToDownload") - app.Number("BytesDownloaded")),
        };
    }

    public static GameState StateOf(VdfNode app)
    {
        var flags = app.Number("StateFlags");
        if ((flags & FullyInstalled) == 0) return GameState.Incomplete;

        var target = app.Number("TargetBuildID");
        var behind = (flags & UpdateRequired) != 0 || (target != 0 && target != app.Number("buildid"));
        if (!behind) return GameState.Ready;
        return (flags & (UpdateRunning | UpdateStarted)) != 0 ? GameState.Updating : GameState.UpdateAvailable;
    }

    // Steam sometimes writes "appid_123" in place of the name; Windows' uninstall list has the real one.
    private static string NameOf(VdfNode app, string id)
    {
        var name = app.Text("name");
        if (name != "" && !name.StartsWith("appid_", StringComparison.OrdinalIgnoreCase)) return name;

        using var key = Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + id);
        return key?.GetValue("DisplayName") as string ?? app.Text("installdir");
    }

    internal static string? FindArt(string folder, params string[] names)
    {
        if (!Directory.Exists(folder)) return null;
        var files = Directory.GetFiles(folder, "*.jpg", SearchOption.AllDirectories);
        return names
            .Select(name => files.FirstOrDefault(f =>
                Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(f => f is not null);
    }

    private static string ReadShared(string path)
    {
        using var stream = OpenShared(path);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static byte[] ReadBytesShared(string path)
    {
        using var stream = OpenShared(path);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    // Steam may be using the file; this doesn't get in its way.
    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}
