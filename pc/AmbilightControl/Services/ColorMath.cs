namespace AmbilightControl.Services;

/// <summary>颜色计算辅助。</summary>
public static class ColorMath
{
    /// <summary>HSV 转 RGB，h 取值 0..1。</summary>
    public static (byte R, byte G, byte B) HsvToRgb(double hue, double saturation, double value)
    {
        hue -= Math.Floor(hue);
        saturation = Math.Clamp(saturation, 0.0, 1.0);
        value = Math.Clamp(value, 0.0, 1.0);

        double h = hue * 6.0;
        int sector = (int)Math.Floor(h);
        double fraction = h - sector;
        double p = value * (1.0 - saturation);
        double q = value * (1.0 - saturation * fraction);
        double t = value * (1.0 - saturation * (1.0 - fraction));

        (double r, double g, double b) = (sector % 6) switch
        {
            0 => (value, t, p),
            1 => (q, value, p),
            2 => (p, value, t),
            3 => (p, q, value),
            4 => (t, p, value),
            _ => (value, p, q),
        };

        return (ToByte(r), ToByte(g), ToByte(b));
    }

    /// <summary>应用亮度倍率与伽马，输出 0..255。</summary>
    /// <summary>与应用亮度/伽马后的浮点结果(0..255)，用于输出级时间抖动。</summary>
    public static double ApplyLevelFloat(byte value, double brightness, double gamma)
    {
        double normalized = value / 255.0;
        if (gamma > 0.0 && Math.Abs(gamma - 1.0) > 0.001)
        {
            normalized = Math.Pow(normalized, 1.0 / gamma);
        }

        normalized *= brightness;
        return normalized * 255.0;
    }

    public static byte ApplyLevel(byte value, double brightness, double gamma)
    {
        double normalized = value / 255.0;
        if (gamma > 0.0 && Math.Abs(gamma - 1.0) > 0.001)
        {
            normalized = Math.Pow(normalized, 1.0 / gamma);
        }

        normalized *= brightness;
        return ToByte(normalized);
    }

    public static byte ToByte(double value) => (byte)Math.Clamp((int)Math.Round(value * 255.0), 0, 255);
}
