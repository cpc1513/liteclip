using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using LiteClip.App.Infrastructure;

namespace LiteClip.App.Services;

/// <summary>用消息专用窗口监听 WM_CLIPBOARDUPDATE，不轮询剪贴板。</summary>
public sealed class ClipboardMonitor : IDisposable
{
    private HwndSource? _source;
    private bool _disposed;

    public event EventHandler? ClipboardChanged;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_source is not null)
        {
            return;
        }

        var parameters = new HwndSourceParameters("LiteClip.ClipboardMonitor")
        {
            ParentWindow = NativeMethods.HWND_MESSAGE,
            WindowStyle = 0,
            Width = 0,
            Height = 0
        };

        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);

        if (!NativeMethods.AddClipboardFormatListener(_source.Handle))
        {
            var error = Marshal.GetLastWin32Error();
            _source.RemoveHook(WndProc);
            _source.Dispose();
            _source = null;
            throw new Win32Exception(error, "注册剪贴板监听失败。");
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_CLIPBOARDUPDATE && !_disposed)
        {
            ClipboardChanged?.Invoke(this, EventArgs.Empty);
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_source is null)
        {
            return;
        }

        NativeMethods.RemoveClipboardFormatListener(_source.Handle);
        _source.RemoveHook(WndProc);
        _source.Dispose();
        _source = null;
    }
}
