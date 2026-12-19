using System.Text;
using AmbilightControl.Models;

namespace AmbilightControl.Services;

/// <summary>
/// 下位机串口协议（每帧 1061 字节）：
/// <code>
/// 0xA5 | len_lo len_hi (0x68 0x04 = 1128) | payload (A 564B + B 564B) | crc8 | 0x5A
/// </code>
/// CRC-8/ATM：poly=0x07，init=0x00，不反射、不取反，覆盖 len_lo、len_hi 与整段 payload。
/// </summary>
public static class FrameProtocol
{
    /// <summary>帧头。</summary>
    public const byte Header = 0xA5;

    /// <summary>帧尾。</summary>
    public const byte Tail = 0x5A;

    /// <summary>payload 字节数（1128）。</summary>
    public const int PayloadLength = LedLayout.TotalPayloadBytes;

    /// <summary>完整帧长度：1 头 + 2 长度 + 1128 数据 + 1 CRC + 1 尾。</summary>
    public const int FrameLength = 1 + 2 + PayloadLength + 1 + 1;

    /// <summary>CRC 多项式。</summary>
    public const byte CrcPolynomial = 0x07;

    /// <summary>计算 CRC-8/ATM（poly 0x07，初值 0，不反射不取反）。</summary>
    public static byte ComputeCrc8(ReadOnlySpan<byte> data)
    {
        byte crc = 0;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (byte)((crc & 0x80) != 0 ? (crc << 1) ^ CrcPolynomial : crc << 1);
            }
        }

        return crc;
    }

    /// <summary>构造命令帧：payload = [cmd, args...]（如 0x03 静默/恢复）。</summary>
    public static byte[] BuildCommandFrame(params byte[] payload)
    {
        byte[] frame = new byte[payload.Length + 5];
        frame[0] = Header;
        frame[1] = (byte)(payload.Length & 0xFF);
        frame[2] = (byte)(payload.Length >> 8);
        payload.CopyTo(frame, 3);
        frame[payload.Length + 3] = ComputeCrc8(frame.AsSpan(1, payload.Length + 2));
        frame[payload.Length + 4] = Tail;
        return frame;
    }

    /// <summary>按协议把两路颜色组装成完整帧。</summary>
    public static byte[] BuildFrame(ReadOnlySpan<byte> channelA, ReadOnlySpan<byte> channelB)
    {
        var buffer = new byte[FrameLength];
        WriteFrame(channelA, channelB, buffer);
        return buffer;
    }

    /// <summary>按协议把两路颜色写入目标缓冲区，返回写入长度。</summary>
    public static int WriteFrame(ReadOnlySpan<byte> channelA, ReadOnlySpan<byte> channelB, Span<byte> destination)
    {
        if (channelA.Length != LedLayout.BytesPerChannel)
        {
            throw new ArgumentException($"CH_A 长度必须为 {LedLayout.BytesPerChannel} 字节", nameof(channelA));
        }

        if (channelB.Length != LedLayout.BytesPerChannel)
        {
            throw new ArgumentException($"CH_B 长度必须为 {LedLayout.BytesPerChannel} 字节", nameof(channelB));
        }

        if (destination.Length < FrameLength)
        {
            throw new ArgumentException($"目标缓冲区至少需要 {FrameLength} 字节", nameof(destination));
        }

        destination[0] = Header;
        destination[1] = (byte)(PayloadLength & 0xFF);
        destination[2] = (byte)(PayloadLength >> 8);

        // 先 A 后 B，每颗灯珠按 R、G、B 顺序。
        channelA.CopyTo(destination.Slice(3, LedLayout.BytesPerChannel));
        channelB.CopyTo(destination.Slice(3 + LedLayout.BytesPerChannel, LedLayout.BytesPerChannel));

        // CRC 覆盖长度字段 + payload。
        byte crc = ComputeCrc8(destination.Slice(1, 2 + PayloadLength));
        destination[3 + PayloadLength] = crc;
        destination[4 + PayloadLength] = Tail;
        return FrameLength;
    }

    /// <summary>校验一帧数据是否合法（帧头、长度、CRC、帧尾）。</summary>
    public static bool TryValidateFrame(ReadOnlySpan<byte> frame, out string error)
    {
        if (frame.Length != FrameLength)
        {
            error = $"长度错误：{frame.Length}，期望 {FrameLength}";
            return false;
        }

        if (frame[0] != Header)
        {
            error = $"帧头错误：0x{frame[0]:X2}";
            return false;
        }

        int payloadLength = frame[1] | (frame[2] << 8);
        if (payloadLength != PayloadLength)
        {
            error = $"长度字段错误：{payloadLength}，期望 {PayloadLength}";
            return false;
        }

        byte expected = ComputeCrc8(frame.Slice(1, 2 + PayloadLength));
        if (frame[3 + PayloadLength] != expected)
        {
            error = $"CRC 错误：0x{frame[3 + PayloadLength]:X2}，期望 0x{expected:X2}";
            return false;
        }

        if (frame[4 + PayloadLength] != Tail)
        {
            error = $"帧尾错误：0x{frame[4 + PayloadLength]:X2}";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>把帧转成一行便于阅读的十六进制预览。</summary>
    public static string ToHexPreview(ReadOnlySpan<byte> frame, int maxBytes = 24)
    {
        var builder = new StringBuilder();
        int count = Math.Min(frame.Length, maxBytes);
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            builder.Append(frame[i].ToString("X2"));
        }

        if (frame.Length > maxBytes)
        {
            builder.Append(" …");
        }

        return builder.ToString();
    }
}
