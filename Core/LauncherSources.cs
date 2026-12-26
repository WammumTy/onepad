using System.Security;
using System.Text.Json;
using Microsoft.Win32;

namespace GameApp.Core;

/// <summary>A program Windows lists under Installed apps.</summary>
internal sealed record InstalledProgram(string Key, string? Name, string? Publisher, string? Folder, string? Uninstall, string? Icon);

/// <summary>The registry reads the launchers below share. Tests point them at a copy under HKEY_CURRENT_USER.</summary>
internal static class LauncherRegistry
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly string? TestRoot = Environment.GetEnvironmentVariable("GAMEAPP_REGISTRY");

    /// <summary>A key under HKEY_LOCAL_MACHINE, or under HKEY_CURRENT_USER when <paramref name="user"/> is set.</summary>
    public static RegistryKey? Open(string path, bool user = false)
    {
        try
        {
            if (TestRoot is { Length: > 0 })
                return Registry.CurrentUser.OpenSubKey($@"{TestRoot}\{(user ? "HKCU" : "HKLM")}\{path}");
            return (user ? Registry.CurrentUser : Registry.LocalMachine).OpenSubKey(path);
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    public static string? Text(RegistryKey key, string name) =>
        key.GetValue(name) is string value && value.Trim() is { Length: > 0 } text ? text : null;

    /// <summary>Everything under Installed apps, for this user and for the whole PC, 64-bit and 32-bit.</summary>
    public static List<InstalledProgram> Programs()
    {
        var programs = new List<InstalledProgram>();
        foreach (var (path, user) in new[] { (UninstallPath, false), (@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", false), (UninstallPath, true) })
        {
            using var list = Open(path, user);
            if (list is null) continue;
            foreach (var name in list.GetSubKeyNames())
            {
                try
                {
                    using var entry = list.OpenSubKey(name);
                    if (entry is null) continue;
                    programs.Add(new InstalledProgram(name, Text(entry, "DisplayName"), Text(entry, "Publisher"),
                        Text(entry, "InstallLocation")?.TrimEnd('\\'), Text(entry, "UninstallString"), Text(entry, "DisplayIcon")));
                }
                catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException) { }
            }
        }
        return programs;
    }

    /// <summary>The program in an icon or command line such as <c>"C:\Game\game.exe",0</c>, when it is there.</summary>
    public static string? ExeIn(string? text)
    {
        if (text is null) return null;
        var path = text.StartsWith('"') ? text[1..].Split('"')[0] : text.Split(',')[0];
        return path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? path : null;
    }
}

/// <summary>Finds games installed by the Epic Games Launcher, which keeps one small JSON file for each.</summary>
public static class EpicSource
{
    public static List<Game> Scan()
    {
        if (ManifestFolder() is not { } folder || !Directory.Exists(folder)) return [];
        var games = new List<Game>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.item"))
        {
            try
            {
                using var json = JsonDocument.Parse(SteamSource.ReadBytesShared(file));
                if (ToGame(json.RootElement) is { } game) games.Add(game);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                // The launcher is rewriting this one; the next scan reads it.
            }
        }
        return games;
    }

    public static string? ManifestFolder()
    {
        if (Environment.GetEnvironmentVariable("GAMEAPP_EPIC") is { Length: > 0 } test) return test;
        using var eos = LauncherRegistry.Open(@"Software\Epic Games\EOS", user: true);
        return (eos is null ? null : LauncherRegistry.Text(eos, "ModSdkMetadataDir"))
               ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                   @"Epic\EpicGamesLauncher\Data\Manifests");
    }

    private static Game? ToGame(JsonElement item)
    {
        if (Text(item, "AppName") is not { } app || Text(item, "InstallLocation") is not { } folder || !Directory.Exists(folder))
            return null;
        // Add-ons name the game they belong to; the engine and tools aren't in the "games" category.
        if (Text(item, "MainGameAppName") is { } main && main != app) return null;
        if (item.TryGetProperty("AppCategories", out var categories) && categories.ValueKind == JsonValueKind.Array
            && !categories.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "games"))
            return null;

        var id = string.Join("%3A", Text(item, "CatalogNamespace"), Text(item, "CatalogItemId"), app);
        return new Game
        {
            Key = "epic:" + app,
            Name = Text(item, "DisplayName") ?? app,
            Source = GameSource.Epic,
            // Through the launcher, which signs the game in and updates it first.
            LaunchId = $"com.epicgames.launcher://apps/{id}?action=launch&silent=true",
            InstallDir = folder,
            Version = Text(item, "AppVersionString"),
            State = item.TryGetProperty("bIsIncompleteInstall", out var incomplete) && incomplete.ValueKind == JsonValueKind.True
                ? GameState.Incomplete
                : GameState.Ready,
        };
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && value.GetString() is { Length: > 0 } text ? text : null;
}

/// <summary>Finds games installed by the EA app, which lists each under Installed apps with its own uninstaller.</summary>
public static class EaSource
{
    public static List<Game> Scan() =>
        LauncherRegistry.Programs()
            .Where(p => p.Uninstall?.Contains(@"\EAInstaller\", StringComparison.OrdinalIgnoreCase) == true
                        && p is { Name: not null, Folder: not null } && Directory.Exists(p.Folder)
                        // Bought on Steam: Steam lists it already.
                        && !p.Folder.Contains(@"\steamapps\", StringComparison.OrdinalIgnoreCase))
            .Select(p => (Program: p, Exe: LauncherRegistry.ExeIn(p.Icon)))
            .Where(p => p.Exe is not null && !p.Exe.Contains(@"\EAInstaller\", StringComparison.OrdinalIgnoreCase))
            .Select(p => new Game
            {
                Key = "ea:" + p.Program.Key,
                Name = p.Program.Name!,
                Source = GameSource.EA,
                // The game starts the EA app itself when it needs it.
                LaunchId = p.Exe!,
                InstallDir = p.Program.Folder,
            })
            .ToList();
}

/// <summary>Finds games installed by Ubisoft Connect, which keeps their folders under its own registry key.</summary>
public static class UbisoftSource
{
    public static List<Game> Scan()
    {
        using var installs = LauncherRegistry.Open(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
        if (installs is null) return [];
        var names = LauncherRegistry.Programs()
            .Where(p => p.Key.StartsWith("Uplay Install ", StringComparison.OrdinalIgnoreCase) && p.Name is not null)
            .DistinctBy(p => p.Key)
            .ToDictionary(p => p.Key["Uplay Install ".Length..], p => p.Name!);
        var games = new List<Game>();
        foreach (var id in installs.GetSubKeyNames())
        {
            using var entry = installs.OpenSubKey(id);
            if (entry is null || LauncherRegistry.Text(entry, "InstallDir") is not { } folder) continue;
            folder = folder.Replace('/', '\\').TrimEnd('\\');
            if (!Directory.Exists(folder)) continue;
            games.Add(new Game
            {
                Key = "ubisoft:" + id,
                Name = names.GetValueOrDefault(id) ?? Path.GetFileName(folder),
                Source = GameSource.Ubisoft,
                LaunchId = $"uplay://launch/{id}/0",
                InstallDir = folder,
            });
        }
        return games;
    }
}

/// <summary>Finds GOG games, which list themselves under GOG's registry key whether or not GOG Galaxy is installed.</summary>
public static class GogSource
{
    public static List<Game> Scan()
    {
        using var list = LauncherRegistry.Open(@"SOFTWARE\WOW6432Node\GOG.com\Games");
        if (list is null) return [];
        var games = new List<Game>();
        foreach (var id in list.GetSubKeyNames())
        {
            using var entry = list.OpenSubKey(id);
            if (entry is null) continue;
            // Add-ons name the game they belong to.
            if (LauncherRegistry.Text(entry, "dependsOn") is not null) continue;
            if (LauncherRegistry.Text(entry, "exe") is not { } exe || !File.Exists(exe)) continue;
            games.Add(new Game
            {
                Key = "gog:" + id,
                Name = LauncherRegistry.Text(entry, "gameName") ?? Path.GetFileNameWithoutExtension(exe),
                Source = GameSource.Gog,
                // GOG games don't need a launcher to start.
                LaunchId = exe,
                InstallDir = LauncherRegistry.Text(entry, "path")?.TrimEnd('\\') ?? Path.GetDirectoryName(exe),
                Version = LauncherRegistry.Text(entry, "ver"),
            });
        }
        return games;
    }
}

/// <summary>Finds games installed by Battle.net, which lists each under Installed apps with Blizzard's uninstaller.</summary>
public static class BattleNetSource
{
    // Battle.net's own short names, which its "launch" command takes.
    private static readonly Dictionary<string, string> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["prometheus"] = "Pro", ["hs_beta"] = "WTCG", ["hs"] = "WTCG", ["wow"] = "WoW", ["wow_classic"] = "WoWC",
        ["diablo3"] = "D3", ["d3"] = "D3", ["fenris"] = "Fen", ["osi"] = "OSI", ["s2"] = "S2", ["s1"] = "S1",
        ["heroes"] = "Hero", ["w3"] = "W3", ["anbs"] = "ANBS", ["auks"] = "AUKS", ["odin"] = "ODIN", ["lazarus"] = "LAZR",
        ["zeus"] = "ZEUS", ["fore"] = "FORE", ["viper"] = "VIPR", ["wlby"] = "WLBY", ["rtro"] = "RTRO", ["gryphon"] = "GRY",
    };

    public static List<Game> Scan()
    {
        var programs = LauncherRegistry.Programs();
        var app = programs.Where(p => p.Name == "Battle.net" && p.Folder is not null)
                      .Select(p => Path.Combine(p.Folder!, "Battle.net.exe")).FirstOrDefault(File.Exists)
                  ?? new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
                      .Select(f => Path.Combine(Environment.GetFolderPath(f), "Battle.net", "Battle.net.exe")).FirstOrDefault(File.Exists);

        var games = new List<Game>();
        foreach (var program in programs)
        {
            if (program is not { Name: { } name, Uninstall: { } uninstall } || !uninstall.Contains("Blizzard Uninstaller", StringComparison.OrdinalIgnoreCase)) continue;
            if (Uid(uninstall) is not { } uid || program.Folder is not { } folder || !Directory.Exists(folder)) continue;
            var code = Code(uid);
            games.Add(new Game
            {
                Key = "battlenet:" + uid,
                Name = name,
                Source = GameSource.BattleNet,
                // Without its short name, Battle.net opens on its own and the user picks the game there.
                LaunchId = code is not null && app is not null ? app : "battlenet://" + (code ?? ""),
                LaunchArgs = code is not null && app is not null ? $"--exec=\"launch {code}\"" : null,
                InstallDir = folder,
            });
        }
        return games.DistinctBy(g => g.Key).ToList();
    }

    // Looks like: "C:\ProgramData\Battle.net\Agent\Blizzard Uninstaller.exe" --lang=enUS --uid=prometheus --displayname="Overwatch"
    private static string? Uid(string uninstall)
    {
        var start = uninstall.IndexOf("--uid=", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return null;
        var uid = uninstall[(start + 6)..].Split(' ', '"')[0];
        return uid.Length > 0 ? uid : null;
    }

    // Some games add their language, as in "wow_enus".
    private static string? Code(string uid) =>
        Codes.GetValueOrDefault(uid)
        ?? (uid.Length > 5 && uid[^5] == '_' ? Codes.GetValueOrDefault(uid[..^5]) : null);
}
