using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Windows.ApplicationModel.Store.Preview.InstallControl;

namespace GameApp.Core;

/// <summary>Finds games installed by the Xbox app and asks the Microsoft Store about updates.</summary>
public static class XboxSource
{
    public static List<Game> Scan()
    {
        var games = new List<Game>();
        foreach (var root in GameRoots())
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                try
                {
                    if (ToGame(Path.Combine(folder, "Content"), Path.GetFileName(folder)) is { } game)
                        games.Add(game);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException)
                {
                    // Half-installed or locked by the Xbox app; a later scan picks it up.
                }
            }
        return games;
    }

    /// <summary>
    /// Which of these Store products have an update waiting. Only looks: downloading is switched off.
    /// A product missing from the result could not be checked.
    /// </summary>
    public static async Task<Dictionary<string, bool>> CheckUpdatesAsync(IEnumerable<string> storeIds)
    {
        var manager = new AppInstallManager();
        var checks = storeIds.Select(async id =>
        {
            try
            {
                var options = new AppUpdateOptions
                {
                    AutomaticallyDownloadAndInstallUpdateIfFound = false,
                    AllowForcedAppRestart = false,
                };
                var item = await manager.SearchForUpdatesAsync(id, "", "", "", options)
                    .AsTask().WaitAsync(TimeSpan.FromSeconds(30));
                return (id, hasUpdate: (bool?)(item is not null));
            }
            catch (Exception)
            {
                return (id, hasUpdate: null); // Offline, or the Store service refused.
            }
        });
        return (await Task.WhenAll(checks))
            .Where(r => r.hasUpdate is not null)
            .ToDictionary(r => r.id, r => r.hasUpdate!.Value);
    }

    // Each drive with Xbox games has a .GamingRoot file: "RGBX", a count, then UTF-16 folder names.
    private static IEnumerable<string> GameRoots()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
            var marker = Path.Combine(drive.Name, ".GamingRoot");
            if (!File.Exists(marker)) continue;

            byte[] bytes;
            try { bytes = File.ReadAllBytes(marker); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            if (bytes.Length <= 8) continue;

            foreach (var name in Encoding.Unicode.GetString(bytes, 8, bytes.Length - 8)
                         .Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var path = Path.Combine(drive.Name, name);
                if (Directory.Exists(path)) yield return path;
            }
        }
    }

    private static Game? ToGame(string content, string folderName)
    {
        var configPath = Path.Combine(content, "MicrosoftGame.config");
        var manifestPath = Path.Combine(content, "appxmanifest.xml");
        if (!File.Exists(configPath) || !File.Exists(manifestPath)) return null;

        var config = XDocument.Load(configPath).Root;
        var manifest = XDocument.Load(manifestPath).Root;
        var identity = Child(manifest, "Identity");
        var appId = Child(Child(manifest, "Applications"), "Application")?.Attribute("Id")?.Value;
        var package = identity?.Attribute("Name")?.Value;
        var publisher = identity?.Attribute("Publisher")?.Value;
        if (appId is null || package is null || publisher is null) return null;

        var name = Child(config, "ShellVisuals")?.Attribute("DefaultDisplayName")?.Value;
        return new Game
        {
            Key = "xbox:" + package,
            Name = string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:") ? folderName : name,
            Source = GameSource.Xbox,
            LaunchId = $"{package}_{PublisherId(publisher)}!{appId}",
            InstallDir = content,
            Version = identity!.Attribute("Version")?.Value,
            StoreId = Child(config, "StoreId")?.Value.Trim(),
        };
    }

    private static XElement? Child(XElement? parent, string name) =>
        parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    /// <summary>Windows' 13-character publisher id: base32 of the first 64 bits of a SHA-256 hash.</summary>
    public static string PublisherId(string publisher)
    {
        const string alphabet = "0123456789abcdefghjkmnpqrstvwxyz";
        var hash = SHA256.HashData(Encoding.Unicode.GetBytes(publisher));
        var bits = string.Concat(hash.Take(8).Select(b => Convert.ToString(b, 2).PadLeft(8, '0'))) + "0";
        return string.Concat(Enumerable.Range(0, 13)
            .Select(i => alphabet[Convert.ToInt32(bits.Substring(i * 5, 5), 2)]));
    }
}
