using AmbilightControl.Models;

namespace AmbilightControl.Services;

/// <summary>
/// 总电平映射：左右两条竖条（左自下而上、右自上而下）+ 上下沿从中间向两边扩散；
/// 颜色按电平高低 青(0.5) → 紫(0.75) → 红(1.0)。
/// </summary>
public static class LevelColorMapper
{
    public static void Render(double level, ColorFrame frame)
    {
        Array.Clear(frame.ChannelA, 0, frame.ChannelA.Length);
        Array.Clear(frame.ChannelB, 0, frame.ChannelB.Length);

        level = Math.Clamp(level, 0.0, 1.0);
        if (level <= 0.0)
        {
            return;
        }

        // 左右竖条（保留）
        int lit = (int)Math.Round(level * LedLayout.LeftCount);
        for (int i = 0; i < lit; i++)
        {
            double p = LedLayout.LeftCount > 1 ? (double)i / (LedLayout.LeftCount - 1) : 1.0;
            double hue = 0.5 + (0.5 * p);
            var (r, g, b) = ColorMath.HsvToRgb(hue, 1.0, 1.0);

            // 左侧 CH_A 左沿 (111..187)：0 号在底部，往上点
            Write(frame.ChannelA, LedLayout.LeftStartA + (LedLayout.LeftCount - 1 - i), r, g, b);

            // 右侧 CH_B 右沿 (0..76)：0 号在顶部，往下点
            Write(frame.ChannelB, LedLayout.RightStartB + i, r, g, b);
        }

        // 上下沿：从中间向两边扩散
        FillCenterOut(frame.ChannelA, LedLayout.TopStartA, LedLayout.TopCount, level);
        FillCenterOut(frame.ChannelB, LedLayout.BottomStartB, LedLayout.BottomCount, level);
    }

    private static void FillCenterOut(byte[] channel, int start, int count, double level)
    {
        if (count <= 0)
        {
            return;
        }

        double center = (count - 1) / 2.0;
        double half = Math.Max(1.0, center);
        for (int i = 0; i < count; i++)
        {
            double d = Math.Abs(i - center) / half;
            if (d > level)
            {
                continue;
            }

            double hue = 0.5 + (0.5 * d);
            var (r, g, b) = ColorMath.HsvToRgb(hue, 1.0, 1.0);
            Write(channel, start + i, r, g, b);
        }
    }

    /// <summary>安静时的低亮度呼吸灯：整条带同色，亮度线性呼吸 + 色相缓慢轮换。</summary>
    public static void RenderBreath(ColorFrame frame, double seconds, double gamma, double periodSeconds, double peak)
    {
        // 三角波: 一个来回 = periodSeconds, 亮度线性上升/下降
        double period = Math.Max(0.5, periodSeconds);
        double t = (seconds % period) / period;
        double p = t < 0.5 ? t * 2.0 : (1.0 - t) * 2.0;
        /* 低亮度段走快一点(每帧都能落一级), 高亮度段放慢(那里看不出台阶) */
        double level = Math.Clamp(peak, 0.02, 1.0) * (1.0 - ((1.0 - p) * (1.0 - p)));

        // 预补偿 LUT 的伽马: 输出会做 (v/255)^(1/gamma), 先取 level^gamma 让观感亮度线性
        double shaped = gamma > 0.01 ? Math.Pow(level, gamma) : level;
        double hue = (seconds / 36.0) % 1.0;
        var (r, g, b) = ColorMath.HsvToRgb(hue, 0.85, 1.0);

        byte rr = (byte)Math.Min(255, (int)(r * shaped));
        byte gg = (byte)Math.Min(255, (int)(g * shaped));
        byte bb = (byte)Math.Min(255, (int)(b * shaped));

        for (int i = 0; i < frame.ChannelA.Length; i += 3)
        {
            frame.ChannelA[i] = rr;
            frame.ChannelA[i + 1] = gg;
            frame.ChannelA[i + 2] = bb;
            frame.ChannelB[i] = rr;
            frame.ChannelB[i + 1] = gg;
            frame.ChannelB[i + 2] = bb;
        }
    }

    private static void Write(byte[] channel, int ledIndex, byte r, byte g, byte b)
    {
        int offset = ledIndex * 3;
        channel[offset] = r;
        channel[offset + 1] = g;
        channel[offset + 2] = b;
    }
}
