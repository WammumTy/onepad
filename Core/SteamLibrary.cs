using System.Text;

namespace GameApp.Core;

/// <summary>
/// Finds Steam games the user owns but hasn't installed, from what Steam keeps on disk: the packages the
/// account holds (packageinfo.vdf), and the name and type of every app in them (the appinfo folder).
/// </summary>
public static class SteamLibrary
{
    private const uint AppInfoFormat = 0x0756442A;
    private const int FileHeader = 44, IndexEntry = 80, Checksum = 20;

    private static List<Game> _lastRead = [];

    public static List<Game> Scan()
    {
        if (SteamSource.SteamPath() is not { } steam) return [];
        var cache = Path.Combine(steam, "appcache");
        try
        {
            var owned = OwnedApps(Path.Combine(cache, "packageinfo.vdf"));
            return _lastRead = Apps(Path.Combine(cache, "appinfo"), owned)
                .Where(app => IsPcGame(app.Info))
                .Select(app => ToGame(app.Id, app.Info, Path.Combine(cache, "librarycache", app.Id)))
                .ToList();
        }
        // Steam is writing these files, or changed how it writes them. Installed games don't depend on this.
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException
                                      or ArgumentException or IndexOutOfRangeException)
        {
            return _lastRead;
        }
    }

    // After the file header, each package is an id, a checksum, some numbers and a block. The last id is all ones.
    private static HashSet<string> OwnedApps(string file)
    {
        var owned = new HashSet<string>();
        if (!File.Exists(file)) return owned;
        var data = SteamSource.ReadBytesShared(file);
        const int skip = 4 + Checksum + 4 + 8;
        for (var at = 8; BitConverter.ToUInt32(data, at) != uint.MaxValue;)
        {
            var id = BitConverter.ToUInt32(data, at).ToString();
            at += skip;
            var block = VdfNode.ParseBinary(data, ref at);
            if ((block[id] ?? block)["appids"] is not { } apps) continue;
            foreach (var app in apps.Children.Values)
                if (app.Value is { } appId) owned.Add(appId);
        }
        return owned;
    }

    // Steam spreads the apps over many small files: a header, an index, the key names, then one block per app.
    private static IEnumerable<(string Id, VdfNode Info)> Apps(string folder, HashSet<string> wanted)
    {
        if (!Directory.Exists(folder)) yield break;
        foreach (var file in Directory.EnumerateFiles(folder, "appinfo_*.vdf"))
        {
            var data = SteamSource.ReadBytesShared(file);
            if (data.Length < FileHeader || BitConverter.ToUInt32(data, 0) != AppInfoFormat) continue;

            var count = BitConverter.ToInt32(data, 16);
            var namesAt = FileHeader + BitConverter.ToInt32(data, 20);
            var namesSize = BitConverter.ToInt32(data, 28);
            string[]? names = null;
            for (var i = 0; i < count; i++)
            {
                var entry = FileHeader + i * IndexEntry;
                var id = BitConverter.ToUInt32(data, entry).ToString();
                if (!wanted.Contains(id)) continue;

                names ??= Encoding.UTF8.GetString(data, namesAt, namesSize).Split('\0');
                var at = namesAt + namesSize + BitConverter.ToInt32(data, entry + 4) + Checksum;
                if (VdfNode.ParseBinary(data, ref at, names)["appinfo"]?["common"] is { } info) yield return (id, info);
            }
        }
    }

    private static bool IsPcGame(VdfNode info) =>
        info.Text("type").Equals("game", StringComparison.OrdinalIgnoreCase)
        && info.Text("name") != ""
        && (info.Text("oslist") is "" || info.Text("oslist").Contains("windows"));

    private static Game ToGame(string id, VdfNode info, string artFolder) => new()
    {
        Key = "steam:" + id,
        Name = info.Text("name"),
        Source = GameSource.Steam,
        LaunchId = id,
        LocalCover = SteamSource.FindArt(artFolder, "library_600x900.jpg", "library_capsule.jpg"),
        LocalWide = SteamSource.FindArt(artFolder, "library_hero.jpg"),
        State = GameState.NotInstalled,
    };
}
