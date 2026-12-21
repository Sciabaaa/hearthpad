using System.Text.RegularExpressions;

namespace ConsoleUI.Core;

/// <summary>One tile. Key identifies it in the saved choices.</summary>
public sealed record Item(string Key, string Name, string Store, string LaunchUri,
    string? WorkingDirectory, string? CoverPath, string? AppId, bool DetectedGame, bool Older = false, string? HeroPath = null);

public sealed record Section(string Title, IReadOnlyList<Item> Items);

public sealed record Library(IReadOnlyList<Section> Games, IReadOnlyList<Section> Apps);

/// <summary>Merges what the launchers report with the Start menu and the user's choices.</summary>
public static class Catalog
{
    public const string AppsPrefix = @"shell:AppsFolder\";

    // Publisher in "Installed apps" -> launcher, for launchers without a readable game list.
    private static readonly (string Publisher, string Store)[] Publishers =
    [
        ("Electronic Arts", "EA"), ("Blizzard Entertainment", "Battle.net"),
        ("Rockstar Games", "Rockstar"), ("Riot Games", "Riot")
    ];

    // Programs from those publishers that are not games.
    private static readonly string[] NotAGame =
        ["launcher", "client", "ea app", "ea desktop", "origin", "battle.net", "social club", "anticheat", "anti-cheat", "vanguard", "updater"];

    public static IEnumerable<Game> FromInstalled(IEnumerable<Installed> installed, IReadOnlyList<StartApp> apps)
    {
        foreach (var program in installed)
        {
            var store = Publishers.FirstOrDefault(p => program.Publisher.Contains(p.Publisher, StringComparison.OrdinalIgnoreCase)).Store;
            if (store is null || NotAGame.Any(w => program.Name.Contains(w, StringComparison.OrdinalIgnoreCase))) continue;
            // Only list it if the Start menu knows how to open it: guessing a program file is unsafe.
            var app = apps.FirstOrDefault(a => Normalize(a.Name) == Normalize(program.Name));
            if (app is not null) yield return new Game(app.Name, store, AppsPrefix + app.Id, null);
        }
    }

    public static Library Build(IEnumerable<Game> detected, IReadOnlyList<StartApp> apps, Preferences preferences)
    {
        var all = new List<Item>();
        var names = new HashSet<string>();
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The first source that reports a game wins.
        foreach (var game in detected)
        {
            var name = Normalize(game.Name);
            var app = game.LaunchUri.StartsWith(AppsPrefix, StringComparison.Ordinal)
                ? apps.FirstOrDefault(a => AppsPrefix + a.Id == game.LaunchUri)
                : apps.FirstOrDefault(a => Normalize(a.Name) == name);
            if (app is not null) usedIds.Add(app.Id);
            if (!names.Add(name)) continue;
            all.Add(new Item(game.LaunchUri, game.Name, game.Store, game.LaunchUri,
                game.WorkingDirectory, game.CoverPath, app?.Id, true, false, game.HeroPath));
        }

        foreach (var app in apps)
        {
            if (usedIds.Contains(app.Id) || IsNoise(app) || names.Contains(Normalize(app.Name))) continue;
            all.Add(new Item(AppsPrefix + app.Id, app.Name, "App", AppsPrefix + app.Id, null, null, app.Id, false));
        }

        bool IsGame(Item item) => item.DetectedGame
            ? !preferences.NotGames.Contains(item.Key)
            : preferences.Games.Contains(item.Key);

        MarkOlderVersions(all);
        var games = Sort(all.Where(IsGame));

        // Favorites first, then one list per category, then everything (hidden entries included).
        var others = all.Where(i => !IsGame(i)).ToList();
        var sections = new List<Section> { new(Favorites, Sort(others.Where(i => preferences.Favorites.Contains(i.Key)))) };
        sections.AddRange(others.Where(i => !IsHidden(i, preferences))
            .GroupBy(i => CategoryOf(i, preferences))
            .OrderBy(g => Categories.All.ToList().IndexOf(g.Key))
            .Select(g => new Section(g.Key, Sort(g))));
        sections.Add(new(Everything, Sort(others)));
        return new(games.Count > 0 ? [new Section("", games)] : [], sections);
    }

    public const string Favorites = "Favorites";
    public const string Everything = "All apps";

    public static bool IsHidden(Item item, Preferences preferences) =>
        preferences.Hidden.Contains(item.Key)
        || (!preferences.Shown.Contains(item.Key) && !preferences.Favorites.Contains(item.Key)
            && (item.Older || Categories.IsTechnical(item.Name)));

    // "Photoshop 2026" next to "Photoshop 2027": only the newest stays in the categories.
    private static void MarkOlderVersions(List<Item> items)
    {
        var versions = items.Select((item, index) => (index, match: Regex.Match(item.Name, @"^(.+?) (20\d\d)$")))
            .Where(v => v.match.Success)
            .GroupBy(v => v.match.Groups[1].Value, StringComparer.OrdinalIgnoreCase);
        foreach (var program in versions)
        {
            var newest = program.Max(v => int.Parse(v.match.Groups[2].Value));
            foreach (var v in program.Where(v => int.Parse(v.match.Groups[2].Value) < newest))
                items[v.index] = items[v.index] with { Older = true };
        }
    }

    public static string CategoryOf(Item item, Preferences preferences) =>
        preferences.Categories.TryGetValue(item.Key, out var chosen) && Categories.All.Contains(Categories.Current(chosen))
            ? Categories.Current(chosen)
            : Categories.Guess(item.Name, item.AppId ?? "");

    private static List<Item> Sort(IEnumerable<Item> items) =>
        items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static string Normalize(string name) =>
        new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    // Uninstallers, manuals and web links that live in the Start menu.
    private static bool IsNoise(StartApp app)
    {
        string[] words = ["uninstall", "disinstalla", "readme", "read me", "release notes", "leggimi"];
        string[] endings = [".txt", ".chm", ".pdf", ".htm", ".html", ".url", ".rtf"];
        return words.Any(w => app.Name.Contains(w, StringComparison.OrdinalIgnoreCase))
            || endings.Any(x => app.Id.EndsWith(x, StringComparison.OrdinalIgnoreCase))
            || app.Id.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            || app.Id.StartsWith("steam://", StringComparison.OrdinalIgnoreCase)
            || app.Name == "ConsoleUI";
    }
}
