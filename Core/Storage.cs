using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameApp.Core;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<Game>))]
[JsonSerializable(typeof(Preferences))]
[JsonSerializable(typeof(GamePassCatalog))]
[JsonSerializable(typeof(Dictionary<string, StoreProduct>))]
internal sealed partial class StorageJson : JsonSerializerContext;

/// <summary>Saves everything in a "data" folder beside the app, or in the user's own folder when the app can't write there.</summary>
public static partial class Storage
{
    private static readonly string Folder = FindFolder();

    public static string CoverFolder { get; } =
        Directory.CreateDirectory(Path.Combine(Folder, "covers")).FullName;

    private static string LibraryFile => Path.Combine(Folder, "library.json");
    private static string PreferencesFile => Path.Combine(Folder, "preferences.json");
    private static string ProductsFile => Path.Combine(Folder, "products.bin");
    private static string GamePassFile => Path.Combine(Folder, "gamepass.json");

    public static List<Game> LoadLibrary() =>
        Load(LibraryFile, json => JsonSerializer.Deserialize(json, StorageJson.Default.ListGame)) ?? [];

    public static void SaveLibrary(List<Game> games) =>
        Save(LibraryFile, JsonSerializer.SerializeToUtf8Bytes(games, StorageJson.Default.ListGame));

    public static Preferences LoadPreferences() =>
        Load(PreferencesFile, json => JsonSerializer.Deserialize(json, StorageJson.Default.Preferences)) ?? new();

    public static void SavePreferences(Preferences preferences) =>
        Save(PreferencesFile, JsonSerializer.SerializeToUtf8Bytes(preferences, StorageJson.Default.Preferences));

    // Encrypted because it names every owned game.
    public static Dictionary<string, StoreProduct> LoadProducts() =>
        Load(ProductsFile, data => JsonSerializer.Deserialize(UserSecret.Unprotect(data), StorageJson.Default.DictionaryStringStoreProduct)) ?? [];

    public static void SaveProducts(Dictionary<string, StoreProduct> products) =>
        Save(ProductsFile, UserSecret.Protect(JsonSerializer.SerializeToUtf8Bytes(products, StorageJson.Default.DictionaryStringStoreProduct)));

    public static GamePassCatalog? LoadGamePass() =>
        Load(GamePassFile, json => JsonSerializer.Deserialize(json, StorageJson.Default.GamePassCatalog));

    public static void SaveGamePass(GamePassCatalog catalog) =>
        Save(GamePassFile, JsonSerializer.SerializeToUtf8Bytes(catalog, StorageJson.Default.GamePassCatalog));

    private static string FindFolder()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "data");
        // Data that is there is always used, so a passing problem can't make the app start over somewhere else.
        if (Directory.Exists(beside)) return beside;
        try
        {
            return Directory.CreateDirectory(beside).FullName;
        }
        catch (UnauthorizedAccessException) // The app is in a folder such as Program Files.
        {
            return Directory.CreateDirectory(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Onepad", "data")).FullName;
        }
    }

    private static T? Load<T>(string file, Func<byte[], T?> read) where T : class
    {
        if (!File.Exists(file)) return null;
        try
        {
            return read(File.ReadAllBytes(file));
        }
        catch (Exception e) when (e is JsonException or CryptographicException)
        {
            // Keep the damaged file so nothing is lost, and start fresh.
            File.Move(file, file + ".damaged", overwrite: true);
            return null;
        }
    }

    // Write to the side, then swap, so a crash cannot leave half a file.
    private static void Save(string file, byte[] json)
    {
        File.WriteAllBytes(file + ".tmp", json);
        File.Move(file + ".tmp", file, overwrite: true);
    }
}
