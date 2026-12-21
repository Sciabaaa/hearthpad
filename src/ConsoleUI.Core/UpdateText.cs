using System.Globalization;

namespace ConsoleUI.Core;

/// <summary>Short texts for the Updates tab: sizes, dates and ages.</summary>
public static class UpdateText
{
    /// <summary>"85 MB", "1.4 GB"; empty when the size is not known.</summary>
    public static string Size(double bytes)
    {
        if (bytes <= 0) return "";
        var culture = CultureInfo.InvariantCulture;
        if (bytes >= 1024.0 * 1024 * 1024) return (bytes / (1024.0 * 1024 * 1024)).ToString("0.#", culture) + " GB";
        if (bytes >= 1024.0 * 1024) return (bytes / (1024.0 * 1024)).ToString("0", culture) + " MB";
        return Math.Max(1, bytes / 1024).ToString("0", culture) + " KB";
    }

    /// <summary>"Dec 15, 2026".</summary>
    public static string Day(DateTime date) => date.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

    /// <summary>"3 years old", "8 months old", "New"; empty for dates in the future or unknown.</summary>
    public static string Age(DateTime? date, DateTime now)
    {
        if (date is not { } d || d > now) return "";
        var months = (now.Year - d.Year) * 12 + now.Month - d.Month;
        if (months < 2) return "New";
        if (months < 24) return months + " months old";
        return months / 12 + " years old";
    }

    /// <summary>Text from Windows on one line, without control characters.</summary>
    public static string OneLine(string? text, int max = 160)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var clean = string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return clean.Length <= max ? clean : clean[..(max - 1)].TrimEnd() + "…";
    }
}
