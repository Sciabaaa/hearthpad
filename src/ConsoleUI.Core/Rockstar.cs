using System.Text.RegularExpressions;

namespace ConsoleUI.Core;

/// <summary>Rockstar Games Launcher titles, as they appear in Windows "Installed apps".</summary>
public static class Rockstar
{
    /// <summary>
    /// The title id (for example "rdr2") in a game's uninstall command, or null. The command's program sits in the
    /// game's own folder, not in the launcher's. The launcher registers itself the same way and is not a game.
    /// </summary>
    public static string? TitleId(string uninstallCommand)
    {
        var match = Regex.Match(uninstallCommand, @"\.exe""?\s.*?-uninstall=(?<id>[A-Za-z0-9_]+)", RegexOptions.IgnoreCase);
        var id = match.Groups["id"].Value;
        return match.Success && !id.Equals("launcher", StringComparison.OrdinalIgnoreCase) ? id : null;
    }
}
