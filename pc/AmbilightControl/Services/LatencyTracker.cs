namespace AmbilightControl.Services;

/// <summary>某一级延时的滚动统计（最近 N 个样本）。</summary>
public sealed class LatencyStats
{
    public LatencyStats()
    {
    }

    public LatencyStats(double averageMs, double maxMs, double lastMs, int count)
    {
        AverageMs = averageMs;
        MaxMs = maxMs;
        LastMs = lastMs;
        Count = count;
    }

    public double AverageMs { get; }

    /// <summary>滚动窗口内的最大值。</summary>
    public double MaxMs { get; }

    public double LastMs { get; }

    public int Count { get; }
}

/// <summary>前端软件流水线延时（T1–T3）的滚动统计快照。</summary>
public sealed class LatencySnapshot
{
    /// <summary>T1→T2：音频回调拿到数据到 FFT 完成。</summary>
    public LatencyStats Fft { get; init; } = new();

    /// <summary>T2→T3：FFT 完成到帧交给串口（含等待出帧时隙与效果/组帧）。</summary>
    public LatencyStats Framing { get; init; } = new();

    /// <summary>T1→T3：音频回调拿到数据到帧交给串口，总前端软件延时。</summary>
    public LatencyStats Total { get; init; } = new();
}

/// <summary>
/// 前端延时统计：T1=音频回调到达，T2=FFT 完成，T3=帧交给串口发送。
/// 只统计到“交给串口”为止，不含串口传输、固件移位/复位与 LED 输出。
/// 各阶段保留最近 120 个样本，计算均值/峰值/最新值；可在声音页清零。
/// </summary>
public sealed class LatencyTracker
{
    private const int WindowSize = 120;

    private readonly object _sync = new();
    private readonly Stage _fft = new(WindowSize);
    private readonly Stage _framing = new(WindowSize);
    private readonly Stage _total = new(WindowSize);

    /// <summary>记录 T1→T2（FFT/处理）。</summary>
    public void RecordFft(double milliseconds)
    {
        if (!IsValid(milliseconds))
        {
            return;
        }

        lock (_sync)
        {
            _fft.Add(milliseconds);
        }
    }

    /// <summary>记录 T2→T3（组帧/调度）。</summary>
    public void RecordFraming(double milliseconds)
    {
        if (!IsValid(milliseconds))
        {
            return;
        }

        lock (_sync)
        {
            _framing.Add(milliseconds);
        }
    }

    /// <summary>记录 T1→T3（总前端软件延时）。</summary>
    public void RecordTotal(double milliseconds)
    {
        if (!IsValid(milliseconds))
        {
            return;
        }

        lock (_sync)
        {
            _total.Add(milliseconds);
        }
    }

    public LatencySnapshot Snapshot()
    {
        lock (_sync)
        {
            return new LatencySnapshot
            {
                Fft = _fft.Snapshot(),
                Framing = _framing.Snapshot(),
                Total = _total.Snapshot(),
            };
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _fft.Reset();
            _framing.Reset();
            _total.Reset();
        }
    }

    private static bool IsValid(double value) => !double.IsNaN(value) && value >= 0.0 && value < 60000.0;

    private sealed class Stage
    {
        private readonly double[] _samples;
        private int _next;
        private int _count;
        private double _sum;

        public Stage(int capacity)
        {
            _samples = new double[capacity];
        }

        public void Add(double value)
        {
            if (_count < _samples.Length)
            {
                _samples[_next] = value;
                _sum += value;
                _next = (_next + 1) % _samples.Length;
                _count++;
                return;
            }

            _sum -= _samples[_next];
            _samples[_next] = value;
            _sum += value;
            _next = (_next + 1) % _samples.Length;
        }

        public LatencyStats Snapshot()
        {
            if (_count == 0)
            {
                return new LatencyStats();
            }

            double max = 0.0;
            for (int i = 0; i < _count; i++)
            {
                if (_samples[i] > max)
                {
                    max = _samples[i];
                }
            }

            int lastIndex = (_next - 1 + _samples.Length) % _samples.Length;
            return new LatencyStats(_sum / _count, max, _samples[lastIndex], _count);
        }

        public void Reset()
        {
            Array.Clear(_samples, 0, _samples.Length);
            _next = 0;
            _count = 0;
            _sum = 0.0;
        }
    }
}
