using System.Text.Json;

namespace ConsoleUI.Core;

public static class EpicLibrary
{
    public static ScanResult Scan(string manifestFolder)
    {
        var games = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        try
        {
            if (!Directory.Exists(manifestFolder)) return new([], []);
            foreach (var file in Directory.EnumerateFiles(manifestFolder, "*.item"))
            {
                try { Add(games, file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
                {
                    problems.Add($"An Epic game could not be read ({Path.GetFileName(file)}).");
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problems.Add("The Epic Games folder could not be opened.");
        }
        return new(games.Values.ToList(), problems);
    }

    private static void Add(Dictionary<string, Game> games, string file)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var item = doc.RootElement;
        if (item.ValueKind != JsonValueKind.Object) return;

        var app = Text(item, "AppName");
        var name = Text(item, "DisplayName");
        var folder = Text(item, "InstallLocation");
        if (app is null || name is null || folder is null || !Directory.Exists(folder)) return;
        if (item.TryGetProperty("bIsIncompleteInstall", out var incomplete) && incomplete.ValueKind == JsonValueKind.True) return;

        // Add-ons point to another game; tools and engines are not in the "games" category.
        var main = Text(item, "MainGameAppName");
        if (main is not null && !main.Equals(app, StringComparison.OrdinalIgnoreCase)) return;
        if (item.TryGetProperty("AppCategories", out var categories) && categories.ValueKind == JsonValueKind.Array
            && categories.GetArrayLength() > 0
            && !categories.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "games")) return;

        var space = Text(item, "CatalogNamespace");
        var id = Text(item, "CatalogItemId");
        var target = space is not null && id is not null
            ? $"{Uri.EscapeDataString(space)}%3A{Uri.EscapeDataString(id)}%3A{Uri.EscapeDataString(app)}"
            : Uri.EscapeDataString(app);
        games[app] = new Game(name, "Epic Games", $"com.epicgames.launcher://apps/{target}?action=launch&silent=true", null);
    }

    private static string? Text(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;
}
