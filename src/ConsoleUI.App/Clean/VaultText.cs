using System.Globalization;

namespace ConsoleUI.Clean;

// What one item of the Safe Vault is, in words.
public static class VaultText
{
    public const string Files = "Files and folders", Registry = "Registry", System = "Services and system";

    public static string Kind(QuarantineItem i) =>
        i.Type switch
        {
            "service" => "Service",
            "task" => "Scheduled task",
            "firewall" => "Firewall rule",
            "path" => "PATH entry",
            _ => i.Stored.Length > 0 ? (i.IsFolder ? "Folder" : "File")
                : i.Value is not null ? "Registry value" : "Registry key",
        };

    public static string Group(QuarantineItem i) =>
        i.Type.Length > 0 ? System : i.Stored.Length > 0 ? Files : Registry;

    // The short name, and where it was.
    public static (string Name, string Where) Describe(QuarantineItem i)
    {
        if (i.Type == "task") return (LastPart(i.Original), "Task Scheduler: " + i.Original);
        if (i.Type == "path") return (string.Join(";", i.Entries ?? Array.Empty<string>()), i.Original);
        if (i.Value is { } value)
        {
            var name = value.Name.Length == 0 ? "(default)" : value.Name;
            return (i.Type == "firewall" ? name : LastPart(name), i.Original + "   [value: " + name + "]");
        }
        return (LastPart(i.Original), i.Original);
    }

    private static string LastPart(string path)
    {
        var part = path.TrimEnd('\\');
        part = part.Substring(part.LastIndexOf('\\') + 1);
        return part.Length > 0 ? part : path;
    }

    // "2 folders, 6 registry values, 1 service"
    public static string Summary(IReadOnlyCollection<QuarantineItem> items) =>
        string.Join(", ", items.GroupBy(Kind).OrderByDescending(g => g.Count()).Select(g =>
        {
            var one = g.Key == "PATH entry" ? g.Key : g.Key.ToLowerInvariant();
            var many = g.Key == "PATH entry" ? "PATH entries" : g.Key == "Registry key" ? "registry keys" : one + "s";
            return Words.Count(g.Count(), one, many);
        }));

    public static string DaysLeft(DateTime created)
    {
        var days = (int)Math.Ceiling((created.AddDays(Quarantine.Days) - DateTime.Now).TotalDays);
        return days <= 0 ? "Expires today" : Words.Count(days, "day", "days") + " left";
    }

    public static string When(DateTime created) =>
        created.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
}
