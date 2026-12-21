using ConsoleUI.Core;

var failed = 0;
void Check(string what, bool ok) { if (!ok) { failed++; Console.WriteLine("FAIL " + what); } else Console.WriteLine("ok   " + what); }

// Fake Steam and Epic installations in a temporary folder.
var root = Directory.CreateTempSubdirectory("consoleui-test-").FullName;
try
{
    var steam = Path.Combine(root, "Steam");
    var second = Path.Combine(root, "Library Two");
    Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
    Directory.CreateDirectory(Path.Combine(second, "steamapps"));
    File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
        "\"libraryfolders\"\n{\n \"0\" { \"path\" \"" + steam.Replace("\\", "\\\\") + "\" }\n \"1\" { \"path\" \"" + second.Replace("\\", "\\\\") + "\" }\n \"2\" { \"path\" \"/does/not/exist\" }\n}");
    void Manifest(string library, string id, string name, int state) =>
        File.WriteAllText(Path.Combine(library, "steamapps", $"appmanifest_{id}.acf"),
            $"\"AppState\"\n{{\n \"appid\" \"{id}\"\n \"name\" \"{name}\"\n \"StateFlags\" \"{state}\"\n}}");
    Manifest(steam, "10", "Alpha", 4);
    Manifest(second, "20", "Beta \\\"Quoted\\\"", 6);
    Manifest(steam, "30", "Downloading", 1026);
    Manifest(steam, "228980", "Steamworks Common Redistributables", 4);
    File.WriteAllText(Path.Combine(steam, "steamapps", "appmanifest_99.acf"), "broken {{{");
    var art = Path.Combine(steam, "appcache", "librarycache", "10", "abc123");
    Directory.CreateDirectory(art);
    File.WriteAllText(Path.Combine(art, "library_600x900.jpg"), "x");

    var s = SteamLibrary.Scan(steam);
    Check("steam finds games in both libraries", s.Games.Count == 2);
    Check("steam launch link", s.Games.Any(g => g.LaunchUri == "steam://rungameid/10"));
    Check("steam escaped quotes", s.Games.Any(g => g.Name == "Beta \"Quoted\""));
    Check("steam cover in subfolder", s.Games.Single(g => g.Name == "Alpha").CoverPath is not null);
    Check("steam missing", SteamLibrary.Scan(Path.Combine(root, "nope")).Games.Count == 0);

    var epic = Path.Combine(root, "Epic");
    Directory.CreateDirectory(epic);
    var dir = root.Replace("\\", "\\\\");
    void Item(string file, string app, string extra) =>
        File.WriteAllText(Path.Combine(epic, file + ".item"),
            $"{{\"AppName\":\"{app}\",\"DisplayName\":\"Game {app}\",\"InstallLocation\":\"{dir}\"{extra}}}");
    Item("a", "A", ",\"CatalogNamespace\":\"ns\",\"CatalogItemId\":\"id\",\"AppCategories\":[\"public\",\"games\"],\"MainGameAppName\":\"A\"");
    Item("b", "Dlc", ",\"MainGameAppName\":\"A\"");
    Item("c", "Engine", ",\"AppCategories\":[\"engines\"]");
    Item("d", "Half", ",\"bIsIncompleteInstall\":true");
    File.WriteAllText(Path.Combine(epic, "bad.item"), "{ not json");
    var e = EpicLibrary.Scan(epic);
    Check("epic keeps only the real game", e.Games.Count == 1);
    Check("epic launch link", e.Games[0].LaunchUri == "com.epicgames.launcher://apps/ns%3Aid%3AA?action=launch&silent=true");
    Check("epic reports the broken file", e.Problems.Count == 1);
}
finally { Directory.Delete(root, true); }

Check("grid right stops at end", GridNavigation.Next(6, 7, 3, Move.Right) == 6);
Check("grid down to short row", GridNavigation.Next(5, 7, 3, Move.Down) == 6);
Check("grid down on last row stays", GridNavigation.Next(6, 7, 3, Move.Down) == 6);
Check("grid up on first row stays", GridNavigation.Next(1, 7, 3, Move.Up) == 1);
Check("grid empty", GridNavigation.Next(0, 0, 3, Move.Down) == -1);

// Catalog: launchers, Start menu and the user's choices.
var startApps = new List<StartApp>
{
    new("Mozilla.Firefox", "Firefox"), new("ps.exe", "Adobe Photoshop 2026"), new("sims", "The Sims 4"),
    new("x.url", "Some website"), new("u", "Uninstall Foo"), new("steam://rungameid/10", "Alpha"), new("solo", "My Indie Game")
};
var fromInstalled = Catalog.FromInstalled(
    [new("The Sims™ 4", "Electronic Arts Inc."), new("EA app", "Electronic Arts"), new("Unknown Thing", "Riot Games, Inc")], startApps).ToList();
Check("publisher games need a start menu entry", fromInstalled.Count == 1 && fromInstalled[0].Store == "EA");
var steamGame = new Game("Alpha", "Steam", "steam://rungameid/10", null);
var prefs = new Preferences();
var lib = Catalog.Build([steamGame, .. fromInstalled], startApps, prefs);
Check("games tab", lib.Games.Single().Items.Count == 2);
var appNames = lib.Apps.Single(x => x.Title == "All apps").Items.Select(i => i.Name).ToList();
Check("noise and duplicates hidden", appNames.Count == 3 && !appNames.Contains("Alpha"));
Check("categories", lib.Apps.Select(x => x.Title).SequenceEqual(["Favorites", "Internet", "Creative", "Tools", "All apps"]));
var indie = lib.Apps.Single(x => x.Title == "All apps").Items.Single(i => i.Name == "My Indie Game");
prefs.SetGame(indie.Key, indie.DetectedGame, true);
prefs.SetGame(steamGame.LaunchUri, true, false);
prefs.Categories["shell:AppsFolder\\Mozilla.Firefox"] = "Media";
var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "preferences.json");
prefs.Save(file);
prefs.Save(file);
var (loaded, problem) = Preferences.Load(file);
lib = Catalog.Build([steamGame, .. fromInstalled], startApps, loaded);
Check("choices saved", problem is null && lib.Games.Single().Items.Any(i => i.Name == "My Indie Game") && lib.Games.Single().Items.All(i => i.Name != "Alpha"));
Check("chosen category", lib.Apps.Single(x => x.Title == "Media").Items.Single().Name == "Firefox");
File.WriteAllText(file, "{ broken");
Check("damaged choices reported and kept", Preferences.Load(file).Problem is not null && File.Exists(file + ".damaged"));
Directory.Delete(Path.GetDirectoryName(file)!, true);
Check("word is not wordpad-like", Categories.Guess("Keyword Tool", "") == "Tools");
Check("italian windows tool", Categories.Guess("Impostazioni", "") == "Tools");

var tools = new List<StartApp> { new("a", "Firefox"), new("b", "Event Viewer"), new("c", "Git Bash"), new("d", "Runway") };
var choices = new Preferences();
List<string> In(string title) => Catalog.Build([], tools, choices).Apps.FirstOrDefault(x => x.Title == title)?.Items.Select(i => i.Name).ToList() ?? [];
Check("technical entries only in All apps", In("All apps").Count == 4 && In("Tools").SequenceEqual(["Runway"]));
var viewer = Catalog.AppsPrefix + "b";
choices.SetHidden(viewer, false);
Check("show a technical entry", In("Tools").Contains("Event Viewer"));
choices.Favorites.Add(Catalog.AppsPrefix + "a");
Check("favorites", In("Favorites").SequenceEqual(["Firefox"]) && In("Internet").SequenceEqual(["Firefox"]));
choices.SetHidden(Catalog.AppsPrefix + "a", true);
Check("hidden leaves categories and favorites", In("Internet").Count == 0 && In("Favorites").Count == 0 && In("All apps").Contains("Firefox"));
choices.Categories[Catalog.AppsPrefix + "d"] = "Creativity";
Check("choice from 0.2 still works", In("Creative").SequenceEqual(["Runway"]));

foreach (var (app, category) in new[] { ("EA", "Launchers"), ("Minecraft Launcher", "Launchers"), ("Game Bar", "Tools"), ("RTSS", "Tools"), ("NextDNS", "Internet"), ("Atlas", "Tools") })
    Check($"{app} goes to {category}", Categories.Guess(app, "") == category);
Check("error reporter is technical", Categories.IsTechnical("EA Error Reporter"));
Check("dominant color ignores white", Tint.Dominant([255, 255, 255, 255, 0, 0, 200, 255]) == new Rgb(200, 0, 0));
Check("grey picture has no color", Tint.Dominant([9, 9, 9, 255, 200, 200, 200, 255]) is null);
Check("transparent picture has no color", Tint.Dominant([0, 0, 200, 0]) is null);
Check("color mix", new Rgb(0, 0, 0).Mix(new Rgb(100, 200, 50), 0.5) == new Rgb(50, 100, 25));

var two = Catalog.Build([], [new("p6", "Adobe Photoshop 2026"), new("p7", "Adobe Photoshop 2027")], new Preferences());
Check("only newest version in category", two.Apps.Single(x => x.Title == "Creative").Items.Single().Name.EndsWith("2027"));
Check("both versions in All apps", two.Apps.Single(x => x.Title == "All apps").Items.Count == 2);
var recent = new Preferences();
recent.AddRecent("a"); recent.AddRecent("b"); recent.AddRecent("a");
Check("recent order without repeats", recent.Recent.SequenceEqual(["a", "b"]));
Check("recent time saved", recent.RecentTimes.ContainsKey("a") && recent.RecentTimes.Count == 2);
recent.RemoveRecent("a");
Check("recent removed with its time", recent.Recent.SequenceEqual(["b"]) && !recent.RecentTimes.ContainsKey("a"));
var then = new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
Check("ago just now", RelativeTime.Ago(then, then.AddSeconds(30), "Played") == "Played just now");
Check("ago 1 minute", RelativeTime.Ago(then, then.AddSeconds(90), "Played") == "Played 1 minute ago");
Check("ago 2 hours", RelativeTime.Ago(then, then.AddMinutes(150), "Played") == "Played 2 hours ago");
Check("ago 1 day", RelativeTime.Ago(then, then.AddHours(30), "Opened") == "Opened 1 day ago");
Check("ago 2 weeks", RelativeTime.Ago(then, then.AddDays(15), "Played") == "Played 2 weeks ago");
Check("ago old date", RelativeTime.Ago(then, then.AddDays(90), "Played").StartsWith("Played on "));
Check("ago clock set back", RelativeTime.Ago(then, then.AddHours(-3), "Played") == "Played just now");
byte[] Picture(int from, int to) { var p = new byte[64 * 64 * 4]; for (var y = from; y < to; y++) for (var x = from; x < to; x++) p[(y * 64 + x) * 4 + 3] = 255; return p; }
Check("small icon detected", Tint.IsSmallInside(Picture(26, 38), 64, 64));
Check("full icon kept", !Tint.IsSmallInside(Picture(6, 58), 64, 64));
Check("home rows down", GridNavigation.NextInSections(4, [5, 3], 100, Move.Down) == 7);
Check("home rows up", GridNavigation.NextInSections(5, [5, 3], 100, Move.Up) == 0);

var interfaces = string.Join("\n", "There is 1 interface on the system:", "", "    Name                   : Wi-Fi",
    "    State                  : connected", "    SSID                   : Home Net", "    BSSID                  : aa:bb:cc:dd:ee:ff");
Check("netsh connected network", Netsh.ConnectedSsid(interfaces) == "Home Net");
Check("netsh not connected", Netsh.ConnectedSsid("    State                  : disconnected\n    SSID                   : ") is null);
var profiles = string.Join("\n", "Profiles on interface Wi-Fi:", "", "Group policy profiles (read only)", "    <None>", "", "User profiles",
    "    All User Profile     : Home Net", "    All User Profile     : Cafe");
var saved = Netsh.Profiles(profiles);
Check("netsh saved networks", saved.Count == 2 && saved.Contains("Home Net") && saved.Contains("Cafe"));
var visible = string.Join("\n", "Interface name : Wi-Fi", "There are 2 networks currently visible.", "",
    "SSID 1 : Home Net", "    Network type            : Infrastructure", "    BSSID 1                 : aa:bb:cc:dd:ee:ff",
    "         Signal             : 80%", "         Radio type         : 802.11ac", "",
    "SSID 2 : Cafe", "    Authentication          : Open", "    BSSID 1                 : 11:22:33:44:55:66", "         Signal             : 45%",
    "SSID 3 : ", "    BSSID 1                 : 00:00:00:00:00:01", "         Signal             : 10%");
var networks = Netsh.Visible(visible, ["Home Net"]);
Check("netsh visible count (hidden one skipped)", networks.Count == 2);
Check("netsh signal", networks[0].Name == "Home Net" && networks[0].Signal == 80 && networks[1].Signal == 45);
Check("netsh saved flag", networks[0].Saved && !networks[1].Saved);
Check("netsh empty text", Netsh.Visible("", []).Count == 0 && Netsh.Profiles("").Count == 0 && Netsh.ConnectedSsid("") is null);

// Updates tab texts.
Check("update size empty", UpdateText.Size(0) == "");
Check("update size MB", UpdateText.Size(85.0 * 1024 * 1024) == "85 MB");
Check("update size GB", UpdateText.Size(1.5 * 1024 * 1024 * 1024) == "1.5 GB");
Check("update size KB", UpdateText.Size(2048) == "2 KB");
var today = new DateTime(2026, 12, 18);
Check("age years", UpdateText.Age(new DateTime(2023, 12, 1), today) == "3 years old");
Check("age months", UpdateText.Age(new DateTime(2026, 2, 1), today) == "10 months old");
Check("age new", UpdateText.Age(new DateTime(2026, 12, 1), today) == "New");
Check("age unknown or future", UpdateText.Age(null, today) == "" && UpdateText.Age(new DateTime(2027, 1, 1), today) == "");
Check("one line", UpdateText.OneLine("a\r\nb\tc") == "a b c" && UpdateText.OneLine(null) == "");
Check("one line cut", UpdateText.OneLine(new string('x', 50), 10).Length == 10);
Check("day text", UpdateText.Day(new DateTime(2026, 12, 15)) == "Dec 15, 2026");

// Icons: a smooth picture is an enlarged small one; noise is genuinely sharp.
{
    const int n = 256;
    var soft = new byte[n * n * 4];
    var noisy = new byte[n * n * 4];
    var random = new Random(1);
    for (var p = 0; p < n * n; p++)
    {
        var x = p % n;
        soft[p * 4] = (byte)(x * 255 / (n - 1)); soft[p * 4 + 1] = (byte)(x / 2); soft[p * 4 + 2] = 40; soft[p * 4 + 3] = 255;
        for (var c = 0; c < 3; c++) noisy[p * 4 + c] = (byte)random.Next(256);
        noisy[p * 4 + 3] = 255;
    }
    Check("icon smooth picture counts as enlarged", IconSharpen.NativeSize(soft, n, true) < 128);
    Check("icon noisy picture counts as sharp", IconSharpen.NativeSize(noisy, n, true) == n);
    Check("icon sharp picture left alone", IconSharpen.Improve(noisy, n, true) is null);
    var better = IconSharpen.Improve(soft, n, true);
    Check("icon enlarged picture is improved", better is { Size: n } && better.Value.Pixels.Length == n * n * 4);
    var small = new byte[48 * 48 * 4];
    Array.Fill(small, (byte)200);
    var grown = IconSharpen.Improve(small, 48, false);
    Check("icon small one grows four times", grown is { Size: 192 } && grown.Value.Pixels.Length == 192 * 192 * 4);
    Check("icon flat color stays flat", grown is not null && grown.Value.Pixels[0] == 200 && grown.Value.Pixels[^5] == 200);
}

var pad = new PadReader();
Check("held at start is ignored", pad.Read(PadButton.Accept, 0) == PadButton.None);
pad.Read(PadButton.None, 10);
Check("press once", pad.Read(PadButton.Accept, 20) == PadButton.Accept);
Check("accept does not repeat", pad.Read(PadButton.Accept, 5000) == PadButton.None);
Check("direction press", pad.Read(PadButton.Down, 6000) == PadButton.Down);
Check("no early repeat", pad.Read(PadButton.Down, 6200) == PadButton.None);
Check("repeat", pad.Read(PadButton.Down, 6400) == PadButton.Down);
pad.Reset();
Check("reset waits for release", pad.Read(PadButton.Down, 7000) == PadButton.None);

Console.WriteLine(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;
