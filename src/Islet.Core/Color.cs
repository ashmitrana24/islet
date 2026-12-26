using System.Globalization;

namespace Islet.Core;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static bool TryParse(string? text, out Rgb color)
    {
        color = default;
        var s = text?.Trim().TrimStart('#') ?? "";
        if (s.Length == 3) s = string.Concat(s.Select(c => new string(c, 2)));
        if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        color = new((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    public double Luminance
    {
        get
        {
            static double L(byte c) { var x = c / 255d; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * L(R) + 0.7152 * L(G) + 0.0722 * L(B);
        }
    }

    public (double H, double S, double L) ToHsl()
    {
        double r = R / 255d, g = G / 255d, b = B / 255d;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        if (d < 1e-9) return (0, 0, l);
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60, s, l);
    }

    public static Rgb FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = ((int)(h / 60) % 6) switch
        {
            0 => (c, x, 0d), 1 => (x, c, 0d), 2 => (0d, c, x),
            3 => (0d, x, c), 4 => (x, 0d, c), _ => (c, 0d, x),
        };
        static byte B(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
        return new(B(r + m), B(g + m), B(b + m));
    }
}

public static class Palette
{
    public static readonly Rgb Neutral = new(0xE5, 0xE5, 0xEA);

    /// <summary>
    /// Finds the colour that characterises a cover: the most common vivid hue, lifted until it reads on
    /// black. Greyscale covers come back as a soft white.
    /// </summary>
    public static Rgb Accent(ReadOnlySpan<byte> bgra)
    {
        const int Bins = 24;
        Span<double> weight = stackalloc double[Bins], hx = stackalloc double[Bins], hy = stackalloc double[Bins], sat = stackalloc double[Bins], lig = stackalloc double[Bins];
        int pixels = bgra.Length / 4;
        if (pixels == 0) return Neutral;

        for (int i = 0; i < pixels; i++)
        {
            var p = bgra.Slice(i * 4, 4);
            if (p[3] < 128) continue;
            var (h, s, l) = new Rgb(p[2], p[1], p[0]).ToHsl();
            if (l is < 0.12 or > 0.95 || s < 0.18) continue;
            double w = s * (1 - Math.Abs(l - 0.55));
            int bin = (int)(h / 360 * Bins) % Bins;
            weight[bin] += w;
            hx[bin] += Math.Cos(h * Math.PI / 180) * w;
            hy[bin] += Math.Sin(h * Math.PI / 180) * w;
            sat[bin] += s * w;
            lig[bin] += l * w;
        }

        int best = 0;
        double bestScore = 0;
        for (int i = 0; i < Bins; i++)
        {
            double score = weight[i] + 0.5 * (weight[(i + 1) % Bins] + weight[(i + Bins - 1) % Bins]);
            if (weight[i] > 0 && score > bestScore) (best, bestScore) = (i, score);
        }
        if (bestScore < pixels * 0.01) return Neutral;

        double hue = (Math.Atan2(hy[best], hx[best]) * 180 / Math.PI + 360) % 360;
        return Readable(Rgb.FromHsl(hue, Math.Clamp(sat[best] / weight[best], 0.45, 0.9), Math.Clamp(lig[best] / weight[best], 0.55, 0.75)));
    }

    /// <summary>Lightens a colour until it has at least 4.5:1 contrast on black.</summary>
    public static Rgb Readable(Rgb color)
    {
        var (h, s, l) = color.ToHsl();
        while (color.Luminance < 0.175 && l < 0.95) color = Rgb.FromHsl(h, s, l += 0.02);
        return color;
    }
}
