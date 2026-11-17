using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace LiteClip.App.Services;

public sealed class ClipboardReadResult
{
    public BitmapSource? Image { get; init; }

    public string? Text { get; init; }

    public string? ErrorMessage { get; init; }

    public bool HasContent => Image is not null || Text is not null;
}

/// <summary>按“图片 &gt; Unicode 文本 &gt; ANSI 文本”的顺序读取剪贴板。</summary>
public static class ClipboardService
{
    private const int RetryCount = 5;
    private const int RetryDelayMilliseconds = 50;

    public static ClipboardReadResult Read()
    {
        for (var attempt = 0; attempt < RetryCount; attempt++)
        {
            try
            {
                return ReadCore();
            }
            catch (ExternalException) when (attempt < RetryCount - 1)
            {
                Thread.Sleep(RetryDelayMilliseconds);
            }
            catch (ExternalException)
            {
                return new ClipboardReadResult
                {
                    ErrorMessage = "读取剪贴板失败，本次内容已跳过。"
                };
            }
        }

        return new ClipboardReadResult();
    }

    private static ClipboardReadResult ReadCore()
    {
        if (Clipboard.ContainsFileDropList())
        {
            // 文件/文件夹不属于首版支持范围，直接忽略。
            return new ClipboardReadResult();
        }

        if (Clipboard.ContainsImage())
        {
            var image = Clipboard.GetImage();
            if (image is null)
            {
                return new ClipboardReadResult
                {
                    ErrorMessage = "图片读取失败，本次图片已跳过。"
                };
            }

            if (image.CanFreeze)
            {
                image.Freeze();
            }
            else
            {
                // 后台线程编码 PNG 需要跨线程访问，无法冻结时先复制一份可冻结的位图。
                var copy = new WriteableBitmap(image);
                if (copy.CanFreeze)
                {
                    copy.Freeze();
                }

                image = copy;
            }

            return new ClipboardReadResult { Image = image };
        }

        if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
        {
            return new ClipboardReadResult
            {
                Text = Clipboard.GetText(TextDataFormat.UnicodeText)
            };
        }

        if (Clipboard.ContainsText(TextDataFormat.Text))
        {
            return new ClipboardReadResult
            {
                Text = Clipboard.GetText(TextDataFormat.Text)
            };
        }

        return new ClipboardReadResult();
    }
}
