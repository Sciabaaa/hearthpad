using System.IO;
using System.Security;
using System.Xml;
using System.Xml.Linq;
using ConsoleUI.Core;
using Microsoft.Win32;

namespace ConsoleUI.Shell;

/// <summary>Game launchers found through the registry and folders. Only reads.</summary>
internal static class Launchers
{
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static List<Game> Gog()
    {
        var games = new List<Game>();
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var root = machine.OpenSubKey(@"SOFTWARE\GOG.com\Games");
        foreach (var id in root?.GetSubKeyNames() ?? [])
        {
            using var key = root!.OpenSubKey(id);
            var name = key?.GetValue("gameName") as string;
            var exe = key?.GetValue("exe") as string;
            var addOn = !string.IsNullOrEmpty(key?.GetValue("dependsOn") as string);
            if (addOn || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) continue;
            var folder = key!.GetValue("workingDir") as string;
            games.Add(new Game(name, "GOG", exe, null, Directory.Exists(folder) ? folder : Path.GetDirectoryName(exe)));
        }
        return games;
    }

    public static List<Game> Ubisoft()
    {
        var games = new List<Game>();
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var root = machine.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher\Installs");
        foreach (var id in root?.GetSubKeyNames() ?? [])
        {
            using var key = root!.OpenSubKey(id);
            if (!uint.TryParse(id, out _) || key?.GetValue("InstallDir") is not string folder || !Directory.Exists(folder)) continue;
            using var entry = machine.OpenSubKey($@"{Uninstall}\Uplay Install {id}");
            var name = entry?.GetValue("DisplayName") as string
                ?? Path.GetFileName(folder.TrimEnd('/', '\\'));
            if (!string.IsNullOrWhiteSpace(name))
                games.Add(new Game(name, "Ubisoft", $"uplay://launch/{id}/0", null));
        }
        return games;
    }

    /// <summary>
    /// Rockstar games. Their launcher adds no Start menu entry, so they are read from "Installed apps". Each one gets
    /// a shortcut of our own, because starting it needs arguments and explorer.exe (normal rights) takes only a file.
    /// </summary>
    public static List<Game> RockstarGames()
    {
        var games = new List<Game>();
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var client = machine.OpenSubKey(@"SOFTWARE\Rockstar Games\Launcher");
        using var entry = machine.OpenSubKey($@"{Uninstall}\Rockstar Games Launcher");
        var home = (client?.GetValue("InstallFolder") ?? entry?.GetValue("InstallLocation")) as string;
        if (home is null) return games;
        var launcher = Path.Combine(home.Trim('"', ' '), "Launcher.exe");
        if (!File.Exists(launcher)) return games;

        foreach (var (hive, view) in UninstallPlaces)
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(Uninstall);
            foreach (var id in root?.GetSubKeyNames() ?? [])
            {
                try
                {
                    using var key = root!.OpenSubKey(id);
                    if (key?.GetValue("UninstallString") is not string command || Rockstar.TitleId(command) is not { } title
                        || (key.GetValue("Publisher") as string)?.Contains("Rockstar", StringComparison.OrdinalIgnoreCase) != true) continue;
                    var name = key.GetValue("DisplayName") as string;
                    var folder = (key.GetValue("InstallLocation") as string)?.Trim('"', ' ').TrimEnd('\\');
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;
                    var icon = (key.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim('"', ' ');
                    var shortcut = Shortcut(title, launcher, $"-launchTitleInFolder \"{folder}\"");
                    var (cover, hero) = RockstarArt.For(title);
                    games.Add(new Game(name, "Rockstar", shortcut, cover, folder, hero, File.Exists(icon) ? icon : launcher));
                }
                catch (Exception e) when (e is IOException or SecurityException or UnauthorizedAccessException) { }
            }
        }
        return games;
    }

    private static string Shortcut(string name, string target, string arguments)
    {
        var folder = Path.Combine(Log.Folder, "Rockstar");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".lnk");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = target;
        link.Arguments = arguments;
        link.WorkingDirectory = Path.GetDirectoryName(target);
        link.Save();
        return path;
    }

    private static readonly (RegistryHive, RegistryView)[] UninstallPlaces =
    [
        (RegistryHive.LocalMachine, RegistryView.Registry64),
        (RegistryHive.LocalMachine, RegistryView.Registry32),
        (RegistryHive.CurrentUser, RegistryView.Default)
    ];

    /// <summary>Xbox app games in the default "XboxGames" folder of each drive.</summary>
    public static List<Game> Xbox(IReadOnlyList<StartApp> apps)
    {
        var games = new List<Game>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                var root = Path.Combine(drive.RootDirectory.FullName, "XboxGames");
                if (!Directory.Exists(root)) continue;
                foreach (var folder in Directory.EnumerateDirectories(root))
                {
                    var config = Path.Combine(folder, "Content", "MicrosoftGame.config");
                    if (!File.Exists(config)) continue;
                    try
                    {
                        var identity = XDocument.Load(config).Root?.Element("Identity")?.Attribute("Name")?.Value;
                        if (string.IsNullOrEmpty(identity)) continue;
                        var app = apps.FirstOrDefault(a => a.Id.StartsWith(identity + "_", StringComparison.OrdinalIgnoreCase));
                        if (app is not null) games.Add(new Game(app.Name, "Xbox", Catalog.AppsPrefix + app.Id, null));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException) { }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return games;
    }

    public static List<Installed> InstalledPrograms()
    {
        var programs = new List<Installed>();
        foreach (var (hive, view) in UninstallPlaces)
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(Uninstall);
            foreach (var id in root?.GetSubKeyNames() ?? [])
            {
                try
                {
                    using var key = root!.OpenSubKey(id);
                    if (key?.GetValue("DisplayName") is string name && key.GetValue("Publisher") is string publisher)
                        programs.Add(new Installed(name, publisher));
                }
                catch (Exception e) when (e is IOException or SecurityException or UnauthorizedAccessException) { }
            }
        }
        return programs;
    }
}
