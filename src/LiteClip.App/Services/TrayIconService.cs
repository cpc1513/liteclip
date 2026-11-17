using System.Drawing;
using System.Windows.Forms;

namespace LiteClip.App.Services;

/// <summary>右下角托盘图标：双击显示主窗口，菜单提供显示与退出。</summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _icon;
    private bool _notificationShown;
    private bool _disposed;

    public TrayIconService(Action showWindow, Action exitApplication)
    {
        ArgumentNullException.ThrowIfNull(showWindow);
        ArgumentNullException.ThrowIfNull(exitApplication);

        var resource = System.Windows.Application.GetResourceStream(
            new Uri("pack://application:,,,/Assets/liteclip.ico"))
            ?? throw new InvalidOperationException("无法加载托盘图标资源。");

        using var stream = resource.Stream;
        _icon = new Icon(stream);

        var menu = new ContextMenuStrip();
        menu.Items.Add("显示主窗口", null, (_, _) => showWindow());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => exitApplication());

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "轻剪 LiteClip",
            Visible = true,
            ContextMenuStrip = menu
        };
        _notifyIcon.DoubleClick += (_, _) => showWindow();
    }

    /// <summary>首次隐藏到托盘时提示一次，避免用户误以为程序已退出。</summary>
    public void NotifyHidden()
    {
        if (_notificationShown || _disposed)
        {
            return;
        }

        _notificationShown = true;
        _notifyIcon.BalloonTipTitle = "轻剪 LiteClip";
        _notifyIcon.BalloonTipText = "程序仍在后台监听剪贴板，可从右下角图标重新打开。";
        _notifyIcon.ShowBalloonTip(3000);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _icon.Dispose();
    }
}
