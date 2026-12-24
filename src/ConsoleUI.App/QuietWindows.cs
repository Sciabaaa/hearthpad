using Microsoft.Win32;

namespace ConsoleUI.Shell;

/// <summary>
/// The windows Windows opens on its own, switched off while console mode is on. Each value goes back to what it was.
/// Security prompts (UAC, SmartScreen, firewall, antivirus) are left alone on purpose.
/// </summary>
internal static class QuietWindows
{
    private const string Current = @"Software\Microsoft\Windows\CurrentVersion";
    private const string Content = Current + @"\ContentDeliveryManager";
    private const string GameBar = @"Software\Microsoft\GameBar";
    private const string Policies = @"SOFTWARE\Policies\Microsoft";
    private const string Update = Policies + @"\Windows\WindowsUpdate";
    private const string Accessibility = @"Control Panel\Accessibility";
    // A key, not a value: while it exists Windows does not ask "make this PC discoverable?" on a new network.
    private const string NetworkPrompt = @"SYSTEM\CurrentControlSet\Control\Network\NewNetworkWindowOff";
    private const string NetworkEntry = "key|NewNetworkWindowOff";

    /// <summary>Machine = for the whole PC (HKLM), otherwise for this account. Quiet is a number or a text.</summary>
    private sealed record Switch(bool Machine, string Path, string Name, object Quiet)
    {
        public RegistryKey Root => Machine ? Registry.LocalMachine : Registry.CurrentUser;
        public string Id => (Machine ? @"HKLM\" : "") + Path + "|" + Name;
    }

    private static Switch User(string path, string name, object quiet) => new(false, path, name, quiet);
    private static Switch Pc(string path, string name, object quiet) => new(true, path, name, quiet);

    private static readonly Switch[] Switches =
    [
        // Setup reminders, tips, apps installed on their own
        User(Current + @"\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0),
        User(Content, "SubscribedContent-310093Enabled", 0),
        User(Content, "SubscribedContent-338389Enabled", 0),
        User(Content, "SoftLandingEnabled", 0),
        User(Content, "SilentInstalledAppsEnabled", 0),
        // Game Bar, AutoPlay, error dialogs, reopening programs
        User(GameBar, "UseNexusForGameBarEnabled", 0),
        User(GameBar, "ShowStartupPanel", 0),
        User(Current + @"\Explorer\AutoplayHandlers", "DisableAutoplay", 1),
        User(@"Software\Microsoft\Windows\Windows Error Reporting", "DontShowUI", 1),
        User(@"Software\Microsoft\Windows NT\CurrentVersion\Winlogon", "RestartApps", 0),
        // Sticky keys and friends, which appear when a key is held or pressed many times in a game
        User(Accessibility + @"\StickyKeys", "Flags", "506"),
        User(Accessibility + @"\ToggleKeys", "Flags", "58"),
        User(Accessibility + @"\Keyboard Response", "Flags", "122"),
        // "This app is preventing shutdown"
        User(@"Control Panel\Desktop", "AutoEndTasks", "1"),
        // Windows Update messages, restart warnings included
        Pc(Update, "SetUpdateNotificationLevel", 1),
        Pc(Update, "UpdateNotificationLevel", 2),
        // Full-screen privacy and welcome pages after an update
        Pc(Policies + @"\Windows\OOBE", "DisablePrivacyExperience", 1),
        Pc(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableFirstLogonAnimation", 0),
        // "You have new apps that can open this file", compatibility assistant, Edge first run
        Pc(Policies + @"\Windows\Explorer", "NoNewAppAlert", 1),
        Pc(Policies + @"\Windows\AppCompat", "DisablePCA", 1),
        Pc(Policies + @"\Edge", "HideFirstRunExperience", 1),
        Pc(Policies + @"\Edge", "DefaultBrowserSettingEnabled", 0)
    ];

    /// <summary>What is there now; null means the value did not exist.</summary>
    public static (Dictionary<string, int?> Numbers, Dictionary<string, string?> Texts) Capture()
    {
        var numbers = new Dictionary<string, int?>();
        var texts = new Dictionary<string, string?>();
        foreach (var s in Switches)
            Try(s.Id, () =>
            {
                using var key = s.Root.OpenSubKey(s.Path);
                var value = key?.GetValue(s.Name);
                // A value of another kind is left alone: it could not be put back as it was.
                if (s.Quiet is int && value is null or int) numbers[s.Id] = value as int?;
                if (s.Quiet is string && value is null or string) texts[s.Id] = value as string;
            });
        Try(NetworkEntry, () =>
        {
            using var key = Registry.LocalMachine.OpenSubKey(NetworkPrompt);
            numbers[NetworkEntry] = key is null ? 0 : 1;
        });
        return (numbers, texts);
    }

    public static void Apply(Dictionary<string, int?> numbers, Dictionary<string, string?> texts)
    {
        foreach (var s in Switches)
        {
            if (!(s.Quiet is int ? numbers.ContainsKey(s.Id) : texts.ContainsKey(s.Id))) continue;
            Try(s.Id, () => Write(s, s.Quiet));
        }
        if (numbers.ContainsKey(NetworkEntry))
            Try(NetworkEntry, () => { using var key = Registry.LocalMachine.CreateSubKey(NetworkPrompt); });
    }

    public static void Restore(Dictionary<string, int?>? numbers, Dictionary<string, string?>? texts)
    {
        foreach (var s in Switches)
        {
            if (s.Quiet is int && numbers is not null && numbers.TryGetValue(s.Id, out var number)) Try(s.Id, () => Write(s, number));
            if (s.Quiet is string && texts is not null && texts.TryGetValue(s.Id, out var text)) Try(s.Id, () => Write(s, text));
        }
        if (numbers is not null && numbers.TryGetValue(NetworkEntry, out var existed) && existed == 0)
            Try(NetworkEntry, () => Registry.LocalMachine.DeleteSubKey(NetworkPrompt, false));
    }

    private static void Write(Switch s, object? value)
    {
        using var key = s.Root.CreateSubKey(s.Path);
        if (value is null) key.DeleteValue(s.Name, false);
        else key.SetValue(s.Name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
    }

    /// <summary>One setting that Windows refuses (a managed PC, for example) must not stop the others.</summary>
    private static void Try(string id, Action action)
    {
        try { action(); }
        catch (Exception e) { Log.Write($"Quiet Windows ({id}): {e.Message}"); }
    }
}
