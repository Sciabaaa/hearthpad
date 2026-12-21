using System.Text.RegularExpressions;

namespace ConsoleUI.Core;

public sealed record WifiNetwork(string Name, int Signal, bool Saved);

/// <summary>
/// Reads the text printed by "netsh wlan". Windows translates the labels, so only things that stay
/// the same in every language are used: the word SSID, the layout "label : value" and the % sign.
/// </summary>
public static class Netsh
{
    private static IEnumerable<string> Lines(string text) =>
        text.Replace("\r", "").Split('\n');

    /// <summary>"netsh wlan show interfaces": the network this PC is connected to, or null.</summary>
    public static string? ConnectedSsid(string text)
    {
        foreach (var line in Lines(text))
        {
            var colon = line.IndexOf(':');
            if (colon < 0 || line[..colon].Trim() != "SSID") continue;
            var value = line[(colon + 1)..].Trim();
            return value.Length > 0 ? value : null;
        }
        return null;
    }

    /// <summary>"netsh wlan show profiles": names of the networks saved on this PC.</summary>
    public static List<string> Profiles(string text)
    {
        var names = new List<string>();
        foreach (var line in Lines(text))
        {
            // Entries are indented "    label   : name"; the headings start at the margin.
            if (line.Length == 0 || !char.IsWhiteSpace(line[0])) continue;
            var colon = line.IndexOf(':');
            if (colon < 0) continue;
            var value = line[(colon + 1)..].Trim();
            if (value.Length > 0 && !names.Contains(value)) names.Add(value);
        }
        return names;
    }

    /// <summary>"netsh wlan show networks": the networks in range, with their signal in percent.</summary>
    public static List<WifiNetwork> Visible(string text, IReadOnlyCollection<string> saved)
    {
        var result = new List<WifiNetwork>();
        string? name = null;
        var signal = 0;
        var haveSignal = false;
        void Finish()
        {
            if (!string.IsNullOrWhiteSpace(name) && result.All(n => n.Name != name))
                result.Add(new WifiNetwork(name, signal, saved.Contains(name)));
            name = null;
            signal = 0;
            haveSignal = false;
        }

        foreach (var line in Lines(text))
        {
            var heading = Regex.Match(line, @"^\s*SSID\s+\d+\s*:\s*(.*)$");
            if (heading.Success)
            {
                Finish();
                name = heading.Groups[1].Value.Trim();
                continue;
            }
            if (name is null || haveSignal) continue;
            var colon = line.IndexOf(':');
            if (colon < 0) continue;
            var percent = Regex.Match(line[(colon + 1)..].Trim(), @"^(\d{1,3})\s*%$");
            if (percent.Success)
            {
                signal = Math.Clamp(int.Parse(percent.Groups[1].Value), 0, 100);
                haveSignal = true;
            }
        }
        Finish();
        return result;
    }
}
