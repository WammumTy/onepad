using System.Net;
using System.Text.Json;
using SkiaSharp;

namespace GameApp.Core;

/// <summary>Finds cover and wide art, downloading each once when no launcher has it on disk.</summary>
public static partial class Covers
{
    private static readonly Lazy<HttpClient> Http = new(() =>
        new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.GZip }) { Timeout = TimeSpan.FromSeconds(20) });

    // Art nobody publishes, so it is asked for once per run and not on every visit to the game.
    private static readonly HashSet<string> Unavailable = [];

    /// <summary>The picture for a game's card: its cover, else its own icon, else null.</summary>
    public static async Task<(SKImage? Picture, bool IsIcon)> CoverAsync(Game game) =>
        await FindAsync(game, wide: false) is { } cover
            // The Store has only a square logo for some games, which looks better whole, like an icon.
            ? (cover, game.Source == GameSource.Xbox && cover.Width >= cover.Height)
            : (TryIcon(game), true);

    public static Task<SKImage?> WideAsync(Game game) => FindAsync(game, wide: true);

    /// <summary>Keeps a copy of a picture the user chose.</summary>
    public static void Choose(Game game, string picture) =>
        Save(game.Key, File.ReadAllBytes(picture), wide: false);

    private static async Task<SKImage?> FindAsync(Game game, bool wide)
    {
        if ((wide ? game.LocalWide : game.LocalCover) is { } local && File.Exists(local) && SKImage.FromEncodedData(local) is { } found)
            return found;

        var bytes = ReadSaved(game.Key, wide) ?? await DownloadAsync(game, wide);
        return bytes is null ? null : SKImage.FromEncodedData(bytes);
    }

    private static SKImage? TryIcon(Game game)
    {
        try { return ShellIcon.Load(game); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static async Task<byte[]?> DownloadAsync(Game game, bool wide)
    {
        var id = (wide ? "wide " : "cover ") + game.Key;
        lock (Unavailable) if (Unavailable.Contains(id)) return null;
        try
        {
            var url = game.Source switch
            {
                GameSource.Steam => "https://cdn.cloudflare.steamstatic.com/steam/apps/" + game.LaunchId +
                                    (wide ? "/library_hero.jpg" : "/library_600x900.jpg"),
                GameSource.Xbox => await StoreArtAsync(game.StoreId, wide),
                _ => wide ? null : game.CoverUrl,
            };
            if (url is not null)
            {
                var picture = await Http.Value.GetByteArrayAsync(url);
                Save(game.Key, picture, wide);
                return picture;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or JsonException)
        {
            // Offline, or not published. Tried again next time the app opens.
        }
        lock (Unavailable) Unavailable.Add(id);
        return null;
    }

    private static async Task<string?> StoreArtAsync(string? storeId, bool wide)
    {
        if (storeId is null) return null;
        using var catalog = await CatalogAsync([storeId]);

        string[] kinds = wide ? ["SuperHeroArt", "TitledHeroArt"] : ["Poster", "BoxArt", "Logo", "Tile"];
        return (from product in catalog.RootElement.GetProperty("Products").EnumerateArray()
                from text in product.GetProperty("LocalizedProperties").EnumerateArray()
                from image in text.GetProperty("Images").EnumerateArray()
                let rank = Array.IndexOf(kinds, image.GetProperty("ImagePurpose").GetString())
                where rank >= 0
                orderby rank
                select $"https:{image.GetProperty("Uri").GetString()}" + (wide ? "?w=1920&h=1080" : rank == 0 ? "?w=400&h=600" : "?w=300&h=300"))
            .FirstOrDefault();
    }

    /// <summary>What the Store's public catalog says about these products. It only learns their ids.</summary>
    public static Task<JsonDocument> CatalogAsync(IEnumerable<string> storeIds) =>
        GetJsonAsync("https://displaycatalog.mp.microsoft.com/v7.0/products" +
                     $"?bigIds={string.Join(',', storeIds)}&market=US&languages=en-US");

    public static async Task<JsonDocument> GetJsonAsync(string url)
    {
        await using var answer = await Http.Value.GetStreamAsync(url);
        return await JsonDocument.ParseAsync(answer);
    }

    private static byte[]? ReadSaved(string key, bool wide)
    {
        try
        {
            var path = SavedPath(key, wide);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch (IOException)
        {
            return null; // Downloaded again instead.
        }
    }

    private static void Save(string key, byte[] picture, bool wide)
    {
        File.WriteAllBytes(SavedPath(key, wide), picture);
    }

    private static string SavedPath(string key, bool wide) => Path.Combine(Storage.CoverFolder, NameOf(key, wide) + ".img");

    private static string NameOf(string key, bool wide) => key.Replace(':', '-') + (wide ? "-wide" : "");
}
