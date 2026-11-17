using System.Runtime.InteropServices;

namespace LiteClip.App.Infrastructure;

internal static class NativeMethods
{
    internal const int WM_CLIPBOARDUPDATE = 0x031D;

    internal static readonly IntPtr HWND_MESSAGE = new(-3);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    internal static extern uint GetClipboardSequenceNumber();
}
