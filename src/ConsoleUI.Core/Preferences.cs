using System.Text.Json;

namespace ConsoleUI.Core;

/// <summary>The user's own choices, kept in one small file owned by ConsoleUI.</summary>
public sealed class Preferences
{
    /// <summary>Keys the user moved to the Games tab.</summary>
    public HashSet<string> Games { get; set; } = [];
    /// <summary>Keys of detected games the user moved to the Apps tab.</summary>
    public HashSet<string> NotGames { get; set; } = [];
    public HashSet<string> Favorites { get; set; } = [];
    /// <summary>Apps the user removed from the categories.</summary>
    public HashSet<string> Hidden { get; set; } = [];
    /// <summary>Technical entries the user wants to see in the categories.</summary>
    public HashSet<string> Shown { get; set; } = [];
    /// <summary>What was opened from ConsoleUI, latest first.</summary>
    public List<string> Recent { get; set; } = [];
    /// <summary>When each recent item was opened (UTC). Older files do not have it: then no time is shown.</summary>
    public Dictionary<string, DateTime> RecentTimes { get; set; } = [];
    /// <summary>Category chosen by the user, by key.</summary>
    public Dictionary<string, string> Categories { get; set; } = [];

    public void SetGame(string key, bool detected, bool game)
    {
        Games.Remove(key);
        NotGames.Remove(key);
        if (game && !detected) Games.Add(key);
        if (!game && detected) NotGames.Add(key);
    }

    public void AddRecent(string key, DateTime? whenUtc = null)
    {
        Recent.Remove(key);
        Recent.Insert(0, key);
        if (Recent.Count > 20) Recent.RemoveRange(20, Recent.Count - 20);
        RecentTimes[key] = whenUtc ?? DateTime.UtcNow;
        foreach (var old in RecentTimes.Keys.Where(k => !Recent.Contains(k)).ToList()) RecentTimes.Remove(old);
    }

    public void RemoveRecent(string key)
    {
        Recent.Remove(key);
        RecentTimes.Remove(key);
    }

    public void SetHidden(string key, bool hidden)
    {
        Hidden.Remove(key);
        Shown.Remove(key);
        (hidden ? Hidden : Shown).Add(key);
        if (hidden) Favorites.Remove(key);
    }

    public static (Preferences Value, string? Problem) Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return (new(), null);
            var value = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file)) ?? new();
            value.Games ??= [];
            value.NotGames ??= [];
            value.Categories ??= [];
            value.Favorites ??= [];
            value.Hidden ??= [];
            value.Shown ??= [];
            value.Recent ??= [];
            value.RecentTimes ??= [];
            return (value, null);
        }
        catch (JsonException)
        {
            // Keep the damaged file aside so that saving does not destroy it.
            try { File.Copy(file, file + ".damaged", true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return (new(), "Your saved choices were damaged and could not be read. A copy was kept.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (new(), "Your saved choices could not be read. Rescan to try again.");
        }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, file, true);
    }
}
