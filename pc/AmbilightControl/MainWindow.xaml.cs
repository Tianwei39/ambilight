using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using AmbilightControl.Models;
using AmbilightControl.Services;
using AmbilightControl.Views;
using Wpf.Ui.Controls;

namespace AmbilightControl;

/// <summary>
/// 主窗口：Fluent 标题栏 + NavigationView 导航 + 底部状态栏。
/// 关闭按钮根据配置最小化到托盘，托盘“退出”才真正结束进程。
/// </summary>
public partial class MainWindow : FluentWindow
{
    private readonly AppHost _host;

    public MainWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();
        DataContext = host.Main;

        var pageService = new PageService();
        pageService.Register(() => new ConnectionPage(host.Connection));
        pageService.Register(() => new ScreenPage(host.Screen));
        pageService.Register(() => new SoundSpectrumPage(host.Sound));
        pageService.Register(() => new SoundGainPage(host.Sound));
        pageService.Register(() => new MixedPage(host.Mixed));
        pageService.Register(() => new AutoPage(host.Auto));
        pageService.Register(() => new BreathPage(host.Breath));
        pageService.Register(() => new SettingsPage(host.Settings));
        RootNavigation.SetPageService(pageService);

        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private bool _navigationInitialized;

    private const int WM_HOTKEY = 0x0312;
    private const int MODE_HOTKEY_ID = 0x4D31;
    private const uint MOD_CONTROL = 0x0002;
    private const uint VK_RIGHT = 0x27;

    private HwndSource? _hwndSource;
    private bool _hotkeyRegistered;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_navigationInitialized)
        {
            return;
        }

        _navigationInitialized = true;
        RootNavigation.Navigate(App.StartupPageType ?? typeof(ConnectionPage));
        RegisterModeHotkey();
    }

    /// <summary>注册全局快捷键 Ctrl+→ 切换灯效模式。</summary>
    private void RegisterModeHotkey()
    {
        _hwndSource = HwndSource.FromVisual(this) as HwndSource;
        if (_hwndSource is null)
        {
            return;
        }

        _hwndSource.AddHook(WndProc);
        _hotkeyRegistered = RegisterHotKey(_hwndSource.Handle, MODE_HOTKEY_ID, MOD_CONTROL, VK_RIGHT);
        Closed += (_, _) =>
        {
            if (_hotkeyRegistered && _hwndSource is not null)
            {
                UnregisterHotKey(_hwndSource.Handle, MODE_HOTKEY_ID);
                _hotkeyRegistered = false;
            }
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == MODE_HOTKEY_ID)
        {
            CycleMode();
            handled = true;
        }

        return IntPtr.Zero;
    }

    /// <summary>Ctrl+→: 屏幕 → 声音 → 混合 → 自动 → 电平显示 → 呼吸灯 → 屏幕。</summary>
    private void CycleMode()
    {
        AmbilightMode next = _host.Config.Mode switch
        {
            AmbilightMode.Screen => AmbilightMode.Sound,
            AmbilightMode.Sound => AmbilightMode.Mixed,
            AmbilightMode.Mixed => AmbilightMode.Auto,
            AmbilightMode.Auto => AmbilightMode.Microphone,
            AmbilightMode.Microphone => AmbilightMode.Breath,
            _ => AmbilightMode.Screen,
        };

        _host.Config.Mode = next;
        _host.ScheduleSave();
        _host.Main.Refresh();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_host.ExitRequested)
        {
            return;
        }

        if (_host.Config.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _host.ExitRequested = true;
        Dispatcher.BeginInvoke(new Action(() => System.Windows.Application.Current.Shutdown()));
    }
}
