using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AmbilightControl.Models;
using AmbilightControl.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmbilightControl.ViewModels;

/// <summary>屏幕页：DXGI 取色状态、采样带参数与实时预览。</summary>
public partial class ScreenViewModel : ObservableObject, IDisposable
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _renderTimer;
    private readonly WriteableBitmap _previewBitmap;
    private readonly byte[] _previewBuffer = new byte[LedSampler.SampleWidth * LedSampler.SampleHeight * 4];

    private static readonly Brush ActiveBrush = CreateFrozenBrush(0x43, 0xD1, 0x7C);
    private static readonly Brush IdleBrush = CreateFrozenBrush(0x8A, 0x91, 0x99);

    private ColorFrame? _pendingFrame;
    private bool _initializing = true;

    [ObservableProperty]
    private ColorFrame? _previewFrame;

    [ObservableProperty]
    private ImageSource? _previewImage;

    [ObservableProperty]
    private string _captureStatus = "正在启动桌面复制…";

    [ObservableProperty]
    private bool _isCapturing;

    [ObservableProperty]
    private Brush _statusBrush = IdleBrush;

    [ObservableProperty]
    private string _resolutionText = "—";

    [ObservableProperty]
    private double _captureFps;

    [ObservableProperty]
    private double _horizontalBandRatio;

    [ObservableProperty]
    private double _verticalBandRatio;

    [ObservableProperty]
    private double _bandInset;

    [ObservableProperty]
    private double _smoothing;

    [ObservableProperty]
    private bool _showSampling = true;

    [ObservableProperty]
    private bool _hasFrame;

    [ObservableProperty]
    private string _ledSummary = "CH_A 188 · CH_B 188";

    public PresetViewModel Preset { get; }

    public ScreenViewModel(AppHost host)
    {
        _host = host;
        _previewBitmap = new WriteableBitmap(
            LedSampler.SampleWidth,
            LedSampler.SampleHeight,
            96,
            96,
            PixelFormats.Bgra32,
            null);
        _previewImage = _previewBitmap;

        _horizontalBandRatio = host.Config.HorizontalBandRatio;
        _verticalBandRatio = host.Config.VerticalBandRatio;
        _bandInset = host.Config.BandInset;
        _smoothing = host.Config.Smoothing;
        Preset = new PresetViewModel(host, "screen", CapturePreset, ApplyPreset);
        host.Capture.HorizontalBandRatio = _horizontalBandRatio;
        host.Capture.VerticalBandRatio = _verticalBandRatio;
        host.Capture.BandInset = _bandInset;
        host.Capture.FrameReady += OnFrameReady;

        _renderTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(40),
        };
        _renderTimer.Tick += (_, _) => RenderTick();

        _initializing = false;
        RenderTick();
    }

    [ObservableProperty]
    private bool _isCurrentMode;

    private bool _modeSync;

    public void SyncModeState() => IsCurrentMode = _host.Config.Mode == AmbilightMode.Screen;

    public void Activate()
    {
        SyncModeState();
        _renderTimer.Start();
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
                _host.Config.Mode = AmbilightMode.Screen;
                _host.ScheduleSave();
                _host.Main.Refresh();
            }

            IsCurrentMode = _host.Config.Mode == AmbilightMode.Screen;
        }
        finally
        {
            _modeSync = false;
        }
    }

    /// <summary>配置重新加载后同步参数。</summary>
    public void SyncFromConfig()
    {
        _initializing = true;
        HorizontalBandRatio = _host.Config.HorizontalBandRatio;
        VerticalBandRatio = _host.Config.VerticalBandRatio;
        BandInset = _host.Config.BandInset;
        Smoothing = _host.Config.Smoothing;
        _initializing = false;
        _host.Capture.HorizontalBandRatio = HorizontalBandRatio;
        _host.Capture.VerticalBandRatio = VerticalBandRatio;
        _host.Capture.BandInset = BandInset;
    }

    public void Deactivate() => _renderTimer.Stop();

    private void OnFrameReady(object? sender, ScreenFrameEventArgs e)
        => Interlocked.Exchange(ref _pendingFrame, e.Frame);

    private void RenderTick()
    {
        ScreenCaptureService capture = _host.Capture;
        ColorFrame? frame = Interlocked.Exchange(ref _pendingFrame, null);

        if (frame is not null)
        {
            PreviewFrame = frame;
            HasFrame = true;
        }

        if (capture.TryCopyPreview(_previewBuffer))
        {
            _previewBitmap.WritePixels(
                new System.Windows.Int32Rect(0, 0, LedSampler.SampleWidth, LedSampler.SampleHeight),
                _previewBuffer,
                LedSampler.SampleWidth * 4,
                0);
        }

        IsCapturing = capture.IsRunning && capture.HasFrame;
        StatusBrush = IsCapturing ? ActiveBrush : IdleBrush;
        CaptureFps = capture.CaptureFps;
        CaptureStatus = capture.Status;
        ResolutionText = capture.DesktopWidth > 0
            ? $"{capture.DesktopWidth} × {capture.DesktopHeight}"
            : "—";
    }

    private Dictionary<string, double> CapturePreset() => new()
    {
        ["HorizontalBandRatio"] = HorizontalBandRatio,
        ["VerticalBandRatio"] = VerticalBandRatio,
        ["BandInset"] = BandInset,
        ["Smoothing"] = Smoothing,
    };

    private void ApplyPreset(Dictionary<string, double> values)
    {
        if (values.TryGetValue("HorizontalBandRatio", out double h)) HorizontalBandRatio = h;
        if (values.TryGetValue("VerticalBandRatio", out double v)) VerticalBandRatio = v;
        if (values.TryGetValue("BandInset", out double inset)) BandInset = inset;
        if (values.TryGetValue("Smoothing", out double smooth)) Smoothing = smooth;
    }

    partial void OnHorizontalBandRatioChanged(double value)
    {
        _host.Capture.HorizontalBandRatio = value;
        if (_initializing)
        {
            return;
        }

        _host.Config.HorizontalBandRatio = value;
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnVerticalBandRatioChanged(double value)
    {
        _host.Capture.VerticalBandRatio = value;
        if (_initializing)
        {
            return;
        }

        _host.Config.VerticalBandRatio = value;
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnBandInsetChanged(double value)
    {
        _host.Capture.BandInset = value;
        if (_initializing)
        {
            return;
        }

        _host.Config.BandInset = value;
        _host.ScheduleSave();
        Preset?.Store();
    }

    partial void OnSmoothingChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        _host.Config.Smoothing = value;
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
        _renderTimer.Stop();
        _host.Capture.FrameReady -= OnFrameReady;
    }
}
