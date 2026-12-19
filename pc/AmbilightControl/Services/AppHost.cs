using AmbilightControl.Models;
using AmbilightControl.ViewModels;

namespace AmbilightControl.Services;

/// <summary>应用级服务容器：配置、串口、屏幕采集、音频分析、出帧引擎与各页面 ViewModel。</summary>
public sealed class AppHost : IDisposable
{
    private Timer? _saveTimer;
    private Timer? _reconnectTimer;
    private bool _disposed;

    public AppHost()
    {
        ConfigService = new ConfigService();
        Config = ConfigService.Load();
        Serial = new SerialService { SimulationEnabled = Config.SimulateWhenDisconnected };
        Capture = new ScreenCaptureService
        {
            HorizontalBandRatio = Config.HorizontalBandRatio,
            VerticalBandRatio = Config.VerticalBandRatio,
            BandInset = Config.BandInset,
        };
        Latency = new LatencyTracker();
        Audio = new AudioAnalysisService(Latency)
        {
            BeatThreshold = Config.BeatThreshold,
            Source = Config.AudioSource,
            LoopbackDeviceId = Config.AudioLoopbackDeviceId,
            MicrophoneDeviceId = Config.AudioMicrophoneDeviceId,
            FftSize = Config.AudioFftSize,
        };
        Audio.ConfigureLevel(Config.LevelAverageSeconds, Config.LevelReference);
        Audio.ConfigureSpectrum(
            Config.AudioMinFrequency,
            Config.AudioMaxFrequency,
            Config.AudioSpectrumScale,
            Config.AudioBandCount,
            Config.AudioAttackMs,
            Config.AudioReleaseMs);
        MediaSession = new MediaSessionService();
        Presets = new PresetService(this);

        Engine = new AmbilightEngine(this);

        Main = new MainViewModel(this);
        Connection = new ConnectionViewModel(this);
        Screen = new ScreenViewModel(this);
        Sound = new SoundViewModel(this);
        Mixed = new MixedViewModel(this);
        Auto = new AutoViewModel(this);
        Breath = new BreathViewModel(this);
        Settings = new SettingsViewModel(this);
    }

    public ConfigService ConfigService { get; }

    public AppConfig Config { get; }

    public SerialService Serial { get; }

    public ScreenCaptureService Capture { get; }

    public AudioAnalysisService Audio { get; }

    /// <summary>页面参数预设。</summary>
    public PresetService Presets { get; }

    /// <summary>系统媒体播放状态（GSMTC）。</summary>
    public MediaSessionService MediaSession { get; }

    /// <summary>前端软件延时统计（T1 回调 → T2 FFT → T3 交给串口）。</summary>
    public LatencyTracker Latency { get; }

    public AmbilightEngine Engine { get; }

    public MainViewModel Main { get; }

    public ConnectionViewModel Connection { get; }

    public ScreenViewModel Screen { get; }

    public SoundViewModel Sound { get; }

    public MixedViewModel Mixed { get; }

    public AutoViewModel Auto { get; }

    public BreathViewModel Breath { get; }

    public SettingsViewModel Settings { get; }

    public string ConfigPath => ConfigService.ConfigPath;

    public bool IsRunning => Engine.IsRunning;

    /// <summary>托盘“退出”已确认，主窗口不再拦截关闭。</summary>
    public bool ExitRequested { get; set; }

    public void Start()
    {
        Audio.Start();
        MediaSession.Start();
        Engine.Start();
        _reconnectTimer ??= new Timer(_ => TryReconnect(), null, 3000, 3000);
    }

    private void TryReconnect()
    {
        if (!Config.AutoReconnect || Serial.IsConnected || string.IsNullOrWhiteSpace(Config.SerialPort))
        {
            return;
        }

        if (!SerialService.GetAvailablePorts().Contains(Config.SerialPort, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        Serial.Open(Config.SerialPort, Config.BaudRate);
    }

    /// <summary>把配置同步到各服务与页面（重新加载配置后调用）。</summary>
    public void ApplyConfigToServices()
    {
        Serial.SimulationEnabled = Config.SimulateWhenDisconnected;
        Capture.HorizontalBandRatio = Config.HorizontalBandRatio;
        Capture.VerticalBandRatio = Config.VerticalBandRatio;
        Capture.BandInset = Config.BandInset;
        Audio.BeatThreshold = Config.BeatThreshold;

        bool audioRoutingChanged = Audio.Source != Config.AudioSource
                                   || !string.Equals(Audio.LoopbackDeviceId, Config.AudioLoopbackDeviceId, StringComparison.Ordinal)
                                   || !string.Equals(Audio.MicrophoneDeviceId, Config.AudioMicrophoneDeviceId, StringComparison.Ordinal);
        bool fftSizeChanged = Audio.FftSize != Config.AudioFftSize;
        bool spectrumChanged = Math.Abs(Audio.MinFrequency - Config.AudioMinFrequency) > 0.001
                              || Math.Abs(Audio.MaxFrequency - Config.AudioMaxFrequency) > 0.001
                              || Audio.Scale != Config.AudioSpectrumScale
                              || Audio.RequestedBandCount != AudioSpectrumAnalyzer.NormalizeBandCount(Config.AudioBandCount)
                              || Math.Abs(Audio.AttackMs - Config.AudioAttackMs) > 0.001
                              || Math.Abs(Audio.ReleaseMs - Config.AudioReleaseMs) > 0.001;
        Audio.Source = Config.AudioSource;
        Audio.LoopbackDeviceId = Config.AudioLoopbackDeviceId;
        Audio.MicrophoneDeviceId = Config.AudioMicrophoneDeviceId;
        Audio.FftSize = Config.AudioFftSize;
        Audio.ConfigureLevel(Config.LevelAverageSeconds, Config.LevelReference);
        Audio.ConfigureSpectrum(
            Config.AudioMinFrequency,
            Config.AudioMaxFrequency,
            Config.AudioSpectrumScale,
            Config.AudioBandCount,
            Config.AudioAttackMs,
            Config.AudioReleaseMs);

        Connection.SyncFromConfig();
        Screen.SyncFromConfig();
        Sound.SyncFromConfig();
        Main.Refresh();

        if (audioRoutingChanged && Audio.IsRunning)
        {
            Latency.Reset();
            Audio.Restart();
        }
        else if (fftSizeChanged || spectrumChanged)
        {
            Latency.Reset();
        }
    }

    public void SaveConfig()
    {
        try
        {
            ConfigService.Save(Config);
        }
        catch (Exception)
        {
            // 配置保存失败不阻塞主流程。
        }
    }

    /// <summary>合并短时间内的多次修改，避免拖动滑块时频繁写盘。</summary>
    public void ScheduleSave()
    {
        _saveTimer ??= new Timer(_ => SaveConfig(), null, Timeout.Infinite, Timeout.Infinite);
        _saveTimer.Change(700, Timeout.Infinite);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _saveTimer?.Dispose();
        _reconnectTimer?.Dispose();
        Engine.Dispose();
        Sound.Dispose();
        Screen.Dispose();
        Connection.Dispose();
        Main.Dispose();
        Audio.Dispose();
        MediaSession.Dispose();
        Serial.Dispose();
        Capture.Dispose();
    }
}
