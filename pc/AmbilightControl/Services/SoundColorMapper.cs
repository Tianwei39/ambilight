using AmbilightControl.Models;

namespace AmbilightControl.Services;

/// <summary>把可变段数频谱映射成两路 188 颗灯珠的颜色：低频偏蓝、高频偏红，B 路镜像。</summary>
public static class SoundColorMapper
{
    public static void Render(AudioSpectrum spectrum, ColorFrame frame, double sensitivity)
    {
        double beatBoost = spectrum.Beat ? 0.22 : 0.0;
        double levelBoost = spectrum.Level * 0.28;

        FillChannel(frame.ChannelA, spectrum, sensitivity, beatBoost, levelBoost, mirror: false);
        FillChannel(frame.ChannelB, spectrum, sensitivity, beatBoost, levelBoost, mirror: true);
    }

    private static void FillChannel(
        byte[] channel,
        AudioSpectrum spectrum,
        double sensitivity,
        double beatBoost,
        double levelBoost,
        bool mirror)
    {
        int bandCount = spectrum.Bands.Length;
        if (bandCount == 0)
        {
            return;
        }

        for (int led = 0; led < LedLayout.LedsPerChannel; led++)
        {
            double position = (double)led / (LedLayout.LedsPerChannel - 1);
            double sourcePosition = mirror ? 1.0 - position : position;

            double bandPosition = sourcePosition * (bandCount - 1);
            int lower = (int)Math.Floor(bandPosition);
            int upper = Math.Min(lower + 1, bandCount - 1);
            double fraction = bandPosition - lower;
            double value = (spectrum.Bands[lower] * (1.0 - fraction)) + (spectrum.Bands[upper] * fraction);

            /* 最初的亮度公式：0.06 底 + 1.45×段值 + 总电平×0.28 + 节拍×0.22，再乘灵敏度 */
            double brightness = Math.Clamp(
                ((0.06 + (value * 1.45) + levelBoost + beatBoost) * Math.Clamp(sensitivity, 0.1, 3.0)),
                0.0,
                1.0);

            // 蓝 (0.60) → 紫 (0.78) → 红 (0.02)：跨过 1.0 时取模即可。
            double hue = 0.60 + (sourcePosition * 0.44);
            var (r, g, b) = ColorMath.HsvToRgb(hue, 0.86, brightness);

            int offset = led * 3;
            channel[offset] = r;
            channel[offset + 1] = g;
            channel[offset + 2] = b;
        }
    }
}
