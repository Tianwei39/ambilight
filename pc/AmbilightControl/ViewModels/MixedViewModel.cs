using AmbilightControl.Models;
using AmbilightControl.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmbilightControl.ViewModels;

/// <summary>混合模式页：屏幕取色 × 声音增益。</summary>
public partial class MixedViewModel : ObservableObject
{
    private readonly AppHost _host;
    private bool _initializing = true;

    [ObservableProperty]
    private double _baseGain;

    [ObservableProperty]
    private double _levelGain;

    [ObservableProperty]
    private string _modeText = string.Empty;

    [ObservableProperty]
    private bool _isCurrentMode;

    private bool _modeSync;

    public PresetViewModel Preset { get; }

    public MixedViewModel(AppHost host)
    {
        _host = host;
        _baseGain = host.Config.MixedBaseGain;
        _levelGain = host.Config.MixedLevelGain;
        _modeText = host.Config.Mode == AmbilightMode.Mixed ? "当前模式" : "点击“启用此模式”";
        Preset = new PresetViewModel(host, "mixed", CapturePreset, ApplyPreset);
        _initializing = false;
    }

    [RelayCommand]
    private void Enable()
    {
        _host.Config.Mode = AmbilightMode.Mixed;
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
        bool active = _host.Config.Mode == AmbilightMode.Mixed;
        ModeText = active ? "当前模式" : "";
        IsCurrentMode = active;
    }

    private Dictionary<string, double> CapturePreset() => new()
    {
        ["BaseGain"] = BaseGain,
        ["LevelGain"] = LevelGain,
    };

    private void ApplyPreset(Dictionary<string, double> values)
    {
        if (values.TryGetValue("BaseGain", out double b)) BaseGain = b;
        if (values.TryGetValue("LevelGain", out double l)) LevelGain = l;
    }

    partial void OnBaseGainChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.MixedBaseGain = value;
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnLevelGainChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.MixedLevelGain = value;
        _host.ScheduleSave();
        Preset?.Store();
    }
}
