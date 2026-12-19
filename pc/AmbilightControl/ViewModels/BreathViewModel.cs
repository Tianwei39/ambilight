using AmbilightControl.Models;
using AmbilightControl.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmbilightControl.ViewModels;

/// <summary>呼吸灯页：安静时的呼吸灯参数。</summary>
public partial class BreathViewModel : ObservableObject
{
    private readonly AppHost _host;
    private bool _initializing = true;

    [ObservableProperty]
    private double _breathPeriodSeconds;

    [ObservableProperty]
    private double _breathPeak;

    [ObservableProperty]
    private string _modeText = string.Empty;

    [ObservableProperty]
    private bool _isCurrentMode;

    private bool _modeSync;

    public PresetViewModel Preset { get; }

    public BreathViewModel(AppHost host)
    {
        _host = host;
        _breathPeriodSeconds = host.Config.BreathPeriodSeconds;
        _breathPeak = host.Config.BreathPeak;
        _modeText = host.Config.Mode == AmbilightMode.Breath ? "当前模式" : "点击“启用此模式”";
        Preset = new PresetViewModel(host, "breath", CapturePreset, ApplyPreset);
        _initializing = false;
    }

    [RelayCommand]
    private void Enable()
    {
        _host.Config.Mode = AmbilightMode.Breath;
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
        bool active = _host.Config.Mode == AmbilightMode.Breath;
        ModeText = active ? "当前模式" : "";
        IsCurrentMode = active;
    }

    private Dictionary<string, double> CapturePreset() => new()
    {
        ["BreathPeriodSeconds"] = BreathPeriodSeconds,
        ["BreathPeak"] = BreathPeak,
    };

    private void ApplyPreset(Dictionary<string, double> values)
    {
        if (values.TryGetValue("BreathPeriodSeconds", out double p)) BreathPeriodSeconds = p;
        if (values.TryGetValue("BreathPeak", out double k)) BreathPeak = k;
    }

    partial void OnBreathPeriodSecondsChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.BreathPeriodSeconds = value;
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnBreathPeakChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.BreathPeak = value;
        _host.ScheduleSave();
        Preset?.Store();
    }
}
