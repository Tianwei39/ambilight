using AmbilightControl.Services;
using AmbilightControl.Tools;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace AmbilightControl;

/// <summary>
/// 应用入口：支持 --selftest / --simtest 无界面自检，正常启动时初始化 Fluent 深色主题、
/// 托盘图标与主窗口，并根据配置决定是否最小化启动。
/// </summary>
public partial class App : System.Windows.Application
{
    private AppHost? _host;
    private TrayIconService? _tray;

    /// <summary>--page 指定的启动页面（截图/调试用）。</summary>
    public static System.Type? StartupPageType { get; private set; }

    private static System.Type? MapStartupPage(string name) => name.Trim().ToLowerInvariant() switch
    {
        "connection" or "连接" => typeof(Views.ConnectionPage),
        "screen" or "屏幕" => typeof(Views.ScreenPage),
        "sound-spectrum" or "声音-频谱" => typeof(Views.SoundSpectrumPage),
        "sound-gain" or "声音-增益" => typeof(Views.SoundGainPage),
        "mixed" or "混合" => typeof(Views.MixedPage),
        "auto" or "自动" => typeof(Views.AutoPage),
        "breath" or "呼吸灯" => typeof(Views.BreathPage),
        "settings" or "设置" => typeof(Views.SettingsPage),
        _ => null,
    };

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length > 0)
        {
            string mode = e.Args[0].Trim().ToLowerInvariant();
            if (mode is "--selftest" or "-t")
            {
                ProtocolSelfTest.Run();
                Shutdown(0);
                return;
            }

            if (mode is "--simtest")
            {
                SimulationSelfTest.Run();
                Shutdown(0);
                return;
            }

            if (mode is "--page" && e.Args.Length > 1)
            {
                StartupPageType = MapStartupPage(e.Args[1]);
            }
        }

        // 所有滑块：鼠标停在上面滚轮按 SmallChange 走一格（并阻止页面跟着滚）。
        System.Windows.EventManager.RegisterClassHandler(
            typeof(System.Windows.Controls.Slider),
            System.Windows.UIElement.PreviewMouseWheelEvent,
            new System.Windows.Input.MouseWheelEventHandler(OnSliderPreviewMouseWheel));

        // 强制深色 + Mica 背景，主题色使用氛围蓝紫渐变体系里的主色。
        ApplicationThemeManager.Apply(ApplicationTheme.Dark, WindowBackdropType.Mica, true);
        ApplicationAccentColorManager.Apply(System.Windows.Media.Color.FromRgb(0x3F, 0xA9, 0xF5), ApplicationTheme.Dark);

        _host = new AppHost();
        var window = new MainWindow(_host);
        _tray = new TrayIconService(window, _host);
        MainWindow = window;

        // 托盘存在时，窗口可以先隐藏，采集/发送仍在后台运行。
        _host.Start();
        if (_host.Config.StartMinimized)
        {
            window.Hide();
        }
        else
        {
            window.Show();
        }
    }

    /// <summary>鼠标悬停在滑块上时，滚轮按 SmallChange 增减一格。</summary>
    private static void OnSliderPreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is not System.Windows.Controls.Slider slider || !slider.IsEnabled)
        {
            return;
        }

        double step = slider.SmallChange > 0 ? slider.SmallChange : 1.0;
        double next = slider.Value + (e.Delta > 0 ? step : -step);
        next = Math.Clamp(next, slider.Minimum, slider.Maximum);
        if (slider.IsSnapToTickEnabled && slider.TickFrequency > 0)
        {
            next = slider.Minimum
                   + (Math.Round((next - slider.Minimum) / slider.TickFrequency) * slider.TickFrequency);
            next = Math.Clamp(next, slider.Minimum, slider.Maximum);
        }

        slider.Value = next;
        e.Handled = true;
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        _tray?.Dispose();
        _host?.Dispose();
        base.OnExit(e);
    }
}
