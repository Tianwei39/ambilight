using System.Diagnostics;
using System.Runtime.InteropServices;
using AmbilightControl.Models;
using AmbilightControl.Services;

namespace AmbilightControl.Services;

/// <summary>
/// 出帧引擎：按目标帧率合成两路颜色，应用平滑/亮度/伽马后交给串口，并节流回调 UI 预览。
/// 屏幕、声音、混合三种模式都在这里汇总。
/// </summary>
public sealed class AmbilightEngine : IDisposable
{
    private const int PreviewIntervalMs = 33;

    private readonly AppHost _host;
    private readonly object _sync = new();
    private readonly ColorFrame _compose = new();
    private readonly ColorFrame _output = new();
    private readonly ColorFrame _previous = new();
    private readonly byte[] _lut = new byte[256];
    private readonly double[] _lutFloat = new double[256];
    private readonly Stopwatch _fpsClock = Stopwatch.StartNew();
    private readonly Stopwatch _previewClock = Stopwatch.StartNew();

    private CancellationTokenSource? _cancellation;
    private Thread? _thread;
    private volatile bool _running;
    private ColorFrame? _latestScreen;
    private long _fpsFrames;
    private double _outputFps;
    private double _lutBrightness = double.NaN;
    private double _lutGamma = double.NaN;
    private bool _hasOutput;
    private double _phase;
    private readonly Stopwatch _breathClock = Stopwatch.StartNew();
    private bool _breathing;
    private readonly double[] _breathFrac = new double[3];
    private readonly byte[] _breathOut = new byte[3];
    private AmbilightMode _autoMode = AmbilightMode.Screen;
    private AmbilightMode _autoPending = AmbilightMode.Screen;
    private int _autoHold;

    public AmbilightEngine(AppHost host)
    {
        _host = host;
    }

    /// <summary>预览帧（约 30fps），在引擎线程触发。</summary>
    public event EventHandler<ColorFrame>? PreviewUpdated;

    public bool IsRunning => _running;

    public double OutputFps
    {
        get
        {
            lock (_sync)
            {
                return _outputFps;
            }
        }
    }

    public void Start()
    {
        if (_running)
        {
            return;
        }

        _host.Capture.FrameReady += OnScreenFrame;
        _host.Capture.Start();

        _cancellation = new CancellationTokenSource();
        _running = true;
        _hasOutput = false;
        _fpsClock.Restart();
        _previewClock.Restart();

        TimePeriod(1);
        _thread = new Thread(RunLoop)
        {
            IsBackground = true,
            Name = "Ambilight Frame Engine",
        };
        _thread.Start();
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _cancellation?.Cancel();
        _thread?.Join(2500);
        _thread = null;
        _cancellation?.Dispose();
        _cancellation = null;
        _host.Capture.FrameReady -= OnScreenFrame;
        _host.Capture.Stop();
        TimePeriod(0);
    }

    private void OnScreenFrame(object? sender, ScreenFrameEventArgs e)
    {
        lock (_sync)
        {
            _latestScreen = e.Frame;
        }
    }

    private void RunLoop()
    {
        CancellationToken token = _cancellation?.Token ?? CancellationToken.None;
        long next = Stopwatch.GetTimestamp();

        while (!token.IsCancellationRequested)
        {
            int targetFps = Math.Clamp(_host.Config.TargetFps, 5, 120);
            long period = Math.Max(1, Stopwatch.Frequency / targetFps);
            long now = Stopwatch.GetTimestamp();
            long remaining = next - now;

            if (remaining > 0)
            {
                double remainingMs = remaining * 1000.0 / Stopwatch.Frequency;
                if (remainingMs > 2.0)
                {
                    Thread.Sleep((int)(remainingMs - 1.5));
                }
                else
                {
                    Thread.SpinWait(120);
                }

                continue;
            }

            RenderOnce();
            next += period;
            if (next < now)
            {
                next = now + period;
            }
        }
    }

    private void RenderOnce()
    {
        AppConfig config = _host.Config;
        _breathing = false;
        AudioSpectrum? spectrum = Compose(config);

        double smoothing = Math.Clamp(config.Smoothing, 0.0, 0.95);
        double alpha = _breathing ? 1.0 : 1.0 - smoothing;   /* 呼吸模式的逐帧抖动不能被平滑吃掉 */
        UpdateLut(config.Brightness * Math.Clamp(config.PowerLimitPercent, 5.0, 100.0) / 100.0, config.Gamma);

        byte[] outputA = _output.ChannelA;
        byte[] outputB = _output.ChannelB;
        byte[] composeA = _compose.ChannelA;
        byte[] composeB = _compose.ChannelB;

        if (_breathing)
        {
            /* 呼吸模式: 输出级误差扩散抖动 —— 小数亮度攒够 1 就跳一级，60 帧里均匀摊开 */
            for (int c = 0; c < 3; c++)
            {
                double acc = _breathFrac[c] + _lutFloat[composeA[c]];
                byte v = (byte)Math.Min(255, (int)acc);
                _breathFrac[c] = acc - v;
                _breathOut[c] = v;
            }

            for (int i = 0; i < composeA.Length; i += 3)
            {
                outputA[i] = _breathOut[0];
                outputA[i + 1] = _breathOut[1];
                outputA[i + 2] = _breathOut[2];
                outputB[i] = _breathOut[0];
                outputB[i + 1] = _breathOut[1];
                outputB[i + 2] = _breathOut[2];
            }
        }
        else if (!_hasOutput)
        {
            for (int i = 0; i < composeA.Length; i++)
            {
                outputA[i] = _lut[composeA[i]];
                outputB[i] = _lut[composeB[i]];
            }

            _hasOutput = true;
        }
        else
        {
            for (int i = 0; i < composeA.Length; i++)
            {
                int valueA = (int)Math.Round(_previous.ChannelA[i] + ((composeA[i] - _previous.ChannelA[i]) * alpha));
                int valueB = (int)Math.Round(_previous.ChannelB[i] + ((composeB[i] - _previous.ChannelB[i]) * alpha));
                outputA[i] = _lut[Math.Clamp(valueA, 0, 255)];
                outputB[i] = _lut[Math.Clamp(valueB, 0, 255)];
            }
        }

        _output.Sequence++;
        _previous.CopyFrom(_output);

        // T3：帧在这里交给串口发送（不含 SendFrame 内部的串口传输/协议耗时）。
        long handoffTimestamp = Stopwatch.GetTimestamp();
        if (!_host.LightsSilent)
        {
            _host.Serial.SendFrame(outputA, outputB);
        }

        RecordFrontEndLatency(spectrum, handoffTimestamp);

        CountOutputFrame();

        if (_previewClock.ElapsedMilliseconds >= PreviewIntervalMs)
        {
            _previewClock.Restart();
            PreviewUpdated?.Invoke(this, _output.Clone());
        }
    }

    private AudioSpectrum? Compose(AppConfig config)
    {
        // 自动模式：在放视频 → 屏幕取色；在放音乐 → 频谱；否则 → 麦克风总电平
        AmbilightMode mode = config.Mode == AmbilightMode.Auto ? ResolveAutoMode(config) : config.Mode;

        if (mode == AmbilightMode.Breath)
        {
            _breathing = true;
            LevelColorMapper.RenderBreath(_compose, _breathClock.Elapsed.TotalSeconds, config.Gamma, config.BreathPeriodSeconds, config.BreathPeak);
            return null;
        }

        if (mode == AmbilightMode.Microphone)
        {
            LevelColorMapper.Render(_host.Audio.SuppressedLevel, _compose);
            return null;
        }

        ColorFrame? screen;
        lock (_sync)
        {
            screen = _latestScreen;
        }

        AudioSpectrum? spectrum = null;
        if (mode is AmbilightMode.Sound or AmbilightMode.Mixed)
        {
            _host.Audio.TryGetSpectrum(out spectrum);
        }

        if (mode == AmbilightMode.Sound)
        {
            if (spectrum is not null)
            {
                SoundColorMapper.Render(spectrum, _compose, config.SoundSensitivity);
            }
            else
            {
                TestPattern.Render(_compose, _phase);
                _phase += 0.003;
            }

            return spectrum;
        }

        if (screen is null)
        {
            if (mode == AmbilightMode.Mixed && spectrum is not null)
            {
                SoundColorMapper.Render(spectrum, _compose, config.SoundSensitivity);
            }
            else
            {
                TestPattern.Render(_compose, _phase);
                _phase += 0.003;
            }

            return spectrum;
        }

        screen.ChannelA.CopyTo(_compose.ChannelA, 0);
        screen.ChannelB.CopyTo(_compose.ChannelB, 0);

        if (mode == AmbilightMode.Mixed)
        {
            double level = spectrum?.Level ?? 0.0;
            double beatBoost = spectrum?.Beat == true && config.BeatFlash ? 0.22 : 0.0;
            double gain = config.MixedBaseGain + (level * config.MixedLevelGain) + beatBoost;
            for (int i = 0; i < _compose.ChannelA.Length; i++)
            {
                _compose.ChannelA[i] = ColorMath.ToByte(Math.Clamp(_compose.ChannelA[i] / 255.0 * gain, 0.0, 1.0));
                _compose.ChannelB[i] = ColorMath.ToByte(Math.Clamp(_compose.ChannelB[i] / 255.0 * gain, 0.0, 1.0));
            }

            return spectrum;
        }

        return null;
    }

    /// <summary>自动模式判定：画面在动(视频) &gt; 回环有声音(音乐) &gt; 麦克风电平。</summary>
    private AmbilightMode ResolveAutoMode(AppConfig config)
    {
        double motion = _host.Capture.MotionScore;
        double audioDb = (_host.Audio.Level * 60.0) - 60.0;
        MediaSessionService media = _host.MediaSession;

        AmbilightMode target;
        if (media.IsVideoPlaying)
        {
            target = AmbilightMode.Screen;
        }
        else if (media.IsMusicPlaying)
        {
            target = AmbilightMode.Sound;
        }
        else if (motion > config.AutoVideoThreshold)
        {
            target = AmbilightMode.Screen;
        }
        else if (audioDb > config.AutoMusicThresholdDb)
        {
            target = AmbilightMode.Sound;
        }
        else
        {
            target = AmbilightMode.Microphone;
        }

        if (target == _autoMode)
        {
            _autoHold = 0;
            _autoPending = target;
        }
        else if (target != _autoPending)
        {
            _autoPending = target;
            _autoHold = 0;
        }
        else if (++_autoHold >= 30)
        {
            _autoMode = target;
            _autoHold = 0;
        }

        return _autoMode;
    }

    /// <summary>
    /// 记录前端软件延时：T2→T3（组帧/等待出帧时隙）与 T1→T3（总前端延时）。
    /// 只统计到“帧交给串口”为止；串口传输与固件开销不在 PC 测量范围内。
    /// 音频已停止、频谱过于陈旧时跳过，避免把过期数据算成延时。
    /// </summary>
    private void RecordFrontEndLatency(AudioSpectrum? spectrum, long handoffTimestamp)
    {
        if (spectrum is null || spectrum.CapturedTimestamp == 0 || spectrum.AnalyzedTimestamp == 0)
        {
            return;
        }

        if (spectrum.AnalyzedTimestamp > handoffTimestamp)
        {
            return;
        }

        double framingMs = Stopwatch.GetElapsedTime(spectrum.AnalyzedTimestamp, handoffTimestamp).TotalMilliseconds;
        if (framingMs > 500.0)
        {
            return;
        }

        double totalMs = Stopwatch.GetElapsedTime(spectrum.CapturedTimestamp, handoffTimestamp).TotalMilliseconds;
        _host.Latency.RecordFraming(framingMs);
        _host.Latency.RecordTotal(totalMs);
    }

    private void UpdateLut(double brightness, double gamma)
    {
        if (Math.Abs(brightness - _lutBrightness) < 0.0001 && Math.Abs(gamma - _lutGamma) < 0.0001)
        {
            return;
        }

        for (int i = 0; i < 256; i++)
        {
            _lut[i] = ColorMath.ApplyLevel((byte)i, brightness, gamma);
            _lutFloat[i] = ColorMath.ApplyLevelFloat((byte)i, brightness, gamma);
        }

        _lutBrightness = brightness;
        _lutGamma = gamma;
    }

    private void CountOutputFrame()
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
            _outputFps = frames / elapsed;
        }
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint period);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint period);

    private static void TimePeriod(uint milliseconds)
    {
        try
        {
            if (milliseconds > 0)
            {
                TimeBeginPeriod(milliseconds);
            }
            else
            {
                TimeEndPeriod(1);
            }
        }
        catch (DllNotFoundException)
        {
            // 非 Windows 环境忽略。
        }
    }

    public void Dispose() => Stop();
}
