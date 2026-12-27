using System.IO;
using System.Net.Http;

namespace ConsoleUI.Shell;

/// <summary>
/// Cover and wide picture for Rockstar games. Their launcher keeps none we can read, so the pictures Steam publishes for
/// the same title are downloaded once and kept in %LOCALAPPDATA%\Hearthpad\covers. Only the picture's address is sent.
/// </summary>
internal static class RockstarArt
{
    private const string Server = "https://cdn.cloudflare.steamstatic.com/steam/apps";
    private static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(6) };

    // Rockstar title id -> Steam ids of the same game, best first.
    private static readonly Dictionary<string, int[]> SteamIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gta5"] = [271590], ["gta5_gen9"] = [3240220, 271590], ["rdr"] = [2668510], ["rdr2"] = [1174180],
        ["gta4"] = [12210], ["mp3"] = [204100], ["lanoire"] = [110800], ["lanoirevr"] = [722230], ["bully"] = [12200],
        ["gta3"] = [12100], ["gtavc"] = [12110], ["gtasa"] = [12120],
        ["gta3unreal"] = [1546970], ["gtavcunreal"] = [1546990], ["gtasaunreal"] = [1547000]
    };

    /// <summary>The pictures' paths, or null for those that could not be had. A missing one is tried again next scan.</summary>
    public static (string? Cover, string? Hero) For(string titleId) =>
        SteamIds.TryGetValue(titleId, out var ids)
            ? (Get($"{titleId}_cover.jpg", ids, "library_600x900_2x.jpg", "library_600x900.jpg"),
               Get($"{titleId}_hero.jpg", ids, "library_hero.jpg"))
            : (null, null);

    private static string? Get(string file, int[] ids, params string[] names)
    {
        var path = Path.Combine(Log.Folder, "covers", file);
        if (File.Exists(path)) return path;
        foreach (var id in ids)
        foreach (var name in names)
        {
            try
            {
                using var answer = Web.GetAsync($"{Server}/{id}/{name}").GetAwaiter().GetResult();
                if (!answer.IsSuccessStatusCode) continue;
                var bytes = answer.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                if (bytes.Length < 1000 || bytes[0] != 0xFF || bytes[1] != 0xD8) continue; // not a JPEG
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path + ".tmp", bytes);
                File.Move(path + ".tmp", path, true);
                return path;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
            {
                Log.Write($"Rockstar art: {file} not downloaded ({e.Message})");
                return null; // Offline or blocked: do not try every other address too.
            }
        }
        Log.Write($"Rockstar art: no picture found for {file}");
        return null;
    }
}
