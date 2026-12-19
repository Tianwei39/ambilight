using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using AmbilightControl.Models;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace AmbilightControl.Services;

/// <summary>
/// 托盘图标 + 原生 Win32 右键菜单（WinForms ContextMenuStrip）：
/// 显示/隐藏主窗口、开始/停止发送、退出。
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly AppHost _host;
    private readonly MainWindow _window;
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly WinForms.ToolStripMenuItem _visibilityItem;
    private readonly WinForms.ToolStripMenuItem _runItem;
    private readonly Drawing.Icon _icon;

    public TrayIconService(MainWindow window, AppHost host)
    {
        _window = window;
        _host = host;
        _icon = CreateIcon();

        _menu = new WinForms.ContextMenuStrip
        {
            ShowImageMargin = false,
        };

        _visibilityItem = new WinForms.ToolStripMenuItem("显示主窗口");
        _visibilityItem.Click += (_, _) => ToggleWindow();

        _runItem = new WinForms.ToolStripMenuItem("开始发送");
        _runItem.Click += (_, _) => ToggleEngine();

        var exitItem = new WinForms.ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => ExitApplication();

        _menu.Items.Add(_visibilityItem);
        _menu.Items.Add(_runItem);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(exitItem);
        _menu.Opening += (_, _) => RefreshMenuText();

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _icon,
            Text = "电视氛围灯 · Ambilight Control",
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _notifyIcon.DoubleClick += (_, _) => ShowWindow();
    }

    private void RefreshMenuText()
    {
        _visibilityItem.Text = _window.IsVisible ? "隐藏主窗口" : "显示主窗口";
        _runItem.Text = _host.Engine.IsRunning ? "停止发送" : "开始发送";
    }

    private void ToggleWindow()
    {
        if (_window.IsVisible)
        {
            _window.Hide();
        }
        else
        {
            ShowWindow();
        }
    }

    private void ShowWindow()
    {
        _window.Show();
        _window.WindowState = System.Windows.WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;
        _window.Topmost = false;
        _window.Focus();
    }

    private void ToggleEngine()
    {
        if (_host.Engine.IsRunning)
        {
            _host.Engine.Stop();
        }
        else
        {
            _host.Engine.Start();
        }

        _host.Main.Refresh();
        RefreshMenuText();
    }

    private void ExitApplication()
    {
        _host.ExitRequested = true;
        _notifyIcon.Visible = false;
        System.Windows.Application.Current.Shutdown();
    }

    private static Drawing.Icon CreateIcon()
    {
        // 优先用 exe 自带的图标（csproj ApplicationIcon），和窗口/任务栏一致
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                Drawing.Icon? extracted = Drawing.Icon.ExtractAssociatedIcon(exe);
                if (extracted is not null)
                {
                    return extracted;
                }
            }
        }
        catch (Exception)
        {
        }

        using var bitmap = new Drawing.Bitmap(32, 32);
        using (Drawing.Graphics graphics = Drawing.Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Drawing.Color.Transparent);

            using var background = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 10, 14, 20));
            graphics.FillEllipse(background, 0, 0, 31, 31);

            DrawStrip(graphics, Drawing.Color.FromArgb(255, 63, 169, 245), new Drawing.PointF(8, 9), new Drawing.PointF(24, 9));
            DrawStrip(graphics, Drawing.Color.FromArgb(255, 255, 107, 159), new Drawing.PointF(24, 9), new Drawing.PointF(24, 23));
            DrawStrip(graphics, Drawing.Color.FromArgb(255, 255, 180, 94), new Drawing.PointF(24, 23), new Drawing.PointF(8, 23));
            DrawStrip(graphics, Drawing.Color.FromArgb(255, 155, 123, 255), new Drawing.PointF(8, 23), new Drawing.PointF(8, 9));
        }

        IntPtr handle = bitmap.GetHicon();
        try
        {
            using var temporary = Drawing.Icon.FromHandle(handle);
            return (Drawing.Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static void DrawStrip(Drawing.Graphics graphics, Drawing.Color color, Drawing.PointF from, Drawing.PointF to)
    {
        using var pen = new Drawing.Pen(color, 2.6f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };
        graphics.DrawLine(pen, from, to);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
    }
}
