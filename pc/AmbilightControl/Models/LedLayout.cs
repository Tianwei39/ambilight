namespace AmbilightControl.Models;

/// <summary>
/// 灯带物理布局：两路各 188 颗灯珠，单片机在屏幕右上角。
/// CH_A = 上沿 111(从右往左) + 左沿 77(从上往下)；
/// CH_B = 右沿 77(从上往下) + 下沿 111(从右往左)。
/// </summary>
public static class LedLayout
{
    public const int TopCount = 111;
    public const int BottomCount = 111;
    public const int LeftCount = 77;
    public const int RightCount = 77;

    /// <summary>每路灯珠数量。</summary>
    public const int LedsPerChannel = 188;

    /// <summary>单颗灯珠的 RGB 字节数。</summary>
    public const int BytesPerLed = 3;

    /// <summary>单路 payload 字节数（188 × 3 = 564）。</summary>
    public const int BytesPerChannel = LedsPerChannel * BytesPerLed;

    /// <summary>两路 payload 总字节数（1128）。</summary>
    public const int TotalPayloadBytes = BytesPerChannel * 2;

    /// <summary>上沿在 CH_A 中的起始下标（0 号是右上角第一颗，向左走）。</summary>
    public const int TopStartA = 0;

    /// <summary>左沿在 CH_A 中的起始下标（111，从上往下走）。</summary>
    public const int LeftStartA = TopCount;

    /// <summary>右沿在 CH_B 中的起始下标（0 号是右上角第一颗，向下走）。</summary>
    public const int RightStartB = 0;

    /// <summary>下沿在 CH_B 中的起始下标（77，从右下角往左走）。</summary>
    public const int BottomStartB = RightCount;
}
