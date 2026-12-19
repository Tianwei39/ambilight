using AmbilightControl.Models;
using System.Windows.Threading;
using AmbilightControl.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmbilightControl.ViewModels;

/// <summary>自动模式页：视频/音乐判定阈值。</summary>
public partial class AutoViewModel : ObservableObject
{
    private readonly AppHost _host;
    private bool _initializing = true;

    [ObservableProperty]
    private double _videoThreshold;

    [ObservableProperty]
    private double _musicThresholdDb;

    [ObservableProperty]
    private string _modeText = string.Empty;

    [ObservableProperty]
    private bool _isCurrentMode;

    private bool _modeSync;

    [ObservableProperty]
    private string _mediaText = "媒体状态：—";

    private readonly DispatcherTimer _timer;

    public PresetViewModel Preset { get; }

    public AutoViewModel(AppHost host)
    {
        _host = host;
        _videoThreshold = host.Config.AutoVideoThreshold;
        _musicThresholdDb = host.Config.AutoMusicThresholdDb;
        _modeText = host.Config.Mode == AmbilightMode.Auto ? "当前模式" : "点击“启用此模式”";
        Preset = new PresetViewModel(host, "auto", CapturePreset, ApplyPreset);
        _initializing = false;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => UpdateMediaText();
        _timer.Start();
        UpdateMediaText();
    }

    public void UpdateMediaText()
    {
        MediaSessionService media = _host.MediaSession;
        if (!media.Available)
        {
            MediaText = "系统媒体会话不可用（自动模式改用画面变化 / 回环电平阈值）";
        }
        else if (media.IsVideoPlaying)
        {
            MediaText = "正在播放视频：" + media.NowPlaying;
        }
        else if (media.IsMusicPlaying)
        {
            MediaText = "正在播放音乐：" + media.NowPlaying;
        }
        else
        {
            MediaText = "没有播放中的媒体";
        }
    }

    [RelayCommand]
    private void Enable()
    {
        _host.Config.Mode = AmbilightMode.Auto;
        _host.ScheduleSave();
        _host.Main.Refresh();
        UpdateModeText();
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
            if (value)
            {
                Enable();
            }

            UpdateModeText();
        }
        finally
        {
            _modeSync = false;
        }
    }

    public void UpdateModeText()
    {
        bool active = _host.Config.Mode == AmbilightMode.Auto;
        ModeText = active ? "当前模式" : "";
        IsCurrentMode = active;
    }

    private Dictionary<string, double> CapturePreset() => new()
    {
        ["VideoThreshold"] = VideoThreshold,
        ["MusicThresholdDb"] = MusicThresholdDb,
    };

    private void ApplyPreset(Dictionary<string, double> values)
    {
        if (values.TryGetValue("VideoThreshold", out double v)) VideoThreshold = v;
        if (values.TryGetValue("MusicThresholdDb", out double m)) MusicThresholdDb = m;
    }

    partial void OnVideoThresholdChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.AutoVideoThreshold = value;
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnMusicThresholdDbChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.AutoMusicThresholdDb = value;
        _host.ScheduleSave();
        Preset?.Store();
    }
}
