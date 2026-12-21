using System.Text.RegularExpressions;

namespace ConsoleUI.Core;

/// <summary>Guesses the category of an app from its name and id. The user can override it.</summary>
public static class Categories
{
    public const string Other = "Tools";

    // The first matching rule wins, so the more specific ones come first.
    private static readonly (string Category, string[] Words)[] Rules =
    [
        ("Launchers", ["steam", "epic games launcher", "gog galaxy", "ubisoft connect", "ea app", "battle.net", "rockstar games launcher", "riot client", "amazon games", "xbox", "playnite", "itch", "ea", "launcher", "geforce", "nvidia app", "amd software"]),
        ("Tools", ["visual studio", "visual studio code", "git", "github", "powershell", "terminal", "python", "node.js", "docker", "android studio", "intellij", "pycharm", "rider", "windows sdk", "windows kits", "developer command prompt", "native tools command prompt", "inno setup", "unity", "unreal", "godot"]),
        ("Creative", ["adobe photoshop", "photoshop", "illustrator", "premiere", "after effects", "lightroom", "indesign", "audition", "animate", "dreamweaver", "media encoder", "creative cloud", "adobe express", "gimp", "krita", "inkscape", "blender", "davinci", "clipchamp", "audacity", "paint", "canva", "figma", "affinity", "fl studio", "ableton", "reaper", "capcut"]),
        ("Internet", ["discord", "telegram", "whatsapp", "teams", "zoom", "skype", "slack", "signal", "messenger", "outlook", "thunderbird", "mail", "posta", "phone link", "collegamento al telefono", "teamspeak"]),
        ("Internet", ["firefox", "chrome", "microsoft edge", "opera", "brave", "vivaldi", "tor browser", "qbittorrent", "nextdns", "vpn", "filezilla", "dropbox", "google drive", "onedrive", "nordvpn", "protonvpn", "proton vpn"]),
        ("Media", ["vlc", "spotify", "media player", "lettore multimediale", "netflix", "prime video", "disney", "twitch", "obs studio", "plex", "kodi", "itunes", "apple music", "youtube", "photos", "foto", "camera", "fotocamera", "sound recorder", "registratore", "films", "film", "foobar2000", "winamp"]),
        ("Tools", ["word", "excel", "powerpoint", "onenote", "access", "publisher", "office", "libreoffice", "openoffice", "acrobat", "adobe reader", "pdf", "notion", "obsidian", "notepad", "blocco note", "notepad++", "calculator", "calcolatrice", "calendar", "calendario", "sticky notes", "memo", "to do", "note"]),
        ("Tools", ["game bar", "rtss", "rivatuner", "msi afterburner", "atlas", "settings", "impostazioni", "control panel", "pannello di controllo", "file explorer", "esplora file", "task manager", "gestione attività", "registry editor", "command prompt", "prompt dei comandi", "windows", "microsoft store", "security", "sicurezza", "defender", "7-zip", "winrar", "ccleaner", "cleanwin", "msi", "asus", "corsair", "logitech", "razer", "realtek", "intel", "cpu-z", "gpu-z", "hwinfo", "crystaldisk", "rufus", "powertoys", "snipping tool", "strumento di cattura", "clock", "orologio", "terminale"]),
    ];

    public static IReadOnlyList<string> All { get; } = ["Internet", "Media", "Creative", "Launchers", "Tools"];

    // Names used by earlier versions, so that choices already saved are still honoured.
    public static string Current(string category) => category switch
    {
        "Communication" => "Internet",
        "Creativity" => "Creative",
        "Game launchers" => "Launchers",
        "Productivity" or "Development" or "System & tools" or "Work" or "Utilities" or "Other" => "Tools",
        _ => category
    };

    // Windows tools, installer leftovers and help links: not apps to open from a sofa.
    private static readonly string[] Technical =
    [
        // Windows tools (English and Italian names)
        "administrative tools", "strumenti di amministrazione", "windows tools", "strumenti di windows", "odbc", "iscsi",
        "recovery", "ripristino", "disk cleanup", "pulizia disco", "defragment", "deframmenta", "event viewer", "visualizzatore eventi",
        "services", "servizi", "component services", "computer management", "gestione computer", "performance monitor", "monitor prestazioni",
        "resource monitor", "monitoraggio risorse", "system information", "informazioni di sistema", "system configuration",
        "configurazione di sistema", "memory diagnostic", "diagnostica memoria", "print management", "gestione stampa", "firewall",
        "registry editor", "editor del registro", "task scheduler", "utilità di pianificazione", "character map", "mappa caratteri",
        "steps recorder", "registrazione azioni", "quick assist", "assistenza rapida", "remote desktop", "desktop remoto",
        "fax", "xps", "math input", "narrator", "assistente vocale", "magnifier", "lente di ingrandimento", "on-screen keyboard",
        "tastiera su schermo", "voice access", "accesso vocale", "live captions", "sottotitoli in tempo reale", "speech recognition",
        "riconoscimento vocale", "command prompt", "prompt dei comandi", "powershell", "run", "esegui", "security policy",
        "criteri di sicurezza", "get help", "ottenere assistenza", "get started", "introduzione", "tips", "suggerimenti",
        "feedback", "hub di feedback", "dev home",
        // Leftovers of installers and programmers' tools
        "developer", "native tools", "sdk", "windows kits", "git bash", "git cmd", "git gui", "node.js", "idle", "pip",
        "documentation", "documentazione", "help", "guide", "guida", "manual", "manuale", "website", "web site", "sito web",
        "support", "supporto", "license", "licenza", "safe mode", "modalità provvisoria", "reset", "repair", "ripara",
        "diagnostics", "diagnostica", "updater", "update", "aggiornamento", "redistributable", "example scripts", "compiler", "click to do", "app recovery", "windows backup", "windows sandbox", "legacy", "private browsing", "error reporter", "crash reporter", "runtime", "module docs", "manuals"
    ];

    public static bool IsTechnical(string name) => Technical.Any(w => Matches(name, w, wholeEnd: true));

    public static string Guess(string name, string id)
    {
        foreach (var (category, words) in Rules)
            if (words.Any(w => Matches(name, w, wholeEnd: false))) return category;

        // Windows' own tools often have translated names: look at where they live.
        if (id.StartsWith("Microsoft.Windows", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("windows.", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}", StringComparison.OrdinalIgnoreCase)) // System32
            return "Tools";
        return Other;
    }

    // wholeEnd: false also accepts a number right after the word ("Photoshop2026").
    private static bool Matches(string text, string word, bool wholeEnd) =>
        Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{Nd}}]){Regex.Escape(word)}(?!{(wholeEnd ? @"[\p{L}\p{Nd}]" : @"\p{L}")})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
