using System.Diagnostics;
using AmbilightControl.Models;

namespace AmbilightControl.Services;

/// <summary>
/// 音频分析核心：环形缓冲 + 可调点数 FFT（512/1024/2048）+ 可变段数/频率范围/分布（对数或线性）的频谱。
/// 频段按 FFT bin 边界划分，每个频段至少覆盖一个 bin；频段数为 16/32/64，最低/最高频率超出当前分辨率时自动收紧。
/// 不依赖采集设备，便于用合成数据跑流水线；采样率与通道由采集层按实际设备格式传入。
/// </summary>
public sealed class AudioSpectrumAnalyzer
{
    public const int MinFftSize = 512;
    public const int MaxFftSize = 2048;
    public const int DefaultFftSize = 2048;

    public const int DefaultBandCount = 32;
    public const int MinBandCount = 16;
    public const int MaxBandCount = 64;

    public const double DefaultMinFrequency = 40.0;
    public const double DefaultMaxFrequency = 16000.0;
    public const double MinMinFrequency = 20.0;
    public const double MaxMinFrequency = 500.0;
    public const double MinMaxFrequency = 1000.0;
    public const double MaxMaxFrequency = 20000.0;

    public const double DefaultAttackMs = 30.0;
    public const double DefaultReleaseMs = 120.0;
    public const double MinAttackMs = 0.0;
    public const double MaxAttackMs = 500.0;
    public const double MinReleaseMs = 0.0;
    public const double MaxReleaseMs = 2000.0;

    private const int RingSize = 16384;
    private const int RingMask = RingSize - 1;
    private const int BassHistoryLength = 43;
    private const int MaxPushChunk = 4096;

    private readonly object _sync = new();
    private readonly float[] _ring = new float[RingSize];
    private readonly double[] _bassHistory = new double[BassHistoryLength];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly LatencyTracker? _latency;

    private double[] _window;
    private double[] _real;
    private double[] _imaginary;
    private double[] _magnitudes;
    private float[] _bands = Array.Empty<float>();
    private int[] _bandBinEdges = Array.Empty<int>();
    private AudioSpectrum? _latest;

    private int _fftSize = DefaultFftSize;
    private int _hopSize = DefaultFftSize / 2;
    private int _sampleRate = 48000;
    private int _requestedBandCount = DefaultBandCount;
    private int _bandCount = DefaultBandCount;
    private double _minFrequency = DefaultMinFrequency;
    private double _maxFrequency = DefaultMaxFrequency;
    private SpectrumScale _scale = SpectrumScale.Logarithmic;
    private double _attackMs = DefaultAttackMs;
    private double _releaseMs = DefaultReleaseMs;
    private double _attackCoefficient = 1.0;
    private double _releaseCoefficient = 1.0;

    private int _writeIndex;
    private long _totalSamples;
    private long _lastFftSample;
    private int _bassHistoryIndex;
    private int _bassHistoryCount;
    private double _windowSum;
    private double _level;
    private double _beatThreshold = 1.35;
    private readonly double[] _bandFloor = new double[MaxBandCount];
    private const int FloorHistoryLength = 128;
    private const double FloorWindowSeconds = 2.7;
    private int _floorStride = 1;
    private int _floorTick;
    private bool _floorInit;
    private readonly double[] _bandFloorHistory = new double[MaxBandCount * FloorHistoryLength];
    private readonly int[] _bandFloorPos = new int[MaxBandCount];
    private readonly double[] _levelHistory = new double[FloorHistoryLength];
    private double _levelAvgDb;
    private bool _levelAvgInit;
    private double _levelAverageSeconds = 2.5;
    private double _levelReference = 0.5;
    private int _levelHistoryPos;
    private double _suppressedLevel;
    private bool _agcInit;
    private double _lastBeatSeconds = -10;

    public AudioSpectrumAnalyzer(LatencyTracker? latency = null)
    {
        _latency = latency;
        _window = Array.Empty<double>();
        _real = Array.Empty<double>();
        _imaginary = Array.Empty<double>();
        _magnitudes = Array.Empty<double>();

        Array.Fill(_bandFloorHistory, -130.0);
        UpdateFloorStrideLocked();
        RebuildWindowLocked();
        RebuildBandLayoutLocked();
        UpdateSmoothingLocked();
    }

    /// <summary>每完成一批回调中的最后一次 FFT 触发一次（在采集线程）。</summary>
    public event EventHandler<AudioSpectrum>? SpectrumUpdated;

    /// <summary>FFT 点数，仅允许 512/1024/2048；修改立即生效（窗长、跳步与频段 bin 边界随之变化）。</summary>
    public int FftSize
    {
        get
        {
            lock (_sync)
            {
                return _fftSize;
            }
        }

        set
        {
            int normalized = NormalizeFftSize(value);
            lock (_sync)
            {
                if (normalized == _fftSize)
                {
                    return;
                }

                _fftSize = normalized;
                _hopSize = normalized / 2;
                UpdateFloorStrideLocked();
                RebuildWindowLocked();
                RebuildBandLayoutLocked();
                UpdateSmoothingLocked();
                _lastFftSample = _totalSamples;
            }
        }
    }

    public int SampleRate
    {
        get
        {
            lock (_sync)
            {
                return _sampleRate;
            }
        }
    }

    /// <summary>实际使用的频段数；当当前分辨率不足以容纳请求段数时会自动减少。</summary>
    public int BandCount
    {
        get
        {
            lock (_sync)
            {
                return _bandCount;
            }
        }
    }

    /// <summary>配置请求的频段数（16/32/64）。</summary>
    public int RequestedBandCount
    {
        get
        {
            lock (_sync)
            {
                return _requestedBandCount;
            }
        }
    }

    public double MinFrequency
    {
        get
        {
            lock (_sync)
            {
                return _minFrequency;
            }
        }
    }

    public double MaxFrequency
    {
        get
        {
            lock (_sync)
            {
                return _maxFrequency;
            }
        }
    }

    public SpectrumScale Scale
    {
        get
        {
            lock (_sync)
            {
                return _scale;
            }
        }
    }

    public double AttackMs
    {
        get
        {
            lock (_sync)
            {
                return _attackMs;
            }
        }
    }

    public double ReleaseMs
    {
        get
        {
            lock (_sync)
            {
                return _releaseMs;
            }
        }
    }

    /// <summary>FFT 频率分辨率（Hz/bin）。</summary>
    public double BinWidthHz
    {
        get
        {
            lock (_sync)
            {
                return (double)_sampleRate / _fftSize;
            }
        }
    }

    /// <summary>当前采样率/FFT 点数下最高可用 bin 的中心频率。</summary>
    public double MaxUsableFrequency
    {
        get
        {
            lock (_sync)
            {
                return ((_fftSize / 2) - 1) * ((double)_sampleRate / _fftSize);
            }
        }
    }

    /// <summary>第一个频段实际覆盖的最低 bin 中心频率。</summary>
    public double EffectiveMinFrequency
    {
        get
        {
            lock (_sync)
            {
                return _bandBinEdges.Length > 0
                    ? _bandBinEdges[0] * ((double)_sampleRate / _fftSize)
                    : 0.0;
            }
        }
    }

    /// <summary>最后一个频段实际覆盖的最高 bin 中心频率。</summary>
    public double EffectiveMaxFrequency
    {
        get
        {
            lock (_sync)
            {
                return _bandBinEdges.Length > 0
                    ? (_bandBinEdges[^1] - 1) * ((double)_sampleRate / _fftSize)
                    : 0.0;
            }
        }
    }

    public double BeatThreshold
    {
        get => _beatThreshold;
        set => _beatThreshold = Math.Clamp(value, 1.05, 3.0);
    }

    public double Level
    {
        get
        {
            lock (_sync)
            {
                return _level;
            }
        }
    }

    /// <summary>压制底噪并做过 attack/release 平滑的总电平（0–1），麦克风竖条用。</summary>
    public double SuppressedLevel
    {
        get
        {
            lock (_sync)
            {
                return _suppressedLevel;
            }
        }
    }

    public static bool IsSupportedFftSize(int size) => size is 512 or 1024 or 2048;

    /// <summary>设置总电平显示的参考：平均时长（秒）与参考点（平均值对应的显示位置 0–1）。</summary>
    public void ConfigureLevel(double averageSeconds, double reference)
    {
        lock (_sync)
        {
            _levelAverageSeconds = Math.Clamp(averageSeconds, 0.2, 30.0);
            _levelReference = Math.Clamp(reference, 0.0, 1.0);
        }
    }

    /// <summary>把任意值收敛到 512/1024/2048 中最接近的档位。</summary>
    public static int NormalizeFftSize(int size)
    {
        if (size <= 512)
        {
            return 512;
        }

        return size <= 1024 ? 1024 : 2048;
    }

    public static bool IsSupportedBandCount(int bandCount) => bandCount is 16 or 32 or 64;

    /// <summary>把任意值收敛到 16/32/64 中最接近的档位。</summary>
    public static int NormalizeBandCount(int bandCount)
    {
        if (bandCount <= 16)
        {
            return 16;
        }

        return bandCount <= 32 ? 32 : 64;
    }

    /// <summary>频率 → bin 号，按当前 FFT 点数和实际采样率计算（不写死 48k）。</summary>
    public static int FrequencyToBin(double frequency, int fftSize, int sampleRate)
    {
        if (sampleRate <= 0)
        {
            sampleRate = 48000;
        }

        int half = (fftSize / 2) - 1;
        int bin = (int)Math.Round(frequency * fftSize / sampleRate);
        return Math.Clamp(bin, 1, Math.Max(1, half));
    }

    /// <summary>
    /// 一次性设置频谱范围、分布、频段数与平滑时间常数；修改立即生效。
    /// 频段按 bin 边界划分，每个频段至少 1 个 bin；分辨率不足时自动减少实际段数。
    /// </summary>
    public void ConfigureSpectrum(
        double minFrequency,
        double maxFrequency,
        SpectrumScale scale,
        int bandCount,
        double attackMs,
        double releaseMs)
    {
        lock (_sync)
        {
            _minFrequency = Math.Clamp(minFrequency, MinMinFrequency, MaxMinFrequency);
            _maxFrequency = Math.Clamp(maxFrequency, MinMaxFrequency, MaxMaxFrequency);
            if (_maxFrequency <= _minFrequency)
            {
                _maxFrequency = Math.Min(MaxMaxFrequency, Math.Max(MinMaxFrequency, _minFrequency + 1.0));
            }

            _scale = scale == SpectrumScale.Linear ? SpectrumScale.Linear : SpectrumScale.Logarithmic;
            _requestedBandCount = NormalizeBandCount(bandCount);
            _attackMs = Math.Clamp(attackMs, MinAttackMs, MaxAttackMs);
            _releaseMs = Math.Clamp(releaseMs, MinReleaseMs, MaxReleaseMs);
            RebuildBandLayoutLocked();
            UpdateSmoothingLocked();
        }
    }

    /// <summary>切换采样率并重置流状态（重启采集时调用）。</summary>
    public void ConfigureStream(int sampleRate)
    {
        if (sampleRate <= 0)
        {
            sampleRate = 48000;
        }

        lock (_sync)
        {
            _sampleRate = sampleRate;
            UpdateFloorStrideLocked();
            _floorInit = false;
            _floorTick = 0;
            _levelAvgInit = false;
            Array.Fill(_bandFloorHistory, -130.0);
                RebuildBandLayoutLocked();
            UpdateSmoothingLocked();
            _writeIndex = 0;
            Array.Clear(_ring, 0, _ring.Length);
            _totalSamples = 0;
            _lastFftSample = 0;
            _level = 0.0;
            Array.Clear(_bassHistory, 0, _bassHistory.Length);
            _bassHistoryIndex = 0;
            _bassHistoryCount = 0;
            _lastBeatSeconds = -10;
            _clock.Restart();
        }
    }

    /// <summary>
    /// 压入单声道 float 样本。captureTimestamp 是这批数据到达回调时的 Stopwatch 时间戳（T1）。
    /// </summary>
    public void Push(ReadOnlySpan<float> mono, long captureTimestamp)
    {
        if (mono.Length == 0)
        {
            return;
        }

        AudioSpectrum? produced = null;
        long analyzedAt = 0;

        lock (_sync)
        {
            int offset = 0;
            while (offset < mono.Length)
            {
                int chunk = Math.Min(mono.Length - offset, MaxPushChunk);
                for (int i = 0; i < chunk; i++)
                {
                    _ring[_writeIndex] = mono[offset + i];
                    _writeIndex = (_writeIndex + 1) & RingMask;
                }

                _totalSamples += chunk;
                offset += chunk;

                while (_totalSamples - _lastFftSample >= _hopSize)
                {
                    if (_totalSamples < _fftSize)
                    {
                        _lastFftSample = _totalSamples;
                        break;
                    }

                    AudioSpectrum snapshot = AnalyzeLocked();
                    _lastFftSample += _hopSize;
                    _latest = snapshot;
                    produced = snapshot;
                    analyzedAt = Stopwatch.GetTimestamp();
                }
            }

            if (produced is not null)
            {
                produced.CapturedTimestamp = captureTimestamp;
                produced.AnalyzedTimestamp = analyzedAt;
                _latency?.RecordFft(Stopwatch.GetElapsedTime(captureTimestamp, analyzedAt).TotalMilliseconds);
            }
        }

        if (produced is not null)
        {
            SpectrumUpdated?.Invoke(this, produced);
        }
    }

    public bool TryGetLatest(out AudioSpectrum? spectrum)
    {
        lock (_sync)
        {
            spectrum = _latest?.Clone();
            return spectrum is not null;
        }
    }

    /// <summary>返回包含指定频率所在 FFT bin 的频段下标；映射不到时返回 false。</summary>
    public bool TryGetBandForFrequency(double frequency, out int bandIndex)
    {
        lock (_sync)
        {
            if (_bandCount <= 0 || _bandBinEdges.Length < 2)
            {
                bandIndex = -1;
                return false;
            }

            int bin = FrequencyToBin(frequency, _fftSize, _sampleRate);
            for (int i = 0; i < _bandCount; i++)
            {
                if (bin >= _bandBinEdges[i] && bin < _bandBinEdges[i + 1])
                {
                    bandIndex = i;
                    return true;
                }
            }
        }

        bandIndex = -1;
        return false;
    }

    private void RebuildWindowLocked()
    {
        int size = _fftSize;
        _window = new double[size];
        _real = new double[size];
        _imaginary = new double[size];
        _magnitudes = new double[size / 2];
        _windowSum = 0.0;
        for (int i = 0; i < size; i++)
        {
            double value = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (size - 1)));
            _window[i] = value;
            _windowSum += value;
        }
    }

    /// <summary>
    /// 在 bin 边界上重建频段：把 [MinFrequency, MaxFrequency] 按对数/线性分布映射到 FFT bin 区间，
    /// 再强制相邻边界至少相差 1 个 bin；可用 bin 不足时减少实际频段数。
    /// </summary>
    private void RebuildBandLayoutLocked()
    {
        int half = _fftSize / 2;
        int maxBin = Math.Max(1, half - 1);
        double binWidth = (double)_sampleRate / _fftSize;
        double maxUsableHz = maxBin * binWidth;

        double minHz = _minFrequency;
        double maxHz = Math.Min(_maxFrequency, maxUsableHz);
        if (maxHz <= minHz)
        {
            maxHz = Math.Max(minHz, maxUsableHz);
        }

        int firstBin = (int)Math.Ceiling(minHz / binWidth);
        firstBin = Math.Clamp(firstBin, 1, maxBin);
        int lastBin = (int)Math.Floor(maxHz / binWidth);
        lastBin = Math.Clamp(lastBin, firstBin, maxBin);

        int availableBins = Math.Max(1, lastBin - firstBin + 1);
        int bands = Math.Clamp(_requestedBandCount, MinBandCount, MaxBandCount);
        if (bands > availableBins)
        {
            bands = availableBins;
        }

        var edges = new int[bands + 1];
        edges[0] = firstBin;
        edges[bands] = lastBin + 1;

        double safeMin = Math.Max(minHz, 1e-6);
        double safeMax = Math.Max(maxHz, safeMin + 1e-6);
        double logSpan = Math.Log(safeMax / safeMin);

        for (int i = 1; i < bands; i++)
        {
            double fraction = (double)i / bands;
            double frequency = _scale == SpectrumScale.Logarithmic
                ? Math.Exp(Math.Log(safeMin) + (logSpan * fraction))
                : minHz + ((maxHz - minHz) * fraction);

            double z = frequency / binWidth;
            int lower = edges[i - 1] + 1;
            int upper = lastBin + 1 - (bands - i);
            int value = (int)Math.Round(z);
            if (value < lower)
            {
                value = lower;
            }

            if (value > upper)
            {
                value = upper;
            }

            edges[i] = value;
        }

        _bandCount = bands;
        _bandBinEdges = edges;
        if (_bands.Length != bands)
        {
            _bands = new float[bands];
        }
        else
        {
            Array.Clear(_bands, 0, _bands.Length);
        }

        Array.Clear(_bassHistory, 0, _bassHistory.Length);
        _bassHistoryIndex = 0;
        _bassHistoryCount = 0;
        _lastBeatSeconds = -10;
        _latest = null;
    }

    /// <summary>底噪历史按时间算：帧率越高（采样率越高/FFT 越小），每格跨的帧数越多，保证窗口≈2.7s。</summary>
    private void UpdateFloorStrideLocked()
    {
        double hopSeconds = _hopSize / (double)Math.Max(1, _sampleRate);
        double frames = FloorWindowSeconds / Math.Max(1e-6, hopSeconds);
        _floorStride = Math.Max(1, (int)Math.Round(frames / FloorHistoryLength));
    }

    private void UpdateSmoothingLocked()
    {
        double hopMs = _hopSize / (double)_sampleRate * 1000.0;
        _attackCoefficient = TimeConstantToCoefficient(_attackMs, hopMs);
        _releaseCoefficient = TimeConstantToCoefficient(_releaseMs, hopMs);
    }

    private static double TimeConstantToCoefficient(double timeConstantMs, double hopMs)
    {
        if (timeConstantMs <= 0.0001 || hopMs <= 0.0)
        {
            return 1.0;
        }

        double coefficient = 1.0 - Math.Exp(-hopMs / timeConstantMs);
        return Math.Clamp(coefficient, 0.0, 1.0);
    }

    private AudioSpectrum AnalyzeLocked()
    {
        int fftSize = _fftSize;
        long start = _totalSamples - fftSize;
        double sumSquares = 0;

        for (int i = 0; i < fftSize; i++)
        {
            double sample = _ring[(start + i) & RingMask];
            sumSquares += sample * sample;
            _real[i] = sample * _window[i];
            _imaginary[i] = 0;
        }

        Fft.Transform(_real, _imaginary);

        int half = fftSize / 2;
        for (int bin = 0; bin < half; bin++)
        {
            double magnitude = Math.Sqrt((_real[bin] * _real[bin]) + (_imaginary[bin] * _imaginary[bin]));
            _magnitudes[bin] = magnitude * 2.0 / _windowSum;
        }

        bool pushFloor = ++_floorTick >= _floorStride;
        if (pushFloor)
        {
            _floorTick = 0;
        }

        for (int band = 0; band < _bandCount; band++)
        {
            int binLow = Math.Clamp(_bandBinEdges[band], 1, half - 1);
            int binHigh = Math.Clamp(_bandBinEdges[band + 1] - 1, binLow, half - 1);

            double sum = 0;
            int count = 0;
            for (int bin = binLow; bin <= binHigh; bin++)
            {
                sum += _magnitudes[bin];
                count++;
            }

            double amplitude = count > 0 ? sum / count : 0;
            double decibels = 20.0 * Math.Log10(amplitude + 1e-7);

            /* 频谱用最初的原始映射：-72..-12 dB 线性映射到 0..1，不做底噪/门限处理 */
            double target = Math.Clamp((decibels + 72.0) / 60.0, 0.0, 1.0);
            double previous = _bands[band];
            double coefficient = target > previous ? _attackCoefficient : _releaseCoefficient;
            _bands[band] = (float)(previous + ((target - previous) * coefficient));
        }

        _agcInit = true;

        double rms = Math.Sqrt(sumSquares / fftSize);
        double rmsDecibels = 20.0 * Math.Log10(rms + 1e-7);

        double level = Math.Clamp((rmsDecibels + 60.0) / 60.0, 0.0, 1.0);

        // 总电平：5 秒滑动平均当中值，实时电平相对中值居中（±10 dB 映射到 0..1）
        if (!_levelAvgInit)
        {
            _levelAvgDb = rmsDecibels;
            _levelAvgInit = true;
        }

        double hopSeconds = _hopSize / (double)Math.Max(1, _sampleRate);
        double levelAvgAlpha = 1.0 - Math.Exp(-hopSeconds / Math.Max(0.2, _levelAverageSeconds));
        _levelAvgDb += (rmsDecibels - _levelAvgDb) * levelAvgAlpha;

        double levelTarget = Math.Clamp(_levelReference + ((rmsDecibels - _levelAvgDb) / 20.0), 0.0, 1.0);
        double levelCoefficient = levelTarget > _suppressedLevel ? _attackCoefficient : _releaseCoefficient;
        _suppressedLevel += (levelTarget - _suppressedLevel) * levelCoefficient;

        int bassBands = Math.Min(6, _bandCount);
        double bass = 0;
        for (int i = 0; i < bassBands; i++)
        {
            bass += _bands[i];
        }

        if (bassBands > 0)
        {
            bass /= bassBands;
        }

        double historyAverage = bass;
        if (_bassHistoryCount > 8)
        {
            double sum = 0;
            for (int i = 0; i < _bassHistoryCount; i++)
            {
                sum += _bassHistory[i];
            }

            historyAverage = sum / _bassHistoryCount;
        }

        double now = _clock.Elapsed.TotalSeconds;
        bool beat = _bassHistoryCount > 8
                    && bass > 0.08
                    && bass > historyAverage * _beatThreshold
                    && now - _lastBeatSeconds > 0.22;

        if (beat)
        {
            _lastBeatSeconds = now;
        }

        _bassHistory[_bassHistoryIndex] = bass;
        _bassHistoryIndex = (_bassHistoryIndex + 1) % BassHistoryLength;
        if (_bassHistoryCount < BassHistoryLength)
        {
            _bassHistoryCount++;
        }

        _level = level;

        var spectrum = new AudioSpectrum(_bandCount)
        {
            Level = (float)level,
            Bass = (float)bass,
            Beat = beat,
            BeatStrength = historyAverage > 0.001 ? (float)(bass / historyAverage) : 0f,
        };

        _bands.CopyTo(spectrum.Bands, 0);
        return spectrum;
    }
}
