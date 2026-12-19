using System.Text;
using AmbilightControl.Models;
using AmbilightControl.Services;

namespace AmbilightControl.Tools;

/// <summary>协议自检：验证 CRC-8/ATM 与 1061 字节帧格式。</summary>
public static class ProtocolSelfTest
{
    public static string Run()
    {
        var log = new StringBuilder();
        bool passed = true;

        void Check(string name, bool condition, string detail)
        {
            passed &= condition;
            log.AppendLine($"[{(condition ? "PASS" : "FAIL")}] {name}：{detail}");
        }

        log.AppendLine("AmbilightControl 协议自检");
        log.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        log.AppendLine("CRC 算法：CRC-8/ATM poly=0x07 init=0x00 refin=false refout=false xorout=0x00");
        log.AppendLine();

        // 1. 标准校验向量：“123456789” -> 0xF4
        byte checkCrc = FrameProtocol.ComputeCrc8(Encoding.ASCII.GetBytes("123456789"));
        Check("CRC 标准向量", checkCrc == 0xF4, $"0x{checkCrc:X2}（期望 0xF4）");

        // 2. 组一帧并逐字段校验
        var channelA = new byte[LedLayout.BytesPerChannel];
        var channelB = new byte[LedLayout.BytesPerChannel];
        for (int led = 0; led < LedLayout.LedsPerChannel; led++)
        {
            channelA[led * 3] = (byte)(led & 0xFF);
            channelA[(led * 3) + 1] = (byte)((led * 2) & 0xFF);
            channelA[(led * 3) + 2] = (byte)(255 - (led & 0xFF));

            channelB[led * 3] = (byte)(255 - (led & 0xFF));
            channelB[(led * 3) + 1] = (byte)(led & 0xFF);
            channelB[(led * 3) + 2] = (byte)((led * 3) & 0xFF);
        }

        byte[] frame = FrameProtocol.BuildFrame(channelA, channelB);
        Check("帧长度", frame.Length == 1061, $"{frame.Length} 字节（期望 1061）");
        Check("帧头", frame[0] == 0xA5, $"0x{frame[0]:X2}（期望 A5）");
        Check(
            "长度字段",
            frame[1] == 0x20 && frame[2] == 0x04,
            $"0x{frame[2]:X2}{frame[1]:X2} = {frame[1] | (frame[2] << 8)}（期望 0x0468 = 1128）");
        Check("A 路首灯", frame[3] == channelA[0] && frame[4] == channelA[1] && frame[5] == channelA[2], "payload 起始为 CH_A 的 R/G/B");
        Check("B 路起点", frame[3 + LedLayout.BytesPerChannel] == channelB[0], "A 路 564 字节之后紧跟 CH_B");
        Check("帧尾", frame[1060] == 0x5A, $"0x{frame[1060]:X2}（期望 5A）");

        byte expectedCrc = FrameProtocol.ComputeCrc8(frame.AsSpan(1, 2 + FrameProtocol.PayloadLength));
        Check(
            "CRC 位置与覆盖范围",
            frame[1059] == expectedCrc,
            $"帧内 CRC=0x{frame[1059]:X2}，对 len+payload 重算=0x{expectedCrc:X2}");

        bool valid = FrameProtocol.TryValidateFrame(frame, out string error);
        Check("整帧回读校验", valid, valid ? "通过" : error);

        // 3. 逐字节破坏后应校验失败（抽样 3 处）
        var corrupted = (byte[])frame.Clone();
        corrupted[500] ^= 0xFF;
        Check("载荷损坏可检出", !FrameProtocol.TryValidateFrame(corrupted, out _), "翻转 payload 字节后 CRC 不匹配");

        corrupted = (byte[])frame.Clone();
        corrupted[1060] = 0x00;
        Check("帧尾损坏可检出", !FrameProtocol.TryValidateFrame(corrupted, out _), "帧尾被改写后校验失败");

        corrupted = (byte[])frame.Clone();
        corrupted[1] = 0x21;
        Check("长度字段损坏可检出", !FrameProtocol.TryValidateFrame(corrupted, out _), "长度被改写后校验失败");

        log.AppendLine();
        log.AppendLine("帧头 24 字节：" + FrameProtocol.ToHexPreview(frame, 24));
        log.AppendLine("帧尾 8 字节：" + string.Join(' ', frame.Skip(1053).Select(b => b.ToString("X2"))));
        log.AppendLine();
        log.AppendLine("RESULT: " + (passed ? "PASS" : "FAIL"));

        string path = Path.Combine(Path.GetTempPath(), "AmbilightControl-selftest.log");
        File.WriteAllText(path, log.ToString());
        return path;
    }
}
