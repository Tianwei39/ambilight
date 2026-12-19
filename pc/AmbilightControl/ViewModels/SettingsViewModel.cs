using System.Diagnostics;
using AmbilightControl.Models;
using AmbilightControl.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmbilightControl.ViewModels;

/// <summary>设置页：亮度/伽马、目标帧率、模式、行为开关与配置文件管理。</summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly AppHost _host;
    private bool _loading = true;

    [ObservableProperty]
    private double _brightness;

    [ObservableProperty]
    private double _gamma;

    [ObservableProperty]
    private double _powerLimitPercent = 100.0;

    [ObservableProperty]
    private int _selectedFps;

    [ObservableProperty]
    private bool _autoReconnect;

    [ObservableProperty]
    private bool _minimizeToTray;

    [ObservableProperty]
    private bool _startMinimized;

    [ObservableProperty]
    private string _notice = string.Empty;

    [ObservableProperty]
    private string _configPath = string.Empty;

    [ObservableProperty]
    private string _firmwarePath = string.Empty;

    [ObservableProperty]
    private string _upgradeStatus = "选择固件（.bin）后点“开始升级”";

    [ObservableProperty]
    private bool _isUpgrading;

    public SettingsViewModel(AppHost host)
    {
        _host = host;
        ConfigPath = host.ConfigPath;
        LoadFromConfig();
        _loading = false;
    }

    public IReadOnlyList<int> FpsOptions { get; } = new[] { 30, 60, 90, 120 };

    private void LoadFromConfig()
    {
        AppConfig config = _host.Config;
        Brightness = config.Brightness;
        Gamma = config.Gamma;
        PowerLimitPercent = Math.Clamp(config.PowerLimitPercent, 5.0, 100.0);
        SelectedFps = FpsOptions.Contains(config.TargetFps) ? config.TargetFps : 60;
        AutoReconnect = config.AutoReconnect;
        MinimizeToTray = config.MinimizeToTray;
        StartMinimized = config.StartMinimized;
    }



    partial void OnBrightnessChanged(double value)
    {
        if (_loading)
        {
            return;
        }

        _host.Config.Brightness = value;
        Persist("亮度");
    }

    partial void OnGammaChanged(double value)
    {
        if (_loading)
        {
            return;
        }

        _host.Config.Gamma = value;
        Persist("伽马");
    }

    partial void OnPowerLimitPercentChanged(double value)
    {
        if (_loading)
        {
            return;
        }

        _host.Config.PowerLimitPercent = value;
        Persist("功率上限");
    }

    partial void OnSelectedFpsChanged(int value)
    {
        if (_loading)
        {
            return;
        }

        _host.Config.TargetFps = value;
        Persist("目标帧率");
    }

    partial void OnAutoReconnectChanged(bool value)
    {
        if (_loading)
        {
            return;
        }

        _host.Config.AutoReconnect = value;
        Persist("自动重连");
    }

    partial void OnMinimizeToTrayChanged(bool value)
    {
        if (_loading)
        {
            return;
        }

        _host.Config.MinimizeToTray = value;
        Persist("最小化到托盘");
    }

    partial void OnStartMinimizedChanged(bool value)
    {
        if (_loading)
        {
            return;
        }

        _host.Config.StartMinimized = value;
        Persist("启动时最小化");
    }

    private void Persist(string description)
    {
        _host.ScheduleSave();
        Notice = description + "已更新";
    }

    [RelayCommand]
    private void SaveNow()
    {
        _host.SaveConfig();
        Notice = "已保存到 " + _host.ConfigPath;
    }

    [RelayCommand]
    private void ReloadConfig()
    {
        try
        {
            AppConfig loaded = _host.ConfigService.Load();
            _host.Config.CopyFrom(loaded);
            _host.ApplyConfigToServices();
            _loading = true;
            LoadFromConfig();
            _loading = false;
            Notice = "已从磁盘重新加载配置";
        }
        catch (Exception ex)
        {
            Notice = "重新加载失败：" + ex.Message;
        }
    }

    [RelayCommand]
    private void RestoreDefaults()
    {
        _host.Config.CopyFrom(new AppConfig());
        _host.SaveConfig();
        _host.ApplyConfigToServices();
        _loading = true;
        LoadFromConfig();
        _loading = false;
        Notice = "已恢复默认配置";
    }

    [RelayCommand]
    private void OpenConfigFolder()
    {
        try
        {
            Directory.CreateDirectory(_host.ConfigService.DirectoryPath);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "\"" + _host.ConfigService.DirectoryPath + "\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Notice = "打开配置目录失败：" + ex.Message;
        }
    }

    [RelayCommand]
    private void PickFirmware()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择固件文件",
            Filter = "固件文件 (*.bin)|*.bin|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog() == true)
        {
            FirmwarePath = dialog.FileName;
            UpgradeStatus = "已选择：" + dialog.FileName;
        }
    }

    private bool CanStartUpgrade() => !IsUpgrading;

    [RelayCommand(CanExecute = nameof(CanStartUpgrade))]
    private async Task StartUpgradeAsync()
    {
        if (string.IsNullOrWhiteSpace(FirmwarePath) || !File.Exists(FirmwarePath))
        {
            UpgradeStatus = "请先选择固件文件";
            return;
        }

        if (!_host.Serial.IsConnected)
        {
            UpgradeStatus = "串口未连接，请先到“连接”页连上 COM 口";
            return;
        }

        string port = _host.Serial.PortName;
        int baud = _host.Serial.BaudRate;
        bool wasRunning = _host.Engine.IsRunning;

        IsUpgrading = true;
        UpgradeStatus = "准备升级...";

        try
        {
            _host.Engine.Stop();

            var progress = new Progress<string>(message => UpgradeStatus = message);
            var service = new FirmwareUpgradeService(_host.Serial);
            FirmwareUpgradeService.UpgradeResult result = await service.UpgradeAsync(FirmwarePath, progress);

            UpgradeStatus = result.Message;
        }
        catch (Exception ex)
        {
            UpgradeStatus = "升级失败：" + ex.Message;
        }
        finally
        {
            try
            {
                if (!_host.Serial.IsConnected)
                {
                    _host.Serial.Open(port, baud);
                }
            }
            catch (Exception)
            {
                // 连接恢复失败留给自动重连
            }

            if (wasRunning)
            {
                _host.Engine.Start();
            }

            IsUpgrading = false;
        }
    }

    partial void OnIsUpgradingChanged(bool value)
    {
        StartUpgradeCommand.NotifyCanExecuteChanged();
    }
}
