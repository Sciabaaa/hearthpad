using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ConsoleUI.Clean;

// The few choices the Clean Uninstall section remembers. Kept in Hearthpad's own folder:
// CleanWin's settings file is never read or written from here.
public sealed class AppSettings
{
    public static readonly int[] VaultChoices = { 7, 14, 30, 90 };

    public bool ExpertMode { get; set; }
    public int VaultDays { get; set; } = 30;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hearthpad", "clean-settings.json");

    public static AppSettings Current { get; } = Load();

    private static AppSettings Load()
    {
        try
        {
            var read = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
            if (read is not null)
            {
                if (!VaultChoices.Contains(read.VaultDays)) read.VaultDays = 30;
                return read;
            }
        }
        catch
        {
            // No file yet, or unreadable: the defaults apply.
        }
        // First start: take the number of days from CleanWin's settings (only read, never written),
        // so that both apps agree on how long the shared Safe Vault keeps things.
        var fresh = new AppSettings();
        try
        {
            var other = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CleanUninstaller", "settings.json");
            if (File.Exists(other) && JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(other)) is { } theirs
                && VaultChoices.Contains(theirs.VaultDays))
                fresh.VaultDays = theirs.VaultDays;
        }
        catch
        {
            // Not there or unreadable: 30 days.
        }
        return fresh;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch
        {
            // The choice still applies until the app is closed.
        }
    }
}
