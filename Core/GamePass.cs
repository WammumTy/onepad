using System.Runtime.InteropServices;
using System.Text.Json;

namespace GameApp.Core;

/// <summary>Keeps the list of games in Game Pass for PC, which Microsoft publishes and changes every few days.</summary>
public static class GamePass
{
    // Two lists that don't overlap. EA Play comes with both passes below.
    private static readonly string[] Lists =
    [
        "fdd9e2a7-0fee-49f6-ad69-4354098401ff", // All PC Games
        "1d33fbb9-b895-4732-a8ca-a55c8b99fa2c", // EA Play on PC
    ];

    /// <summary>PC Game Pass and Game Pass Ultimate, the plans that hold everything on those lists.</summary>
    public static readonly string[] Plans = ["CFQ7TTC0KGQ8", "CFQ7TTC0KHS0"];

    private const string DefaultCountry = "US";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);

    public static HashSet<string> Ids() => Storage.LoadGamePass()?.Ids ?? [];

    /// <summary>Gets the lists again when they are a day old. True when a game came or went.</summary>
    public static async Task<bool> RefreshAsync()
    {
        var saved = Storage.LoadGamePass();
        if (saved is not null && DateTime.UtcNow - saved.Checked < CheckInterval) return false;

        // The list differs by country. One without Game Pass gets an empty answer.
        var ids = await ListAsync(Country());
        if (ids.Count == 0) ids = await ListAsync(DefaultCountry);
        if (ids.Count == 0) return false;

        Storage.SaveGamePass(new GamePassCatalog(DateTime.UtcNow, ids));
        return saved is null || !saved.Ids.SetEquals(ids);
    }

    private static async Task<HashSet<string>> ListAsync(string country)
    {
        var ids = new HashSet<string>();
        foreach (var list in Lists)
        {
            using var json = await Covers.GetJsonAsync($"https://catalog.gamepass.com/sigls/v2?id={list}&language=en-us&market={country}");
            // The first entry describes the list itself.
            foreach (var entry in json.RootElement.EnumerateArray())
                if (entry.TryGetProperty("id", out var id) && id.GetString() is { } product) ids.Add(product.ToUpperInvariant());
        }
        return ids;
    }

    /// <summary>The country picked in Windows' region settings, such as "US".</summary>
    private static string Country()
    {
        var name = new char[8];
        var length = GetUserDefaultGeoName(name, name.Length);
        // Some regions are numbers, such as "001" for the world. The length counts the ending zero.
        return length == 3 && name.Take(2).All(char.IsAsciiLetterUpper) ? new string(name, 0, 2) : DefaultCountry;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetUserDefaultGeoName([Out] char[] name, int size);
}
