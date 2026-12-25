using System.Diagnostics;
using System.IO.Ports;
using AmbilightControl.Models;

namespace AmbilightControl.Services;

/// <summary>
/// 串口发送服务：自动枚举 COM 口，按 1061 字节协议帧发送。
/// 未连接设备时可进入“模拟发送”模式，仅统计帧数，便于界面调试。
/// </summary>
public sealed class SerialService : IDisposable
{
    private readonly object _sync = new();
    private readonly byte[] _frameBuffer = new byte[FrameProtocol.FrameLength];
    private readonly Stopwatch _fpsClock = Stopwatch.StartNew();

    private SerialPort? _port;
    private long _framesSent;
    private long _simulatedFrames;
    private long _errorCount;
    private long _bytesSent;
    private long _fpsFrames;
    private double _sendFps;
    private int _disposed;

    /// <summary>串口诊断日志（%TEMP%\ambilight_serial.log），用于排查游戏时断线。</summary>
    public static string DiagLogPath => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ambilight_serial.log");

    private static void DiagLog(string text)
    {
        try
        {
            var path = DiagLogPath;
            var info = new System.IO.FileInfo(path);
            if (info.Exists && info.Length > 512 * 1024)
            {
                info.Delete();
            }

            System.IO.File.AppendAllText(path, $"{DateTime.Now:MM-dd HH:mm:ss.fff} {text}\r\n");
        }
        catch (Exception)
        {
            // 诊断日志失败不影响主流程
        }
    }

    /// <summary>写一条诊断日志（供 AppHost 等调用）。</summary>
    public static void WriteDiag(string text) => DiagLog(text);

    /// <summary>串口连接状态变化（可能来自后台线程）。</summary>
    public event EventHandler? StateChanged;

    public string PortName { get; private set; } = string.Empty;

    public int BaudRate { get; private set; }

    public bool IsConnected
    {
        get
        {
            lock (_sync)
            {
                return _port is { IsOpen: true };
            }
        }
    }

    /// <summary>无设备时是否模拟发送。</summary>
    public bool SimulationEnabled { get; set; }

    public bool IsSimulating => SimulationEnabled && !IsConnected;

    public long FramesSent => Interlocked.Read(ref _framesSent);

    public long SimulatedFrames => Interlocked.Read(ref _simulatedFrames);

    public long ErrorCount => Interlocked.Read(ref _errorCount);

    public long BytesSent => Interlocked.Read(ref _bytesSent);

    public double SendFps
    {
        get
        {
            lock (_sync)
            {
                return _sendFps;
            }
        }
    }

    public string? LastError { get; private set; }

    /// <summary>枚举本机可用串口（按名称排序）。</summary>
    public static IReadOnlyList<string> GetAvailablePorts()
    {
        try
        {
            return SerialPort.GetPortNames()
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>打开串口，失败时返回 false 并记录原因。</summary>
    public bool Open(string portName, int baudRate)
    {
        if (string.IsNullOrWhiteSpace(portName))
        {
            LastError = "未选择串口";
            return false;
        }

        Close();

        lock (_sync)
        {
            try
            {
                var port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
                {
                    Handshake = Handshake.None,
                    ReadTimeout = 500,
                    WriteTimeout = 500,
                    DtrEnable = false,
                    RtsEnable = false,
                    WriteBufferSize = 8192,
                };

                port.Open();
                port.DiscardInBuffer();
                _port = port;
                PortName = portName;
                BaudRate = baudRate;
                LastError = null;
                ResetStatsInternal();
                DiagLog($"OPEN ok {portName} @{baudRate}");
                RaiseStateChanged();
                return true;
            }
            catch (Exception ex)
            {
                _port = null;
                LastError = $"打开 {portName} 失败：{ex.Message}";
                DiagLog($"OPEN fail {portName}: {ex.GetType().Name} {ex.Message}");
                Interlocked.Increment(ref _errorCount);
                RaiseStateChanged();
                return false;
            }
        }
    }

    public void Close()
    {
        SerialPort? port;
        lock (_sync)
        {
            port = _port;
            _port = null;
        }

        if (port is not null)
        {
            DiagLog($"CLOSE {PortName} (frames={FramesSent}, errors={ErrorCount})");
            try
            {
                if (port.IsOpen)
                {
                    port.Close();
                }
            }
            catch (Exception ex)
            {
                LastError = $"关闭串口异常：{ex.Message}";
                DiagLog($"CLOSE exception: {ex.GetType().Name} {ex.Message}");
            }
            finally
            {
                port.Dispose();
            }

            RaiseStateChanged();
        }
    }

    /// <summary>写入一帧（A 路 + B 路），返回是否已发送或已计入模拟。</summary>
    public bool SendFrame(ReadOnlySpan<byte> channelA, ReadOnlySpan<byte> channelB)
    {
        int length = FrameProtocol.WriteFrame(channelA, channelB, _frameBuffer);
        return SendFrame(_frameBuffer.AsSpan(0, length));
    }

    /// <summary>写入一整帧原始字节。</summary>
    public bool SendFrame(ReadOnlySpan<byte> frame)
    {
        bool wrote = false;
        bool failed = false;

        lock (_sync)
        {
            try
            {
                if (_port is { IsOpen: true } port)
                {
                    port.BaseStream.Write(frame);
                    Interlocked.Increment(ref _framesSent);
                    Interlocked.Add(ref _bytesSent, frame.Length);
                    wrote = true;
                }
                else if (SimulationEnabled)
                {
                    Interlocked.Increment(ref _simulatedFrames);
                    wrote = true;
                }
            }
            catch (Exception ex)
            {
                LastError = $"发送失败：{ex.Message}";
                DiagLog($"WRITE fail #{ErrorCount + 1}: {ex.GetType().Name} hresult=0x{ex.HResult:X8} {ex.Message}");
                Interlocked.Increment(ref _errorCount);
                failed = true;
            }
        }

        if (failed)
        {
            // 设备掉线时关闭串口，交给自动重连逻辑处理。
            Close();
        }

        if (wrote)
        {
            UpdateFps();
        }

        return wrote;
    }

    /// <summary>发送原始字节（固件升级等非帧数据），返回是否已写入串口。</summary>
    public bool WriteRaw(ReadOnlySpan<byte> data)
    {
        lock (_sync)
        {
            try
            {
                if (_port is { IsOpen: true } port)
                {
                    port.BaseStream.Write(data);
                    Interlocked.Add(ref _bytesSent, data.Length);
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                LastError = "发送失败：" + ex.Message;
                DiagLog($"RAWWRITE fail: {ex.GetType().Name} hresult=0x{ex.HResult:X8} {ex.Message}");
                Interlocked.Increment(ref _errorCount);
                return false;
            }
        }
    }

    /// <summary>读取原始字节；超时无数据返回 0，端口不存在或读取失败返回 -1。</summary>
    public int ReadRaw(byte[] buffer, int offset, int count, int timeoutMs)
    {
        lock (_sync)
        {
            try
            {
                if (_port is not { IsOpen: true } port)
                {
                    return -1;
                }

                port.ReadTimeout = Math.Max(1, timeoutMs);
                return port.Read(buffer, offset, count);
            }
            catch (TimeoutException)
            {
                return 0;
            }
            catch (Exception ex)
            {
                LastError = "读取失败：" + ex.Message;
                return -1;
            }
        }
    }

    public void ResetStats()
    {
        lock (_sync)
        {
            ResetStatsInternal();
        }
    }

    private void ResetStatsInternal()
    {
        Interlocked.Exchange(ref _framesSent, 0);
        Interlocked.Exchange(ref _simulatedFrames, 0);
        Interlocked.Exchange(ref _errorCount, 0);
        Interlocked.Exchange(ref _bytesSent, 0);
        Interlocked.Exchange(ref _fpsFrames, 0);
        _sendFps = 0;
        _fpsClock.Restart();
    }

    private void UpdateFps()
    {
        Interlocked.Increment(ref _fpsFrames);
        double elapsed = _fpsClock.Elapsed.TotalSeconds;
        if (elapsed < 1.0)
        {
            return;
        }

        long frames = Interlocked.Exchange(ref _fpsFrames, 0);
        _fpsClock.Restart();

        lock (_sync)
        {
            _sendFps = frames / elapsed;
        }
    }

    private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Close();
    }
}
