using System;
using System.Windows.Media;

namespace ConsoleUI.Clean;

// "1 item", "2 items".
internal static class Words
{
    public static string Count(int n, string one, string many) => n + " " + (n == 1 ? one : many);
}

// Colors shared by the code, chosen to be readable on the white cards.
internal static class Palette
{
    public const string Green = "#1E6B2A", GreenSoft = "#E3F4E1";
    public const string Orange = "#8A5300", OrangeSoft = "#FFF1D6"; // same as the status labels
    public const string Yellow = "#E0B000"; // risk dots only: easier to tell from red than the orange
    public const string Red = "#A4262C", RedSoft = "#FDE7E7";
    public const string Blue = "#0A5A9C", BlueSoft = "#E1F0FB";

    private static readonly string[] Badges =
    {
        "#0078D4", "#8764B8", "#038387", "#CA5010", "#C239B3", "#498205", "#4F6BED", "#B4009E",
    };

    // Same program name always gets the same badge color.
    public static string BadgeFor(string name)
    {
        var sum = 0;
        foreach (var c in name) sum += c;
        return Badges[sum % Badges.Length];
    }

    public static SolidColorBrush Brush(string hex) =>
        (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
}
