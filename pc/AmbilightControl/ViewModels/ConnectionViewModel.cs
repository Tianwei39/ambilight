using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Threading;
using AmbilightControl.Services;
using AmbilightControl.Tools;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmbilightControl.ViewModels;

/// <summary>连接页：串口枚举、连接管理、链路统计与协议自检。</summary>
public partial class ConnectionViewModel : ObservableObject, IDisposable
{
    private static readonly Brush ConnectedBrush = new SolidColorBrush(Color.FromRgb(0x43, 0xD1, 0x7C));
    private static readonly Brush SimulatedBrush = new SolidColorBrush(Color.FromRgb(0xE8, 0xA3, 0x3D));
    private static readonly Brush DisconnectedBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x91, 0x99));

    private readonly AppHost _host;
    private readonly DispatcherTimer _refreshTimer;
    private bool _initializing = true;

    [ObservableProperty]
    private string _selectedPort = string.Empty;

    [ObservableProperty]
    private int _selectedBaudRate = 921600;

    [ObservableProperty]
    private bool _simulate = true;

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private string _statusText = "未连接";

    [ObservableProperty]
    private Brush _statusBrush = DisconnectedBrush;

    [ObservableProperty]
    private string _lastError = string.Empty;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private long _framesSent;

    [ObservableProperty]
    private long _simulatedFrames;

    [ObservableProperty]
    private long _errorCount;

    [ObservableProperty]
    private double _sendFps;

    [ObservableProperty]
    private string _trafficText = "0 B";

    [ObservableProperty]
    private string _selfTestOutput = string.Empty;

    [ObservableProperty]
    private bool _hasSelfTestOutput;

    [ObservableProperty]
    private string _notice = string.Empty;

    public ConnectionViewModel(AppHost host)
    {
        _host = host;
        SelectedBaudRate = host.Config.BaudRate;
        Simulate = host.Config.SimulateWhenDisconnected;

        RefreshPorts();
        if (!string.IsNullOrEmpty(host.Config.SerialPort) && Ports.Contains(host.Config.SerialPort))
        {
            SelectedPort = host.Config.SerialPort;
        }

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _refreshTimer.Tick += (_, _) => RefreshStats();
        _refreshTimer.Start();

        _initializing = false;
        RefreshStats();
    }

    public ObservableCollection<string> Ports { get; } = new();

    public IReadOnlyList<int> BaudRates { get; } = new[] { 921600, 460800, 230400, 115200 };

    /// <summary>配置重新加载后同步界面状态。</summary>
    public void SyncFromConfig()
    {
        _initializing = true;
        Simulate = _host.Config.SimulateWhenDisconnected;
        SelectedBaudRate = _host.Config.BaudRate;
        _initializing = false;
        RefreshStats();
    }

    public void RefreshPorts()
    {
        IReadOnlyList<string> available = SerialService.GetAvailablePorts();
        if (Ports.SequenceEqual(available, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        string? previous = SelectedPort;
        Ports.Clear();
        foreach (string port in available)
        {
            Ports.Add(port);
        }

        if (previous is not null && Ports.Contains(previous))
        {
            SelectedPort = previous;
        }
        else
        {
            SelectedPort = Ports.FirstOrDefault() ?? string.Empty;
        }

        ConnectCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private void Connect()
    {
        if (string.IsNullOrWhiteSpace(SelectedPort))
        {
            Notice = "没有可用串口，请检查 USB 连接后刷新。";
            return;
        }

        _host.Config.SerialPort = SelectedPort;
        _host.Config.BaudRate = SelectedBaudRate;
        _host.SaveConfig();

        if (_host.Serial.Open(SelectedPort, SelectedBaudRate))
        {
            _host.AutoReconnectPaused = false;
            Notice = $"已连接 {SelectedPort} · {SelectedBaudRate} bps";
        }
        else
        {
            Notice = _host.Serial.LastError ?? "连接失败";
        }

        RefreshStats();
        _host.Main.Refresh();
    }

    private bool CanConnect() => !IsConnected && !string.IsNullOrWhiteSpace(SelectedPort);

    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private void Disconnect()
    {
        _host.AutoReconnectPaused = true;
        _host.Serial.Close();
        Notice = "已断开串口";
        RefreshStats();
        _host.Main.Refresh();
    }

    private bool CanDisconnect() => IsConnected;

    [RelayCommand]
    private void RefreshPortList()
    {
        RefreshPorts();
        Notice = Ports.Count == 0 ? "未检测到串口，可打开“模拟发送”预览界面。" : $"检测到 {Ports.Count} 个串口";
    }

    [RelayCommand]
    private void RunSelfTest()
    {
        try
        {
            string path = ProtocolSelfTest.Run();
            SelfTestOutput = File.ReadAllText(path);
            Notice = "协议自检已执行，结果如下。";
        }
        catch (Exception ex)
        {
            SelfTestOutput = "自检执行失败：" + ex.Message;
        }
    }

    private void RefreshStats()
    {
        SerialService serial = _host.Serial;
        IsConnected = serial.IsConnected;
        FramesSent = serial.FramesSent;
        SimulatedFrames = serial.SimulatedFrames;
        ErrorCount = serial.ErrorCount;
        SendFps = serial.SendFps;
        TrafficText = FormatBytes(serial.BytesSent);

        if (IsConnected)
        {
            StatusText = $"已连接 {serial.PortName}";
            StatusBrush = ConnectedBrush;
        }
        else if (serial.SimulationEnabled)
        {
            StatusText = "模拟运行 · 未连接设备";
            StatusBrush = SimulatedBrush;
        }
        else
        {
            StatusText = "未连接";
            StatusBrush = DisconnectedBrush;
        }

        LastError = serial.LastError ?? string.Empty;
        HasError = LastError.Length > 0;

        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedPortChanged(string value) => ConnectCommand.NotifyCanExecuteChanged();

    partial void OnIsConnectedChanged(bool value)
    {
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
    }

    partial void OnSimulateChanged(bool value)
    {
        _host.Serial.SimulationEnabled = value;
        if (_initializing)
        {
            return;
        }

        _host.Config.SimulateWhenDisconnected = value;
        _host.SaveConfig();
        RefreshStats();
        _host.Main.Refresh();
    }

    partial void OnSelfTestOutputChanged(string value) => HasSelfTestOutput = value.Length > 0;

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes + " B";
        }

        if (bytes < 1024 * 1024)
        {
            return (bytes / 1024.0).ToString("F1") + " KB";
        }

        return (bytes / (1024.0 * 1024.0)).ToString("F2") + " MB";
    }

    public void Dispose() => _refreshTimer.Stop();
}
