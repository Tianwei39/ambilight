using AmbilightControl.Models;

namespace AmbilightControl.Services;

/// <summary>测试图案：彩虹流动，用于无屏幕/无声音时的预览与串口自检。</summary>
public static class TestPattern
{
    /// <summary>生成一帧彩虹渐变。phase 为 0..1 的循环相位。</summary>
    public static void Render(ColorFrame frame, double phase)
    {
        for (int led = 0; led < LedLayout.LedsPerChannel; led++)
        {
            double hue = ((double)led / LedLayout.LedsPerChannel + phase) % 1.0;
            var (r, g, b) = ColorMath.HsvToRgb(hue, 0.85, 0.95);
            int index = led * 3;

            frame.ChannelA[index] = r;
            frame.ChannelA[index + 1] = g;
            frame.ChannelA[index + 2] = b;

            // B 路错开半个相位，便于观察两路都在动。
            double hueB = (hue + 0.5) % 1.0;
            var (r2, g2, b2) = ColorMath.HsvToRgb(hueB, 0.85, 0.95);
            frame.ChannelB[index] = r2;
            frame.ChannelB[index + 1] = g2;
            frame.ChannelB[index + 2] = b2;
        }

        frame.Sequence++;
    }
}
