namespace AmbilightControl.Models;

/// <summary>
/// 一帧灯带颜色数据：两路各 188 颗灯珠，按 RGB 顺序排列。
/// </summary>
public sealed class ColorFrame
{
    public byte[] ChannelA { get; } = new byte[LedLayout.BytesPerChannel];

    public byte[] ChannelB { get; } = new byte[LedLayout.BytesPerChannel];

    /// <summary>帧序号，用于判断预览是否更新。</summary>
    public long Sequence { get; set; }

    public ColorFrame Clone()
    {
        var copy = new ColorFrame { Sequence = Sequence };
        ChannelA.CopyTo(copy.ChannelA, 0);
        ChannelB.CopyTo(copy.ChannelB, 0);
        return copy;
    }

    public void CopyFrom(ColorFrame other)
    {
        other.ChannelA.CopyTo(ChannelA, 0);
        other.ChannelB.CopyTo(ChannelB, 0);
        Sequence = other.Sequence;
    }
}
