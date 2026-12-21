namespace ConsoleUI.Core;

public static class SteamLibrary
{
    private const int FullyInstalled = 4;
    private static readonly string[] CoverNames = ["library_600x900.jpg", "library_capsule.jpg"];

    public static ScanResult Scan(string steamRoot)
    {
        var games = new Dictionary<string, Game>();
        var problems = new List<string>();
        if (!Directory.Exists(steamRoot)) return new([], []);

        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(steamRoot) };
        var index = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        try
        {
            if (File.Exists(index) && VdfNode.Parse(File.ReadAllText(index)).Children.TryGetValue("libraryfolders", out var folders))
                foreach (var folder in folders.Children.Values)
                    if (folder.Values.TryGetValue("path", out var path) && !string.IsNullOrWhiteSpace(path))
                        libraries.Add(Path.GetFullPath(path));
        }
        catch (Exception e) when (IsFileProblem(e))
        {
            problems.Add("Steam's list of library folders could not be read. Restart Steam, then rescan.");
        }

        foreach (var library in libraries)
        {
            var apps = Path.Combine(library, "steamapps");
            try
            {
                if (!Directory.Exists(apps)) continue;
                foreach (var manifest in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                {
                    try { Add(games, manifest, steamRoot); }
                    catch (Exception e) when (IsFileProblem(e))
                    {
                        problems.Add($"A Steam game could not be read ({Path.GetFileName(manifest)}).");
                    }
                }
            }
            catch (Exception e) when (IsFileProblem(e))
            {
                problems.Add($"A Steam library folder could not be opened: {library}");
            }
        }
        return new(games.Values.ToList(), problems);
    }

    private static void Add(Dictionary<string, Game> games, string manifest, string steamRoot)
    {
        if (!VdfNode.Parse(File.ReadAllText(manifest)).Children.TryGetValue("AppState", out var app)) return;
        if (!app.Values.TryGetValue("appid", out var id) || !uint.TryParse(id, out _)) return;
        if (!app.Values.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name)) return;
        if (!app.Values.TryGetValue("StateFlags", out var flags) || !int.TryParse(flags, out var state)) return;
        if ((state & FullyInstalled) == 0 || IsTool(id, name)) return;
        games[id] = new Game(name, "Steam", $"steam://rungameid/{id}", FindCover(steamRoot, id), null, FindHero(steamRoot, id));
    }

    // Components Steam installs next to games but that are not games.
    private static bool IsTool(string id, string name) =>
        id == "228980"
        || name.StartsWith("Proton ", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase);

    private static string? FindCover(string steamRoot, string id)
    {
        var cache = Path.Combine(steamRoot, "appcache", "librarycache");
        try
        {
            var flat = Path.Combine(cache, $"{id}_library_600x900.jpg");
            if (File.Exists(flat)) return flat;
            var folder = Path.Combine(cache, id);
            if (!Directory.Exists(folder)) return null;
            foreach (var wanted in CoverNames)
            {
                var found = Directory.EnumerateFiles(folder, wanted, SearchOption.AllDirectories).FirstOrDefault();
                if (found is not null) return found;
            }
        }
        catch (Exception e) when (IsFileProblem(e)) { /* A missing cover is not an error. */ }
        return null;
    }

    /// <summary>The wide picture Steam keeps for the library page of a game, if it has downloaded one.</summary>
    private static string? FindHero(string steamRoot, string id)
    {
        var cache = Path.Combine(steamRoot, "appcache", "librarycache");
        try
        {
            var flat = Path.Combine(cache, $"{id}_library_hero.jpg");
            if (File.Exists(flat)) return flat;
            var folder = Path.Combine(cache, id);
            if (!Directory.Exists(folder)) return null;
            return Directory.EnumerateFiles(folder, "library_hero.jpg", SearchOption.AllDirectories).FirstOrDefault();
        }
        catch (Exception e) when (IsFileProblem(e)) { return null; }
    }

    private static bool IsFileProblem(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
}
