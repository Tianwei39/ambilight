using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Threading;
using AmbilightControl.Models;
using AmbilightControl.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmbilightControl.ViewModels;

/// <summary>声音页：音源/设备选择、频谱、电平、节拍与前端软件延时统计。</summary>
public partial class SoundViewModel : ObservableObject, IDisposable
{
    private static readonly Brush ActiveBrush = CreateFrozenBrush(0x43, 0xD1, 0x7C);
    private static readonly Brush IdleBrush = CreateFrozenBrush(0x8A, 0x91, 0x99);

    private readonly AppHost _host;
    private readonly DispatcherTimer _timer;
    private AudioSpectrum? _pending;
    private DateTime _beatUntil = DateTime.MinValue;
    private bool _initializing = true;

    [ObservableProperty]
    private float[] _spectrum = new float[AudioSpectrum.DefaultBandCount];

    [ObservableProperty]
    private double _level;

    [ObservableProperty]
    private string _levelText = "−∞ dB";

    [ObservableProperty]
    private bool _beatActive;

    [ObservableProperty]
    private string _beatText = "待机";

    [ObservableProperty]
    private string _status = "正在启动音频采集…";

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private Brush _statusBrush = IdleBrush;

    [ObservableProperty]
    private string _deviceText = "—";

    [ObservableProperty]
    private string _formatText = "—";

    [ObservableProperty]
    private string _fftText = "FFT 2048 点";

    [ObservableProperty]
    private int _fftSize = AudioSpectrumAnalyzer.DefaultFftSize;

    [ObservableProperty]
    private int _bandCount = AudioSpectrum.DefaultBandCount;

    [ObservableProperty]
    private double _binWidth = 23.4;

    [ObservableProperty]
    private string _scaleText = "LOG";

    [ObservableProperty]
    private string _spectrumHint = "—";

    [ObservableProperty]
    private double _sensitivity;

    [ObservableProperty]
    private double _beatThreshold;

    [ObservableProperty]
    private bool _beatFlash;

    /// <summary>声音页单选：频谱显示（Mode=Sound）。</summary>
    [ObservableProperty]
    private bool _spectrumDisplay;

    /// <summary>声音页单选：电平显示（Mode=Microphone，麦克风总电平竖条）。</summary>
    [ObservableProperty]
    private bool _levelDisplay;

    /// <summary>电平显示：滑动平均时长（秒）。</summary>
    [ObservableProperty]
    private double _levelAverageSeconds;

    /// <summary>电平显示：参考点（平均值在 0–1 量程里的位置）。</summary>
    [ObservableProperty]
    private double _levelReference;

    [ObservableProperty]
    private int _audioSourceIndex;

    [ObservableProperty]
    private AudioDeviceOption? _selectedLoopbackDevice;

    [ObservableProperty]
    private AudioDeviceOption? _selectedMicrophoneDevice;

    [ObservableProperty]
    private string _deviceHint = string.Empty;

    [ObservableProperty]
    private string _fftLatencyText = "—";

    [ObservableProperty]
    private string _framingLatencyText = "—";

    [ObservableProperty]
    private string _totalLatencyText = "—";

    [ObservableProperty]
    private int _selectedFftSize;

    [ObservableProperty]
    private string _fftWindowText = string.Empty;

    [ObservableProperty]
    private double _minFrequency;

    [ObservableProperty]
    private double _maxFrequency;

    [ObservableProperty]
    private int _selectedScaleIndex;

    [ObservableProperty]
    private int _selectedBandCount;

    [ObservableProperty]
    private double _attackMs;

    [ObservableProperty]
    private double _releaseMs;

    [ObservableProperty]
    private string _spectrumSummaryText = string.Empty;

    [ObservableProperty]
    private string _spectrumHintText = string.Empty;

    public SoundViewModel(AppHost host)
    {
        _host = host;
        _sensitivity = host.Config.SoundSensitivity;
        _beatThreshold = host.Config.BeatThreshold;
        _beatFlash = host.Config.BeatFlash;
        host.Audio.BeatThreshold = _beatThreshold;
        host.Audio.SpectrumUpdated += OnSpectrumUpdated;

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33),
        };
        _timer.Tick += (_, _) => RenderTick();

        _initializing = true;
        AppConfig config = host.Config;
        AudioSourceIndex = (int)host.Config.AudioSource;
        SelectedFftSize = AudioSpectrumAnalyzer.IsSupportedFftSize(config.AudioFftSize)
            ? config.AudioFftSize
            : AudioSpectrumAnalyzer.DefaultFftSize;
        MinFrequency = Math.Clamp(config.AudioMinFrequency, AudioSpectrumAnalyzer.MinMinFrequency, AudioSpectrumAnalyzer.MaxMinFrequency);
        MaxFrequency = Math.Clamp(config.AudioMaxFrequency, AudioSpectrumAnalyzer.MinMaxFrequency, AudioSpectrumAnalyzer.MaxMaxFrequency);
        if (MaxFrequency <= MinFrequency)
        {
            MaxFrequency = Math.Min(AudioSpectrumAnalyzer.MaxMaxFrequency, Math.Max(AudioSpectrumAnalyzer.MinMaxFrequency, MinFrequency + 1.0));
        }

        SelectedScaleIndex = config.AudioSpectrumScale == SpectrumScale.Linear ? 1 : 0;
        SelectedBandCount = BandCountOptions.Contains(config.AudioBandCount)
            ? config.AudioBandCount
            : AudioSpectrumAnalyzer.DefaultBandCount;
        AttackMs = Math.Clamp(config.AudioAttackMs, AudioSpectrumAnalyzer.MinAttackMs, AudioSpectrumAnalyzer.MaxAttackMs);
        ReleaseMs = Math.Clamp(config.AudioReleaseMs, AudioSpectrumAnalyzer.MinReleaseMs, AudioSpectrumAnalyzer.MaxReleaseMs);
        UpdateFftWindowText();
        UpdateSpectrumTexts();
        LoadDevices();
        Preset = new PresetViewModel(host, "sound", CapturePreset, ApplyPreset);
        SpectrumDisplay = host.Config.Mode == AmbilightMode.Sound;
        LevelDisplay = host.Config.Mode == AmbilightMode.Microphone;
        LevelAverageSeconds = host.Config.LevelAverageSeconds;
        LevelReference = host.Config.LevelReference;
        _initializing = false;
        RenderTick();
    }

    public PresetViewModel Preset { get; }

    public IReadOnlyList<string> AudioSourceOptions { get; } = new[]
    {
        "系统输出（回环）",
        "麦克风",
        "混合（回环 + 麦克风）",
    };

    public IReadOnlyList<int> FftOptions { get; } = new[] { 512, 1024, 2048 };

    public IReadOnlyList<string> ScaleOptions { get; } = new[] { "对数 (Log)", "线性 (Linear)" };

    public IReadOnlyList<int> BandCountOptions { get; } = new[] { 16, 32, 64 };

    public ObservableCollection<AudioDeviceOption> LoopbackDevices { get; } = new();

    public ObservableCollection<AudioDeviceOption> MicrophoneDevices { get; } = new();

    /// <summary>配置重新加载后同步参数。</summary>
    public void SyncFromConfig()
    {
        _initializing = true;
        Sensitivity = _host.Config.SoundSensitivity;
        BeatThreshold = _host.Config.BeatThreshold;
        BeatFlash = _host.Config.BeatFlash;
        SpectrumDisplay = _host.Config.Mode == AmbilightMode.Sound;
        LevelDisplay = _host.Config.Mode == AmbilightMode.Microphone;
        LevelAverageSeconds = _host.Config.LevelAverageSeconds;
        LevelReference = _host.Config.LevelReference;
        AudioSourceIndex = (int)_host.Config.AudioSource;
        LoadDevices();
        _initializing = false;
        _host.Audio.BeatThreshold = BeatThreshold;
        RenderTick();
    }

    [ObservableProperty]
    private bool _isCurrentMode;

    private bool _modeSync;

    public void SyncModeState()
    {
        _initializing = true;
        SpectrumDisplay = _host.Config.Mode == AmbilightMode.Sound;
        LevelDisplay = _host.Config.Mode == AmbilightMode.Microphone;
        _initializing = false;
        IsCurrentMode = _host.Config.Mode is AmbilightMode.Sound or AmbilightMode.Microphone;
    }

    public void Activate()
    {
        SyncModeState();
        _timer.Start();
        RefreshDevicesQuiet();
    }

    partial void OnIsCurrentModeChanged(bool value)
    {
        if (_modeSync)
        {
            return;
        }

        _modeSync = true;
        try
        {
            if (value && _host.Config.Mode != AmbilightMode.Microphone)
            {
                _host.Config.Mode = AmbilightMode.Sound;
                _host.ScheduleSave();
                _host.Main.Refresh();
            }

            IsCurrentMode = _host.Config.Mode is AmbilightMode.Sound or AmbilightMode.Microphone;
        }
        finally
        {
            _modeSync = false;
        }
    }

    public void Deactivate() => _timer.Stop();

    private void OnSpectrumUpdated(object? sender, AudioSpectrum spectrum)
        => Interlocked.Exchange(ref _pending, spectrum);

    private void RenderTick()
    {
        AudioSpectrum? spectrum = Interlocked.Exchange(ref _pending, null);
        if (spectrum is not null)
        {
            Spectrum = (float[])spectrum.Bands.Clone();
            Level = spectrum.Level;
            LevelText = spectrum.Level <= 0.001
                ? "−∞ dB"
                : $"{((spectrum.Level * 60.0) - 60.0):F1} dB";

            if (spectrum.Beat && BeatFlash)
            {
                _beatUntil = DateTime.UtcNow.AddMilliseconds(160);
            }
        }

        BeatActive = DateTime.UtcNow < _beatUntil;
        BeatText = BeatActive ? "检出" : "待机";
        IsActive = _host.Audio.IsRunning;
        StatusBrush = IsActive ? ActiveBrush : IdleBrush;
        Status = _host.Audio.Status;
        DeviceText = _host.Audio.DeviceName;

        int rate = _host.Audio.SampleRate;
        int fft = _host.Audio.FftSize;
        FftSize = fft;
        BandCount = _host.Audio.BandCount;
        BinWidth = _host.Audio.BinWidthHz;
        SpectrumScale spectrumScale = _host.Audio.Scale;
        ScaleText = spectrumScale == SpectrumScale.Linear ? "LIN" : "LOG";
        FormatText = rate > 0
            ? $"{rate / 1000.0:F1} kHz · {_host.Audio.Channels} ch"
            : "—";

        if (rate > 0)
        {
            double windowMs = fft / (double)rate * 1000.0;
            double updateMs = windowMs / 2.0;
            string scaleName = spectrumScale == SpectrumScale.Linear ? "线性" : "对数";
            FftText = $"{BandCount} 段 · {scaleName} · {SpectrumText.FormatRange(MinFrequency, MaxFrequency)} · FFT {fft}（窗长 {windowMs:F1} ms · 更新 {updateMs:F1} ms）· bin {BinWidth:F1} Hz";
        }
        else
        {
            FftText = $"{fft} 点 FFT";
        }

        SpectrumHint = SpectrumText.BuildHint(
            BandCount,
            _host.Audio.RequestedBandCount,
            MinFrequency,
            MaxFrequency,
            _host.Audio.EffectiveMinFrequency,
            _host.Audio.EffectiveMaxFrequency,
            _host.Audio.MaxUsableFrequency,
            BinWidth);

        LatencySnapshot latency = _host.Latency.Snapshot();
        FftLatencyText = FormatLatency(latency.Fft);
        FramingLatencyText = FormatLatency(latency.Framing);
        TotalLatencyText = FormatLatency(latency.Total);
    }

    private static string FormatLatency(LatencyStats stats)
        => stats.Count == 0
            ? "—"
            : $"均值 {stats.AverageMs:F2} ms · 峰值 {stats.MaxMs:F2} ms";

    private Dictionary<string, double> CapturePreset() => new()
    {
        ["SelectedFftSize"] = SelectedFftSize,
        ["MinFrequency"] = MinFrequency,
        ["MaxFrequency"] = MaxFrequency,
        ["SelectedScaleIndex"] = SelectedScaleIndex,
        ["SelectedBandCount"] = SelectedBandCount,
        ["AttackMs"] = AttackMs,
        ["ReleaseMs"] = ReleaseMs,
        ["Sensitivity"] = Sensitivity,
        ["BeatThreshold"] = BeatThreshold,
        ["BeatFlash"] = BeatFlash ? 1.0 : 0.0,
        ["LevelAverageSeconds"] = LevelAverageSeconds,
        ["LevelReference"] = LevelReference,
    };

    private void ApplyPreset(Dictionary<string, double> values)
    {
        if (values.TryGetValue("SelectedFftSize", out double fft)) SelectedFftSize = (int)fft;
        if (values.TryGetValue("MinFrequency", out double min)) MinFrequency = min;
        if (values.TryGetValue("MaxFrequency", out double max)) MaxFrequency = max;
        if (values.TryGetValue("SelectedScaleIndex", out double scale)) SelectedScaleIndex = (int)scale;
        if (values.TryGetValue("SelectedBandCount", out double bands)) SelectedBandCount = (int)bands;
        if (values.TryGetValue("AttackMs", out double attack)) AttackMs = attack;
        if (values.TryGetValue("ReleaseMs", out double release)) ReleaseMs = release;
        if (values.TryGetValue("Sensitivity", out double sens)) Sensitivity = sens;
        if (values.TryGetValue("BeatThreshold", out double beat)) BeatThreshold = beat;
        if (values.TryGetValue("BeatFlash", out double flash)) BeatFlash = flash > 0.5;
        if (values.TryGetValue("LevelAverageSeconds", out double levelAvg)) LevelAverageSeconds = levelAvg;
        if (values.TryGetValue("LevelReference", out double levelRef)) LevelReference = levelRef;
    }

    private void LoadDevices()
    {
        IReadOnlyList<AudioDeviceOption> playback = AudioDeviceService.GetPlaybackDevices(out string? playbackError);
        IReadOnlyList<AudioDeviceOption> recording = AudioDeviceService.GetRecordingDevices(out string? recordingError);

        RebuildDevices(
            LoopbackDevices,
            "默认播放设备（系统）",
            playback,
            _host.Config.AudioLoopbackDeviceId);
        RebuildDevices(
            MicrophoneDevices,
            "自动选择（优先 EM-01）",
            recording,
            _host.Config.AudioMicrophoneDeviceId);

        SelectedLoopbackDevice = FindDevice(LoopbackDevices, _host.Config.AudioLoopbackDeviceId);
        SelectedMicrophoneDevice = FindDevice(MicrophoneDevices, _host.Config.AudioMicrophoneDeviceId);

        string? error = playbackError ?? recordingError;
        DeviceHint = error is null
            ? $"可用设备：回环 {playback.Count} 个 · 录音 {recording.Count} 个"
            : "设备枚举失败：" + error;
    }

    private static void RebuildDevices(
        ObservableCollection<AudioDeviceOption> target,
        string defaultName,
        IReadOnlyList<AudioDeviceOption> devices,
        string selectedId)
    {
        target.Clear();
        target.Add(new AudioDeviceOption(string.Empty, defaultName));

        foreach (AudioDeviceOption device in devices)
        {
            target.Add(device);
        }

        if (!string.IsNullOrWhiteSpace(selectedId) && target.All(option => option.Id != selectedId))
        {
            target.Add(new AudioDeviceOption(selectedId, "已保存设备（当前不可用）"));
        }
    }

    private static AudioDeviceOption? FindDevice(ObservableCollection<AudioDeviceOption> devices, string selectedId)
    {
        if (string.IsNullOrWhiteSpace(selectedId))
        {
            return devices.FirstOrDefault();
        }

        return devices.FirstOrDefault(option => option.Id == selectedId) ?? devices.FirstOrDefault();
    }

    private void RefreshDevicesQuiet()
    {
        bool previous = _initializing;
        _initializing = true;
        LoadDevices();
        _initializing = previous;
    }

    private void RestartAudioInternal()
    {
        _host.Latency.Reset();
        _host.Audio.Restart();
        RenderTick();
    }

    [RelayCommand]
    private void RestartAudio() => RestartAudioInternal();

    [RelayCommand]
    private void RefreshDevices() => RefreshDevicesQuiet();

    [RelayCommand]
    private void ResetLatency()
    {
        _host.Latency.Reset();
        RenderTick();
    }

    partial void OnAudioSourceIndexChanged(int value)
    {
        if (_initializing)
        {
            return;
        }

        var source = (AudioSourceKind)Math.Clamp(value, 0, 2);
        _host.Config.AudioSource = source;
        _host.Audio.Source = source;
        _host.ScheduleSave();
        RestartAudioInternal();
    }

    partial void OnSelectedLoopbackDeviceChanged(AudioDeviceOption? value)
    {
        if (_initializing)
        {
            return;
        }

        string id = value?.Id ?? string.Empty;
        _host.Config.AudioLoopbackDeviceId = id;
        _host.Audio.LoopbackDeviceId = id;
        _host.ScheduleSave();
        RestartAudioInternal();
    }

    partial void OnSelectedMicrophoneDeviceChanged(AudioDeviceOption? value)
    {
        if (_initializing)
        {
            return;
        }

        string id = value?.Id ?? string.Empty;
        _host.Config.AudioMicrophoneDeviceId = id;
        _host.Audio.MicrophoneDeviceId = id;
        _host.ScheduleSave();
        RestartAudioInternal();
    }

    partial void OnSpectrumDisplayChanged(bool value)
    {
        if (_initializing)
        {
            return;
        }

        if (value)
        {
            _host.Config.Mode = AmbilightMode.Sound;
            _host.ScheduleSave();
            _host.Main.Refresh();
        }

        ResyncDisplaySwitches();
    }

    partial void OnLevelDisplayChanged(bool value)
    {
        if (_initializing)
        {
            return;
        }

        if (value)
        {
            _host.Config.Mode = AmbilightMode.Microphone;
            _host.ScheduleSave();
            _host.Main.Refresh();
        }

        ResyncDisplaySwitches();
    }

    private void ResyncDisplaySwitches()
    {
        bool previous = _initializing;
        _initializing = true;
        SpectrumDisplay = _host.Config.Mode == AmbilightMode.Sound;
        LevelDisplay = _host.Config.Mode == AmbilightMode.Microphone;
        _initializing = previous;
    }

    partial void OnLevelAverageSecondsChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.LevelAverageSeconds = value;
        _host.Audio.ConfigureLevel(value, LevelReference);
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnLevelReferenceChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.LevelReference = value;
        _host.Audio.ConfigureLevel(LevelAverageSeconds, value);
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnSensitivityChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.SoundSensitivity = value;
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnBeatThresholdChanged(double value)
    {
        _host.Audio.BeatThreshold = value;
        if (_initializing)
        {
            return;
        }

        _host.Config.BeatThreshold = value;
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnBeatFlashChanged(bool value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.BeatFlash = value;
        _host.ScheduleSave();
        Preset?.Store();
    }

    private static Brush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public void Dispose()
    {
        _timer.Stop();
        _host.Audio.SpectrumUpdated -= OnSpectrumUpdated;
    }

    /// <summary>页面重新显示时按当前实际采样率与频谱配置刷新说明。</summary>
    public void RefreshComputedText()
    {
        UpdateFftWindowText();
        UpdateSpectrumTexts();
    }

    private void UpdateFftWindowText()
    {
        int rate = _host.Audio.SampleRate > 0 ? _host.Audio.SampleRate : 48000;
        double windowMs = SelectedFftSize / (double)rate * 1000.0;
        double hopMs = windowMs / 2.0;
        FftWindowText = $"当前窗长 {windowMs:F1} ms @ {rate / 1000.0:F1} kHz，频谱更新间隔约 {hopMs:F1} ms（跳步 = 窗长一半）。";
    }

    private void UpdateSpectrumTexts()
    {
        int rate = _host.Audio.SampleRate > 0 ? _host.Audio.SampleRate : 48000;
        double binWidth = rate / (double)Math.Max(1, SelectedFftSize);
        string scaleName = SelectedScaleIndex == 1 ? "线性" : "对数";
        SpectrumSummaryText =
            $"{_host.Audio.BandCount} 段（配置 {SelectedBandCount} 段）· {scaleName} · {SpectrumText.FormatRange(MinFrequency, MaxFrequency)} · FFT {SelectedFftSize} · bin {binWidth:F1} Hz";
        SpectrumHintText = SpectrumText.BuildHint(
            _host.Audio.BandCount,
            _host.Audio.RequestedBandCount,
            MinFrequency,
            MaxFrequency,
            _host.Audio.EffectiveMinFrequency,
            _host.Audio.EffectiveMaxFrequency,
            _host.Audio.MaxUsableFrequency,
            binWidth);
    }

    private void ApplySpectrumSettings()
    {
        _host.Config.AudioMinFrequency = MinFrequency;
        _host.Config.AudioMaxFrequency = MaxFrequency;
        _host.Config.AudioSpectrumScale = SelectedScaleIndex == 1 ? SpectrumScale.Linear : SpectrumScale.Logarithmic;
        _host.Config.AudioBandCount = SelectedBandCount;
        _host.Config.AudioAttackMs = AttackMs;
        _host.Config.AudioReleaseMs = ReleaseMs;
        _host.Audio.ConfigureSpectrum(
            MinFrequency,
            MaxFrequency,
            _host.Config.AudioSpectrumScale,
            SelectedBandCount,
            AttackMs,
            ReleaseMs);
        _host.Latency.Reset();
        UpdateSpectrumTexts();
    }


    partial void OnSelectedFftSizeChanged(int value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.AudioFftSize = value;
        _host.Audio.FftSize = value;
        _host.Latency.Reset();
        UpdateFftWindowText();
        UpdateSpectrumTexts();
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnMinFrequencyChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        ApplySpectrumSettings();
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnMaxFrequencyChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        ApplySpectrumSettings();
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnSelectedScaleIndexChanged(int value)
    {
        if (_initializing)
        {
            return;
        }

        ApplySpectrumSettings();
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnSelectedBandCountChanged(int value)
    {
        if (_initializing)
        {
            return;
        }

        ApplySpectrumSettings();
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnAttackMsChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        ApplySpectrumSettings();
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnReleaseMsChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        ApplySpectrumSettings();
        _host.ScheduleSave();
        Preset?.Store();
    }
}
