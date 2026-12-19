using AmbilightControl.Models;

namespace AmbilightControl.Services;

/// <summary>把 160×90 的屏幕缩略图按灯带布局映射为两路各 188 颗灯珠的平均色。</summary>
public static class LedSampler
{
    /// <summary>采样缩略图宽度。</summary>
    public const int SampleWidth = 160;

    /// <summary>采样缩略图高度。</summary>
    public const int SampleHeight = 90;

    /// <summary>从 BGRA 缩略图中取色，写入 ColorFrame 的 CH_A / CH_B。</summary>
    public static void Sample(ReadOnlySpan<byte> bgra, int width, int height, double horizontalBandRatio, double verticalBandRatio, double bandInset, ColorFrame frame)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4)
        {
            return;
        }

        int bandHeight = Math.Clamp((int)Math.Round(height * horizontalBandRatio), 1, Math.Max(1, height / 4));
        int bandWidth = Math.Clamp((int)Math.Round(width * verticalBandRatio), 1, Math.Max(1, width / 4));
        int inset = Math.Clamp((int)Math.Round(height * bandInset), 0, Math.Max(0, (height - bandHeight - 1)));
        int insetBottom = height - inset;

        // CH_A：上沿 111 颗（从右往左；MCU 在右上角，0 号是右上角第一颗）。
        for (int index = 0; index < LedLayout.TopCount; index++)
        {
            int k = LedLayout.TopCount - 1 - index;
            int x0 = k * width / LedLayout.TopCount;
            int x1 = Math.Max(x0 + 1, (k + 1) * width / LedLayout.TopCount);
            AverageRegion(bgra, width, x0, inset, x1, inset + bandHeight, out byte r, out byte g, out byte b);
            Write(frame.ChannelA, LedLayout.TopStartA + index, r, g, b);
        }

        // CH_A：左沿 77 颗（从上往下）。
        for (int index = 0; index < LedLayout.LeftCount; index++)
        {
            int span = insetBottom - inset;
            int y0 = inset + (index * span / LedLayout.LeftCount);
            int y1 = Math.Max(y0 + 1, inset + ((index + 1) * span / LedLayout.LeftCount));
            AverageRegion(bgra, width, 0, y0, bandWidth, y1, out byte r, out byte g, out byte b);
            Write(frame.ChannelA, LedLayout.LeftStartA + index, r, g, b);
        }

        // CH_B：右沿 77 颗（从上往下）。
        for (int index = 0; index < LedLayout.RightCount; index++)
        {
            int span = insetBottom - inset;
            int y0 = inset + (index * span / LedLayout.RightCount);
            int y1 = Math.Max(y0 + 1, inset + ((index + 1) * span / LedLayout.RightCount));
            AverageRegion(bgra, width, width - bandWidth, y0, width, y1, out byte r, out byte g, out byte b);
            Write(frame.ChannelB, LedLayout.RightStartB + index, r, g, b);
        }

        // CH_B：下沿 111 颗（从右往左，右下角是 77 号）。
        for (int index = 0; index < LedLayout.BottomCount; index++)
        {
            int k = LedLayout.BottomCount - 1 - index;
            int x0 = k * width / LedLayout.BottomCount;
            int x1 = Math.Max(x0 + 1, (k + 1) * width / LedLayout.BottomCount);
            AverageRegion(bgra, width, x0, insetBottom - bandHeight, x1, insetBottom, out byte r, out byte g, out byte b);
            Write(frame.ChannelB, LedLayout.BottomStartB + index, r, g, b);
        }
    }

    private static void AverageRegion(
        ReadOnlySpan<byte> bgra,
        int width,
        int x0,
        int y0,
        int x1,
        int y1,
        out byte r,
        out byte g,
        out byte b)
    {
        long sumB = 0;
        long sumG = 0;
        long sumR = 0;
        int count = 0;

        for (int y = y0; y < y1; y++)
        {
            int row = y * width * 4;
            for (int x = x0; x < x1; x++)
            {
                int offset = row + (x * 4);
                sumB += bgra[offset];
                sumG += bgra[offset + 1];
                sumR += bgra[offset + 2];
                count++;
            }
        }

        if (count == 0)
        {
            r = 0;
            g = 0;
            b = 0;
            return;
        }

        b = (byte)(sumB / count);
        g = (byte)(sumG / count);
        r = (byte)(sumR / count);
    }

    private static void Write(byte[] channel, int ledIndex, byte r, byte g, byte b)
    {
        int offset = ledIndex * 3;
        channel[offset] = r;
        channel[offset + 1] = g;
        channel[offset + 2] = b;
    }
}
