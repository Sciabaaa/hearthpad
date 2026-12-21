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
        foreach (var (hive, view) in new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Default)
        })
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
