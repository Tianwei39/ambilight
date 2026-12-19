using System.ComponentModel;
using System.Windows;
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

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_navigationInitialized)
        {
            return;
        }

        _navigationInitialized = true;
        RootNavigation.Navigate(App.StartupPageType ?? typeof(ConnectionPage));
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
