using System.IO;
using System.Windows.Media.Imaging;
using ConsoleUI.Core;
using Microsoft.Win32;

namespace ConsoleUI.Shell;

/// <summary>Everything found on this PC, before the user's choices are applied.</summary>
internal sealed record Found(
    List<Game> Games, List<StartApp> Apps, Dictionary<string, BitmapSource> Covers,
    Dictionary<string, BitmapSource> Icons, List<string> Problems);

/// <summary>Finds the installed games and apps. Only reads, never changes anything.</summary>
internal static class Libraries
{
    /// <summary>Runs the scan on its own STA thread, which the Windows Shell requires.</summary>
    public static Task<Found> LoadAsync()
    {
        var done = new TaskCompletionSource<Found>();
        var thread = new Thread(() =>
        {
            try { done.SetResult(Load()); }
            catch (Exception e) { done.SetException(e); }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static Found Load()
    {
        var problems = new List<string>();
        var games = new List<Game>();

        // One source that fails must not hide the others.
        T Try<T>(string source, Func<T> read, T fallback)
        {
            try { return read(); }
            catch (Exception e)
            {
                problems.Add($"{source} could not be read: {e.Message}");
                return fallback;
            }
        }

        var apps = Try("The Start menu", ShellApps.List, []);
        foreach (var scan in new[]
        {
            Try("Steam", () => SteamLibrary.Scan(SteamRoot()), new ScanResult([], [])),
            Try("Epic Games", () => EpicLibrary.Scan(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Epic", "EpicGamesLauncher", "Data", "Manifests")), new ScanResult([], []))
        })
        {
            games.AddRange(scan.Games);
            problems.AddRange(scan.Problems);
        }
        games.AddRange(Try("GOG", Launchers.Gog, []));
        games.AddRange(Try("Ubisoft", Launchers.Ubisoft, []));
        games.AddRange(Try("Xbox", () => Launchers.Xbox(apps), []));
        // Rockstar titles bought on Steam or Epic are listed by those stores already.
        games.AddRange(Try("Rockstar", Launchers.RockstarGames, [])
            .Where(g => !g.WorkingDirectory!.Contains(@"\steamapps\", StringComparison.OrdinalIgnoreCase)
                && !g.WorkingDirectory!.Contains(@"\Epic Games\", StringComparison.OrdinalIgnoreCase)));
        games.AddRange(Try("Installed programs", () => Catalog.FromInstalled(Launchers.InstalledPrograms(), apps).ToList(), []));

        var covers = new Dictionary<string, BitmapSource>();
        foreach (var game in games)
        {
            if (game.CoverPath is not null && LoadCover(game.CoverPath) is { } cover) covers[game.CoverPath] = cover;
        }

        // Icons by app id, plus by launch link for games that have no Start menu entry.
        var icons = new Dictionary<string, BitmapSource>();
        foreach (var app in apps)
            if (Icons.ForPath(Catalog.AppsPrefix + app.Id) is { } icon) icons[app.Id] = icon;
        foreach (var game in games.Where(g => g.Store == "GOG"))
            if (Icons.ForPath(game.LaunchUri) is { } icon) icons[game.LaunchUri] = icon;
        foreach (var game in games.Where(g => g.IconPath is not null))
            if (Icons.ForPath(game.IconPath!) is { } icon) icons[game.LaunchUri] = icon;

        return new(games, apps, covers, icons, problems);
    }

    private static string SteamRoot()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if (key?.GetValue("SteamPath") is string path && path.Length > 0) return Path.GetFullPath(path);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
    }

    private static BitmapSource? LoadCover(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 400;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null; // Damaged picture: the tile shows the game's name instead.
        }
    }
}
