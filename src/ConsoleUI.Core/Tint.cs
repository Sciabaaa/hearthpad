namespace ConsoleUI.Core;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>This color with some of another one mixed in (0 = none, 1 = only the other).</summary>
    public Rgb Mix(Rgb other, double amount)
    {
        byte One(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return new(One(R, other.R), One(G, other.G), One(B, other.B));
    }
}

public static class Tint
{
    /// <summary>
    /// True when Windows returned a small icon in the middle of a large empty square
    /// (it then draws only a thin border around it).
    /// </summary>
    public static bool IsSmallInside(ReadOnlySpan<byte> bgra, int width, int height)
    {
        const int Border = 4;
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = Border; y < height - Border; y++)
            for (var x = Border; x < width - Border; x++)
            {
                if (bgra[(y * width + x) * 4 + 3] < 32) continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        return right >= 0 && right - left < width * 0.4 && bottom - top < height * 0.4;
    }

    /// <summary>Main color of a picture given as BGRA pixels; null if it is only black, white or grey.</summary>
    public static Rgb? Dominant(ReadOnlySpan<byte> bgra)
    {
        double r = 0, g = 0, b = 0, total = 0;
        var visible = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            if (bgra[i + 3] < 128) continue;
            visible++;
            int max = Math.Max(bgra[i], Math.Max(bgra[i + 1], bgra[i + 2]));
            int min = Math.Min(bgra[i], Math.Min(bgra[i + 1], bgra[i + 2]));
            // Vivid pixels count more; near-greys count nothing.
            double weight = max - min < 40 ? 0 : max - min;
            b += bgra[i] * weight;
            g += bgra[i + 1] * weight;
            r += bgra[i + 2] * weight;
            total += weight;
        }
        // A few colored pixels in a grey picture do not make it colored.
        if (visible == 0 || total / visible < 4) return null;
        return new((byte)(r / total), (byte)(g / total), (byte)(b / total));
    }
}
