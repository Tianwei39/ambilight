using System.Windows.Media;
using System.Windows.Threading;
using AmbilightControl.Models;
using AmbilightControl.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmbilightControl.ViewModels;

/// <summary>主窗口状态栏与全局状态。</summary>
public partial class MainViewModel : ObservableObject, IDisposable
{
    private static readonly Brush ConnectedBrush = CreateBrush(0x43, 0xD1, 0x7C);
    private static readonly Brush SimulatedBrush = CreateBrush(0xE8, 0xA3, 0x3D);
    private static readonly Brush DisconnectedBrush = CreateBrush(0x8A, 0x91, 0x99);
    private static readonly Brush ErrorBrush = CreateBrush(0xE5, 0x5A, 0x5A);

    private readonly AppHost _host;
    private readonly DispatcherTimer _timer;

    [ObservableProperty]
    private string _statusText = "未连接";

    [ObservableProperty]
    private Brush _statusBrush = DisconnectedBrush;

    [ObservableProperty]
    private string _modeText = "屏幕模式";

    [ObservableProperty]
    private string _frameText = "发送 0 fps";

    [ObservableProperty]
    private string _latencyText = "软件延时 —";

    [ObservableProperty]
    private bool _isRunning;

    /// <summary>关灯静默开关（状态栏）。</summary>
    [ObservableProperty]
    private bool _lightsOff;

    private bool _lightsSync;

    public MainViewModel(AppHost host)
    {
        _host = host;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400),
        };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Refresh();
    }

    partial void OnLightsOffChanged(bool value)
    {
        if (_lightsSync)
        {
            return;
        }

        _host.SetLightsSilent(value);
    }

    public void Refresh()
    {
        SerialService serial = _host.Serial;
        IsRunning = _host.Engine.IsRunning;

        if (LightsOff != _host.LightsSilent)
        {
            _lightsSync = true;
            LightsOff = _host.LightsSilent;
            _lightsSync = false;
        }

        if (serial.IsConnected)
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
            StatusText = string.IsNullOrEmpty(serial.LastError) ? "未连接" : "串口异常";
            StatusBrush = string.IsNullOrEmpty(serial.LastError) ? DisconnectedBrush : ErrorBrush;
        }

        ModeText = _host.Config.Mode switch
        {
            AmbilightMode.Screen => "屏幕模式",
            AmbilightMode.Sound => "声音模式",
            AmbilightMode.Mixed => "混合模式",
            AmbilightMode.Auto => "自动模式",
            AmbilightMode.Microphone => "电平显示",
            _ => "呼吸灯",
        };

        FrameText = $"发送 {serial.SendFps:F0} fps · {serial.FramesSent + serial.SimulatedFrames:N0} 帧";

        LatencyStats total = _host.Latency.Snapshot().Total;
        LatencyText = total.Count == 0
            ? "软件延时 —"
            : $"软件延时 {total.AverageMs:F1} ms";
    }

    private static Brush CreateBrush(byte r, byte g, byte b)
        => new SolidColorBrush(Color.FromRgb(r, g, b));

    public void Dispose() => _timer.Stop();
}
