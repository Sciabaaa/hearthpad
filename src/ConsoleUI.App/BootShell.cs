using System.IO;
using Microsoft.Win32;

namespace ConsoleUI.Shell;

/// <summary>
/// "Instant start": HearthpadStart.exe replaces the desktop at sign-in, for this account only.
/// </summary>
internal static class BootShell
{
    private const string Winlogon = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";
    private const string StarterName = "HearthpadStart.exe";

    private static string StarterPath => Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? "", StarterName);

    public static bool Available => File.Exists(StarterPath);

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Winlogon);
            return (key?.GetValue("Shell") as string)?.Contains(StarterName, StringComparison.OrdinalIgnoreCase) == true;
        }
    }

    public static (bool Ok, string Message) Set(bool on)
    {
        if (on && !Available) return (false, StarterName + " is missing next to Hearthpad.exe.");
        if (!on && !Enabled) return (true, "");
        using var key = Registry.CurrentUser.CreateSubKey(Winlogon);
        if (on) key.SetValue("Shell", "\"" + StarterPath + "\"");
        else key.DeleteValue("Shell", false);
        return (true, "");
    }
}
