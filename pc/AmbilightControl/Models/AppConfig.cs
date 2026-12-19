namespace AmbilightControl.Models;

/// <summary>持久化配置，保存到 %APPDATA%\AmbilightControl\config.json。</summary>
public sealed class AppConfig
{
    public string SerialPort { get; set; } = string.Empty;

    public int BaudRate { get; set; } = 921600;

    /// <summary>断开后自动尝试重连。</summary>
    public bool AutoReconnect { get; set; } = true;

    /// <summary>无设备时模拟发送，便于界面预览。</summary>
    public bool SimulateWhenDisconnected { get; set; } = true;

    /// <summary>亮度倍率，1.0 为原始亮度。</summary>
    public double Brightness { get; set; } = 1.0;

    /// <summary>伽马校正，1.0 为不校正。</summary>
    public double Gamma { get; set; } = 1.0;

    /// <summary>功率上限百分比（5–100），100 为不限幅。按满功率 376 颗 × 60mA ≈ 22.6A 估算。</summary>
    public double PowerLimitPercent { get; set; } = 100.0;

    public int TargetFps { get; set; } = 60;

    public AmbilightMode Mode { get; set; } = AmbilightMode.Screen;

    /// <summary>帧间平滑系数，0 表示不平滑。</summary>
    public double Smoothing { get; set; } = 0.35;

    /// <summary>上下采样带厚度（占屏幕高度）。</summary>
    public double HorizontalBandRatio { get; set; } = 0.075;

    /// <summary>左右采样带厚度（占屏幕宽度）。</summary>
    public double VerticalBandRatio { get; set; } = 0.075;

    /// <summary>上下黑边跳过比例（占屏幕高度，0–0.30）：上带从这里开始，下带到这里结束，左右带也只取中间这段。</summary>
    public double BandInset { get; set; } = 0.0;

    /// <summary>混合模式：基础增益。</summary>
    public double MixedBaseGain { get; set; } = 0.7;

    /// <summary>混合模式：随总电平增加的增益。</summary>
    public double MixedLevelGain { get; set; } = 0.45;

    /// <summary>电平显示的参考值：最近多少秒的滑动平均（秒）。</summary>
    public double LevelAverageSeconds { get; set; } = 2.5;

    /// <summary>电平显示的参考点：平均值在 0–1 显示量程里的位置（0.5 居中）。</summary>
    public double LevelReference { get; set; } = 0.5;

    /// <summary>麦克风呼吸灯周期（秒）。</summary>
    public double BreathPeriodSeconds { get; set; } = 7.0;

    /// <summary>麦克风呼吸灯峰值亮度（0–1）。</summary>
    public double BreathPeak { get; set; } = 0.55;

    /// <summary>自动模式：画面变化强度超过该值就认为是“在放视频”（0–1，对上一帧的平均绝对差）。</summary>
    public double AutoVideoThreshold { get; set; } = 0.02;

    /// <summary>自动模式：回环电平（dBFS）超过该值就认为是“在放音乐”。</summary>
    public double AutoMusicThresholdDb { get; set; } = -40.0;

    public double SoundSensitivity { get; set; } = 1.0;

    public double BeatThreshold { get; set; } = 1.35;

    public bool BeatFlash { get; set; } = true;

    /// <summary>声音音源：系统输出回环 / 麦克风 / 混合。</summary>
    public AudioSourceKind AudioSource { get; set; } = AudioSourceKind.Loopback;

    /// <summary>回环设备 Id；空串表示跟随系统默认播放设备。</summary>
    public string AudioLoopbackDeviceId { get; set; } = string.Empty;

    /// <summary>录音设备 Id；空串表示自动选择（优先名称含 EM-01 的设备，否则默认录音设备）。</summary>
    public string AudioMicrophoneDeviceId { get; set; } = string.Empty;

    /// <summary>FFT 点数：512 / 1024 / 2048，修改立即生效。</summary>
    public int AudioFftSize { get; set; } = 2048;

    /// <summary>频谱最低频率（Hz），20–500。</summary>
    public double AudioMinFrequency { get; set; } = 40;

    /// <summary>频谱最高频率（Hz），1000–20000，且必须大于最低频率。</summary>
    public double AudioMaxFrequency { get; set; } = 16000;

    /// <summary>频段分布：Logarithmic（对数）/ Linear（线性）。</summary>
    public SpectrumScale AudioSpectrumScale { get; set; } = SpectrumScale.Logarithmic;

    /// <summary>频段数：16 / 32 / 64。</summary>
    public int AudioBandCount { get; set; } = 32;

    /// <summary>频谱上升平滑时间常数（ms），0 表示不平滑。</summary>
    public double AudioAttackMs { get; set; } = 30;

    /// <summary>频谱回落平滑时间常数（ms），0 表示不平滑。</summary>
    public double AudioReleaseMs { get; set; } = 120;

    /// <summary>页面参数预设：key = 页面 id，每页 5 个槽。</summary>
    public Dictionary<string, List<PresetEntry>> Presets { get; set; } = new();

    /// <summary>每页当前选中的预设下标。</summary>
    public Dictionary<string, int> PresetActive { get; set; } = new();

    /// <summary>每页默认预设下标。</summary>
    public Dictionary<string, int> PresetDefault { get; set; } = new();

    public bool MinimizeToTray { get; set; } = true;

    public bool StartMinimized { get; set; }

    /// <summary>把另一份配置逐项复制到当前实例（用于重新加载）。</summary>
    public void CopyFrom(AppConfig other)
    {
        SerialPort = other.SerialPort;
        BaudRate = other.BaudRate;
        AutoReconnect = other.AutoReconnect;
        SimulateWhenDisconnected = other.SimulateWhenDisconnected;
        Brightness = other.Brightness;
        Gamma = other.Gamma;
        PowerLimitPercent = other.PowerLimitPercent;
        TargetFps = other.TargetFps;
        Mode = other.Mode;
        Smoothing = other.Smoothing;
        HorizontalBandRatio = other.HorizontalBandRatio;
        VerticalBandRatio = other.VerticalBandRatio;
        BandInset = other.BandInset;
        MixedBaseGain = other.MixedBaseGain;
        MixedLevelGain = other.MixedLevelGain;
        LevelAverageSeconds = other.LevelAverageSeconds;
        LevelReference = other.LevelReference;
        BreathPeriodSeconds = other.BreathPeriodSeconds;
        BreathPeak = other.BreathPeak;
        AutoVideoThreshold = other.AutoVideoThreshold;
        AutoMusicThresholdDb = other.AutoMusicThresholdDb;
        SoundSensitivity = other.SoundSensitivity;
        BeatThreshold = other.BeatThreshold;
        BeatFlash = other.BeatFlash;
        AudioSource = other.AudioSource;
        AudioLoopbackDeviceId = other.AudioLoopbackDeviceId;
        AudioMicrophoneDeviceId = other.AudioMicrophoneDeviceId;
        AudioFftSize = other.AudioFftSize;
        AudioMinFrequency = other.AudioMinFrequency;
        AudioMaxFrequency = other.AudioMaxFrequency;
        AudioSpectrumScale = other.AudioSpectrumScale;
        AudioBandCount = other.AudioBandCount;
        AudioAttackMs = other.AudioAttackMs;
        AudioReleaseMs = other.AudioReleaseMs;
        Presets = other.Presets.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Select(p => new PresetEntry { Name = p.Name, Values = new Dictionary<string, double>(p.Values) }).ToList());
        PresetActive = new Dictionary<string, int>(other.PresetActive);
        PresetDefault = new Dictionary<string, int>(other.PresetDefault);

        MinimizeToTray = other.MinimizeToTray;
        StartMinimized = other.StartMinimized;
    }
}
