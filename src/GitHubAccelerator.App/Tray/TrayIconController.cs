using System.Drawing;
using System.Windows.Forms;

namespace GitHubAccelerator.App.Tray;

public sealed class TrayIconController : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _toggleItem;
    private readonly Action _showWindow;
    private readonly Action _toggle;
    private bool _balloonShown;

    public TrayIconController(Action showWindow, Action toggle, Action exit, bool enabled)
    {
        _showWindow = showWindow;
        _toggle = toggle;

        var menu = new ContextMenuStrip();
        menu.Items.Add("显示主界面", null, (_, _) => Invoke(_showWindow));
        _toggleItem = new ToolStripMenuItem("开启加速");
        _toggleItem.Click += (_, _) => Invoke(_toggle);
        menu.Items.Add(_toggleItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => Invoke(exit));

        var icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
        _notifyIcon = new NotifyIcon
        {
            Icon = icon,
            Text = "GitHub 加速器",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _notifyIcon.DoubleClick += (_, _) => Invoke(_showWindow);

        SetEnabled(enabled);
    }

    public void SetEnabled(bool enabled)
    {
        _toggleItem.Text = enabled ? "关闭加速" : "开启加速";
        _notifyIcon.Text = enabled ? "GitHub 加速器 · 已开启" : "GitHub 加速器 · 未开启";
    }

    public void ShowMinimizedBalloon()
    {
        if (_balloonShown)
        {
            return;
        }

        _balloonShown = true;
        _notifyIcon.ShowBalloonTip(
            2000,
            "GitHub 加速器",
            "程序已最小化到托盘，双击图标可重新打开。",
            ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }

    private static void Invoke(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(action);
        }
        else
        {
            action();
        }
    }
}
