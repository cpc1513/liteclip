using System.Windows;
using System.Windows.Media.Imaging;
using LiteClip.App.Infrastructure;
using LiteClip.App.Models;

namespace LiteClip.App.Services;

/// <summary>
/// 把历史记录完整写回 Windows 剪贴板。写入前先在 <see cref="ClipboardWriteGuard"/> 中登记
/// 内容指纹，写入后登记当前剪贴板序列号，监听端据此跳过自身写入，不生成重复记录。
/// </summary>
public sealed class ClipboardWriter
{
    private readonly ClipboardWriteGuard _writeGuard;

    public ClipboardWriter(ClipboardWriteGuard writeGuard)
    {
        _writeGuard = writeGuard ?? throw new ArgumentNullException(nameof(writeGuard));
    }

    public void WriteText(string text, string contentHash)
    {
        ArgumentNullException.ThrowIfNull(text);

        _writeGuard.Arm(RecordKind.Text, contentHash);
        Clipboard.SetText(text);
        MarkCurrentSequence();
    }

    /// <summary>写入完整位图而不是缩略图或文件路径；位图应来自原始 PNG 文件的完整解码。</summary>
    public void WriteImage(BitmapSource image, string contentHash)
    {
        ArgumentNullException.ThrowIfNull(image);

        _writeGuard.Arm(RecordKind.Image, contentHash);
        Clipboard.SetImage(image);
        MarkCurrentSequence();
    }

    private void MarkCurrentSequence()
    {
        var sequence = NativeMethods.GetClipboardSequenceNumber();
        if (sequence != 0)
        {
            _writeGuard.MarkSelfWrite(sequence);
        }
    }
}
