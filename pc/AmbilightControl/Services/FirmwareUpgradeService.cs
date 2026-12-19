using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

namespace AmbilightControl.Services;

/// <summary>
/// 下位机在线升级：通过 USB CDC 串口把 .bin 发给板子。
/// 协议与固件 update.c 对应：
///   升级命令帧 A5 09 00 01 &lt;size LE4&gt; &lt;crc32 LE4&gt; crc8 5A
///   板子擦除另一个 bank 后回 "UPD-READY"，随后发送 .bin 原始数据；
///   板子写完校验 CRC32，翻转 SWAP_BANK 并自动复位，从新 bank 启动。
///   最后发 INFO 命令（cmd=0x02）读回 [info] fw=... swap=...，用来自动确认升级结果。
/// </summary>
public sealed class FirmwareUpgradeService
{
    private const byte CmdUpdate = 0x01;
    private const byte CmdInfo = 0x02;

    private readonly SerialService _serial;

    public FirmwareUpgradeService(SerialService serial) => _serial = serial;

    public sealed record UpgradeResult(bool Success, string Message);

    /// <summary>执行升级（可取消）。阻塞式串口操作放在后台线程。</summary>
    public Task<UpgradeResult> UpgradeAsync(string filePath, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        => Task.Run(() => UpgradeCore(filePath, progress, cancellationToken), cancellationToken);

    private UpgradeResult UpgradeCore(string filePath, IProgress<string>? progress, CancellationToken ct)
    {
        byte[] data;
        try
        {
            data = File.ReadAllBytes(filePath);
        }
        catch (Exception ex)
        {
            return new UpgradeResult(false, "读取固件文件失败：" + ex.Message);
        }

        if (data.Length == 0 || data.Length > 0x100000)
        {
            return new UpgradeResult(false, "固件大小异常（需在 1MB 以内）：" + data.Length + " 字节");
        }

        uint crc = Crc32(data);
        string port = _serial.PortName;
        int baud = _serial.BaudRate;
        if (string.IsNullOrWhiteSpace(port))
        {
            return new UpgradeResult(false, "串口未连接，请先到“连接”页选择并打开 COM 口");
        }

        progress?.Report($"固件 {data.Length} 字节，CRC32=0x{crc:X8}，正在进入升级模式...");

        // 关掉再开，清掉残留缓冲
        _serial.Close();
        if (!_serial.Open(port, baud))
        {
            return new UpgradeResult(false, "打开串口失败：" + _serial.LastError);
        }

        // 等板子解析器把可能残留的半帧丢掉（固件 100ms 超时重同步）
        Thread.Sleep(300);

        byte[] payload = new byte[9];
        payload[0] = CmdUpdate;
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(1), (uint)data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(5), crc);

        if (!_serial.WriteRaw(BuildFrame(payload)))
        {
            return new UpgradeResult(false, "发送升级命令失败：" + _serial.LastError);
        }

        string response = ReadUntil(_serial, "UPD-READY", 20000, ct);
        if (!response.Contains("UPD-READY", StringComparison.Ordinal))
        {
            string tail = response.Trim();
            return new UpgradeResult(false, "板子没有进入升级模式" + (tail.Length > 0 ? "：" + tail : "（等待超时）"));
        }

        progress?.Report("板子已进入升级模式，开始传输固件...");

        const int chunkSize = 256;
        for (int offset = 0; offset < data.Length; offset += chunkSize)
        {
            if (ct.IsCancellationRequested)
            {
                return new UpgradeResult(false, "已取消");
            }

            int count = Math.Min(chunkSize, data.Length - offset);
            if (!_serial.WriteRaw(data.AsSpan(offset, count)))
            {
                return new UpgradeResult(false, "传输中断：" + _serial.LastError);
            }

            if (offset % 4096 == 0 || offset + count >= data.Length)
            {
                progress?.Report($"传输中 {Math.Min(100, (offset + count) * 100 / data.Length)}%");
            }

            Thread.Sleep(2);
        }

        progress?.Report("固件已发完，等待板子校验并重启...");

        // 板子校验通过后会复位，USB 会短暂断开；这里先等一会儿再关闭串口
        ReadUntil(_serial, string.Empty, 900, ct);
        _serial.Close();

        // 等板子重新枚举，然后发 INFO 查询版本和 swap 状态
        progress?.Report("等待板子重启并查询版本...");
        byte[] infoFrame = BuildFrame(new byte[] { CmdInfo });

        for (int attempt = 0; attempt < 25; attempt++)
        {
            if (ct.IsCancellationRequested)
            {
                return new UpgradeResult(false, "已取消");
            }

            Thread.Sleep(400);

            if (!_serial.Open(port, baud))
            {
                continue;
            }

            Thread.Sleep(150);

            if (!_serial.WriteRaw(infoFrame))
            {
                _serial.Close();
                continue;
            }

            string info = ReadUntil(_serial, "[info]", 1200, ct);
            if (info.Contains("[info]", StringComparison.Ordinal))
            {
                string line = info.Trim();
                progress?.Report("板子回报：" + line);
                return new UpgradeResult(true, "升级成功：" + line);
            }

            // 有串口但没回应，关掉重试
            _serial.Close();
        }

        return new UpgradeResult(false, "固件已发送，但没有等到板子的 INFO 回应，请检查板子是否已重新启动");
    }

    private static string ReadUntil(SerialService serial, string needle, int timeoutMs, CancellationToken ct)
    {
        StringBuilder builder = new();
        byte[] buffer = new byte[512];
        Stopwatch clock = Stopwatch.StartNew();

        while (clock.ElapsedMilliseconds < timeoutMs)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            int read = serial.ReadRaw(buffer, 0, buffer.Length, 200);
            if (read > 0)
            {
                builder.Append(Encoding.ASCII.GetString(buffer, 0, read));
                if (needle.Length == 0 || builder.ToString().Contains(needle, StringComparison.Ordinal))
                {
                    break;
                }
            }
            else if (read < 0)
            {
                break;
            }
        }

        return builder.ToString();
    }

    private static byte[] BuildFrame(byte[] payload)
    {
        byte[] frame = new byte[payload.Length + 5];
        frame[0] = FrameProtocol.Header;
        frame[1] = (byte)(payload.Length & 0xFF);
        frame[2] = (byte)(payload.Length >> 8);
        payload.CopyTo(frame, 3);
        frame[payload.Length + 3] = FrameProtocol.ComputeCrc8(frame.AsSpan(1, payload.Length + 2));
        frame[payload.Length + 4] = FrameProtocol.Tail;
        return frame;
    }

    /// <summary>CRC32（反射，poly 0xEDB88320，和固件 update.c 一致）。</summary>
    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}
