using System.Text.Json;
using Microsoft.Win32;

namespace GameApp.Core;

/// <summary>
/// Finds Xbox and Microsoft Store games the user could install: the ones they own, and those in their Game Pass. The Store app keeps a list of
/// product ids on this PC; their names come from the Store's public catalog, which is asked once per product.
/// </summary>
public static class StoreLibrary
{
    private const int CatalogLimit = 20;

    private static readonly string StoreCache = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        @"Packages\Microsoft.WindowsStore_8wekyb3d8bbwe\LocalCache");

    public static List<Game> Scan()
    {
        var products = Storage.LoadProducts();
        var installed = InstalledPackages();
        var games = new List<Game>();
        var (owned, hasGamePass) = Entitlements();
        foreach (var id in owned)
            if (products.GetValueOrDefault(id) is { Package: not null } product) Add(id, product, gamePass: false);
        // Microsoft lists these for PC itself. Some come from another launcher and have no package to go by.
        foreach (var id in hasGamePass ? GamePass.Ids() : [])
            if (products.GetValueOrDefault(id) is { Name: not "" } product) Add(id, product, gamePass: true);
        return games;

        void Add(string id, StoreProduct product, bool gamePass)
        {
            if (product.Package is { } package && installed.Contains(package)) return;
            games.Add(new Game
            {
                Key = "xbox:" + (product.Package ?? id),
                Name = product.Name,
                Source = GameSource.Xbox,
                LaunchId = id,
                StoreId = id,
                GamePass = gamePass,
                State = GameState.NotInstalled,
            });
        }
    }

    /// <summary>Looks up products that are new to this app. True when the list of games may have changed.</summary>
    public static async Task<bool> LearnAsync()
    {
        var products = Storage.LoadProducts();
        var (wanted, hasGamePass) = Entitlements();
        var changed = hasGamePass && await GamePass.RefreshAsync();
        if (hasGamePass) wanted.UnionWith(GamePass.Ids());
        var unknown = wanted.Where(id => !products.ContainsKey(id)).ToList();
        if (unknown.Count == 0) return changed;

        try
        {
            foreach (var ids in unknown.Chunk(CatalogLimit))
            {
                using var catalog = await Covers.CatalogAsync(ids);
                foreach (var product in catalog.RootElement.GetProperty("Products").EnumerateArray())
                    if (Text(product, "ProductId") is { } id) products[id] = ToProduct(product);
                // The catalog leaves out products that were withdrawn, so those aren't asked for again.
                foreach (var id in ids) products.TryAdd(id, new StoreProduct("", null));
            }
        }
        finally
        {
            Storage.SaveProducts(products); // Keeps what was learned if the connection drops halfway.
        }
        return true;
    }

    /// <summary>The games the user owns, and whether they have a Game Pass that covers PC.</summary>
    private static (HashSet<string> Owned, bool HasGamePass) Entitlements()
    {
        var hasGamePass = false;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(StoreCache)) return (ids, false);
        foreach (var file in Directory.EnumerateFiles(StoreCache, "*PersistentEntitlementsCache.json"))
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var json = JsonDocument.Parse(stream);
                foreach (var item in json.RootElement.GetProperty("Entitlements").EnumerateArray())
                {
                    // The end date isn't checked: the Store only updates it now and then, long after a renewal.
                    if (GamePass.Plans.Contains(Text(item, "ProductId")) && Text(item, "Status") == "Active") hasGamePass = true;
                    if (Text(item, "ProductFamily") == "Games" && Text(item, "Status") == "Active"
                        && !item.GetProperty("IsTrial").GetBoolean()
                        // A subscription lists its whole catalog here, each game ending with the paid month.
                        && item.GetProperty("EndDateUtc").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddYears(10)
                        && Text(item, "ProductId") is { } id)
                        ids.Add(id);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
                                          or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                // The Store is writing its list, or changed how it writes it.
            }
        }
        return (ids, hasGamePass);
    }

    private static StoreProduct ToProduct(JsonElement product)
    {
        var name = product.GetProperty("LocalizedProperties").EnumerateArray()
            .Select(text => Text(text, "ProductTitle")).FirstOrDefault(title => !string.IsNullOrWhiteSpace(title));
        var runsOnPc = (from listing in product.GetProperty("DisplaySkuAvailabilities").EnumerateArray()
                        from package in List(listing.GetProperty("Sku").GetProperty("Properties"), "Packages")
                        from platform in List(package, "PlatformDependencies")
                        select Text(platform, "PlatformName")).Any(p => p is "Windows.Desktop" or "Windows.Universal");
        return new StoreProduct(name ?? "", runsOnPc && name is not null
            ? Text(product.GetProperty("Properties"), "PackageIdentityName") : null);
    }

    // Windows lists every installed package here, as Name_Version_Processor__Publisher.
    private static HashSet<string> InstalledPackages()
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
        return (key?.GetSubKeyNames() ?? []).Select(name => name.Split('_')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<JsonElement> List(JsonElement element, string name) =>
        element.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
