namespace ConsoleUI.Core;

/// <summary>
/// Icons that Windows only has in a small size come back enlarged and soft. This finds them
/// and makes them crisper. Works on the BGRA bytes of a square picture (premultiplied when it has alpha).
/// </summary>
public static class IconSharpen
{
    private static readonly int[] Ladder = [32, 48, 64, 96];

    // Mean error (0..1) when a picture is shrunk to 128 pixels and enlarged again.
    // Below this the picture holds no fine detail: it is an enlarged small one.
    private const double SoftBelow = 0.006;
    // A size counts as the real one when shrinking to it loses less than this.
    private const double Close = 0.0075;

    private enum Kernel { Box, Linear, Cubic }

    /// <summary>The better version of an icon, or null when it is sharp enough already.</summary>
    public static (byte[] Pixels, int Size)? Improve(ReadOnlySpan<byte> bgra, int size, bool hasAlpha)
    {
        if (size < 128)
        {
            // A real small icon (48 pixels): enlarge it four times with a smooth curve, then bring the edges back.
            var target = size * 4;
            var big = Enlarge(bgra, size, target, hasAlpha);
            return (Sharpen(big, target, 1.4, 0.6, hasAlpha), target);
        }
        var native = NativeSize(bgra, size, hasAlpha);
        if (native >= 128) return null;
        var sigma = Math.Clamp(0.35 * size / native, 0.8, 2.2);
        return (Sharpen(bgra, size, sigma, 0.9, hasAlpha), size);
    }

    /// <summary>The size an icon was probably drawn in; its own size when it looks genuinely sharp.</summary>
    public static int NativeSize(ReadOnlySpan<byte> bgra, int size, bool hasAlpha)
    {
        if (size < 160 || bgra.Length < size * size * 4) return size;
        var data = ToFloat(bgra);
        if (LostDetail(data, size, 128, hasAlpha) >= SoftBelow) return size;
        foreach (var n in Ladder)
            if (LostDetail(data, size, n, hasAlpha) < Close) return n;
        return 128;
    }

    /// <summary>Enlarges a square picture with a smooth (Catmull-Rom) curve.</summary>
    public static byte[] Enlarge(ReadOnlySpan<byte> bgra, int size, int target, bool hasAlpha) =>
        ToBytes(Resize(ToFloat(bgra), size, target, Kernel.Cubic), hasAlpha);

    /// <summary>Unsharp mask: adds back the difference between the picture and a blurred copy of it.</summary>
    public static byte[] Sharpen(ReadOnlySpan<byte> bgra, int size, double sigma, double amount, bool hasAlpha)
    {
        var data = ToFloat(bgra);
        var blurred = Blur(data, size, sigma);
        for (var i = 0; i < data.Length; i++)
            data[i] += (float)(amount * (data[i] - blurred[i]));
        var result = ToBytes(data, hasAlpha);
        if (!hasAlpha)
            for (var i = 3; i < result.Length; i += 4) result[i] = bgra[i];
        return result;
    }

    // ---------- Measuring ----------

    private static double LostDetail(float[] data, int size, int n, bool hasAlpha)
    {
        var back = Resize(Resize(data, size, n, Kernel.Box), n, size, Kernel.Linear);
        var channels = hasAlpha ? 4 : 3;
        double sum = 0;
        long count = 0;
        for (var p = 0; p < size * size; p++)
        {
            var i = p * 4;
            if (hasAlpha && data[i + 3] <= 0) continue;
            for (var c = 0; c < channels; c++) sum += Math.Abs(data[i + c] - back[i + c]);
            count += channels;
        }
        return count == 0 ? 0 : sum / count / 255;
    }

    // ---------- Pixels ----------

    private static float[] ToFloat(ReadOnlySpan<byte> bytes)
    {
        var data = new float[bytes.Length];
        for (var i = 0; i < data.Length; i++) data[i] = bytes[i];
        return data;
    }

    private static byte[] ToBytes(float[] data, bool hasAlpha)
    {
        var result = new byte[data.Length];
        for (var i = 0; i + 3 < data.Length; i += 4)
        {
            var alpha = Math.Clamp(data[i + 3], 0f, 255f);
            // Premultiplied colors can never be brighter than their alpha.
            var top = hasAlpha ? alpha : 255f;
            result[i] = (byte)Math.Round(Math.Clamp(data[i], 0f, top));
            result[i + 1] = (byte)Math.Round(Math.Clamp(data[i + 1], 0f, top));
            result[i + 2] = (byte)Math.Round(Math.Clamp(data[i + 2], 0f, top));
            result[i + 3] = (byte)Math.Round(alpha);
        }
        return result;
    }

    private static float[] Blur(float[] data, int size, double sigma)
    {
        var radius = Math.Max(1, (int)Math.Ceiling(sigma * 3));
        var kernel = new float[radius * 2 + 1];
        float total = 0;
        for (var k = -radius; k <= radius; k++) total += kernel[k + radius] = (float)Math.Exp(-(k * k) / (2 * sigma * sigma));
        for (var k = 0; k < kernel.Length; k++) kernel[k] /= total;

        var across = new float[data.Length];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                for (var c = 0; c < 4; c++)
                {
                    float sum = 0;
                    for (var k = -radius; k <= radius; k++)
                        sum += data[(y * size + Math.Clamp(x + k, 0, size - 1)) * 4 + c] * kernel[k + radius];
                    across[(y * size + x) * 4 + c] = sum;
                }
        var result = new float[data.Length];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                for (var c = 0; c < 4; c++)
                {
                    float sum = 0;
                    for (var k = -radius; k <= radius; k++)
                        sum += across[(Math.Clamp(y + k, 0, size - 1) * size + x) * 4 + c] * kernel[k + radius];
                    result[(y * size + x) * 4 + c] = sum;
                }
        return result;
    }

    // ---------- Resizing (square pictures, four channels) ----------

    private static (int[] Index, float[] Weight)[] Weights(int inSize, int outSize, Kernel kernel)
    {
        var result = new (int[], float[])[outSize];
        var scale = (double)inSize / outSize;
        for (var i = 0; i < outSize; i++)
        {
            if (kernel == Kernel.Box)
            {
                // Average of the source pixels under this output pixel.
                double low = i * scale, high = (i + 1) * scale;
                var first = (int)Math.Floor(low);
                var last = Math.Min(inSize - 1, (int)Math.Ceiling(high) - 1);
                var index = new int[last - first + 1];
                var weight = new float[index.Length];
                for (var j = first; j <= last; j++)
                {
                    index[j - first] = j;
                    weight[j - first] = (float)((Math.Min(j + 1, high) - Math.Max(j, low)) / scale);
                }
                result[i] = (index, weight);
                continue;
            }
            var center = (i + 0.5) * scale - 0.5;
            var floor = (int)Math.Floor(center);
            var t = center - floor;
            if (kernel == Kernel.Linear)
            {
                result[i] = (new[] { Math.Clamp(floor, 0, inSize - 1), Math.Clamp(floor + 1, 0, inSize - 1) },
                    new[] { (float)(1 - t), (float)t });
            }
            else
            {
                var t2 = t * t;
                var t3 = t2 * t;
                result[i] = (
                    new[] { Math.Clamp(floor - 1, 0, inSize - 1), Math.Clamp(floor, 0, inSize - 1), Math.Clamp(floor + 1, 0, inSize - 1), Math.Clamp(floor + 2, 0, inSize - 1) },
                    new[]
                    {
                        (float)(-0.5 * t3 + t2 - 0.5 * t),
                        (float)(1.5 * t3 - 2.5 * t2 + 1),
                        (float)(-1.5 * t3 + 2 * t2 + 0.5 * t),
                        (float)(0.5 * t3 - 0.5 * t2)
                    });
            }
        }
        return result;
    }

    private static float[] Resize(float[] source, int inSize, int outSize, Kernel kernel)
    {
        var weights = Weights(inSize, outSize, kernel);
        var across = new float[outSize * inSize * 4];
        for (var y = 0; y < inSize; y++)
            for (var x = 0; x < outSize; x++)
            {
                var (index, weight) = weights[x];
                for (var c = 0; c < 4; c++)
                {
                    float sum = 0;
                    for (var k = 0; k < index.Length; k++) sum += source[(y * inSize + index[k]) * 4 + c] * weight[k];
                    across[(y * outSize + x) * 4 + c] = sum;
                }
            }
        var result = new float[outSize * outSize * 4];
        for (var y = 0; y < outSize; y++)
        {
            var (index, weight) = weights[y];
            for (var x = 0; x < outSize; x++)
                for (var c = 0; c < 4; c++)
                {
                    float sum = 0;
                    for (var k = 0; k < index.Length; k++) sum += across[(index[k] * outSize + x) * 4 + c] * weight[k];
                    result[(y * outSize + x) * 4 + c] = sum;
                }
        }
        return result;
    }
}
