using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiteClip.App.Images;
using LiteClip.App.Infrastructure;
using LiteClip.App.Models;
using LiteClip.App.Storage;

namespace LiteClip.App.Services;

public sealed class ClipboardRecordAddedEventArgs : EventArgs
{
    public required ClipboardRecord Record { get; init; }

    public required InsertResult InsertResult { get; init; }
}

public sealed class IngestStatusEventArgs : EventArgs
{
    public required string Message { get; init; }

    public bool IsError { get; init; }
}

/// <summary>
/// 把剪贴板变化转换为历史记录。所有对“自身写回剪贴板”的重复抑制都集中在
/// <see cref="ProcessOnceAsync"/> 中对 <see cref="ClipboardWriteGuard.ShouldIgnore"/> 的调用；
/// 后续实现文本/图片写回时，只需在写入前 Arm 指纹并 MarkSelfWrite，无需再修改这里。
/// </summary>
public sealed class ClipboardIngestService : IDisposable
{
    public const int MaxTextLength = 1_000_000;

    /// <summary>PNG 文件字节数上限：20 MB。</summary>
    public const long MaxImageBytes = 20L * 1024 * 1024;

    private static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(120);

    private readonly RecordRepository _repository;
    private readonly ImageFileStore _imageFileStore;
    private readonly ClipboardWriteGuard _writeGuard;
    private readonly DispatcherTimer _debounceTimer;

    private bool _disposed;
    private bool _processing;
    private bool _pendingProcessing;
    private uint _lastProcessedSequence;

    public ClipboardIngestService(
        RecordRepository repository,
        ImageFileStore imageFileStore,
        ClipboardWriteGuard writeGuard,
        Dispatcher uiDispatcher)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _imageFileStore = imageFileStore ?? throw new ArgumentNullException(nameof(imageFileStore));
        _writeGuard = writeGuard ?? throw new ArgumentNullException(nameof(writeGuard));
        ArgumentNullException.ThrowIfNull(uiDispatcher);

        _debounceTimer = new DispatcherTimer(DispatcherPriority.Background, uiDispatcher)
        {
            Interval = DebounceDelay
        };
        _debounceTimer.Tick += OnDebounceTick;
    }

    public event EventHandler<ClipboardRecordAddedEventArgs>? RecordAdded;

    public event EventHandler<IngestStatusEventArgs>? StatusMessage;

    /// <summary>收到 WM_CLIPBOARDUPDATE 后调用；120 ms 内的连续通知合并为一次读取。</summary>
    public void NotifyClipboardChanged()
    {
        if (_disposed)
        {
            return;
        }

        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private async void OnDebounceTick(object? sender, EventArgs e)
    {
        _debounceTimer.Stop();

        if (_disposed)
        {
            return;
        }

        if (_processing)
        {
            _pendingProcessing = true;
            return;
        }

        _processing = true;
        try
        {
            do
            {
                _pendingProcessing = false;
                await ProcessOnceAsync();
            }
            while (_pendingProcessing && !_disposed);
        }
        finally
        {
            _processing = false;
        }
    }

    private async Task ProcessOnceAsync()
    {
        try
        {
            var sequence = NativeMethods.GetClipboardSequenceNumber();
            if (sequence != 0 && sequence == _lastProcessedSequence)
            {
                return;
            }

            if (sequence != 0 && _writeGuard.IsSelfWrite(sequence))
            {
                _lastProcessedSequence = sequence;
                return;
            }

            // 读取前捕获序列号：读取期间若再次变化，本次读取结果可能混合新旧内容，
            // 直接丢弃，等待新变化触发的下一轮处理。
            var read = ClipboardService.Read();
            if (sequence != 0)
            {
                var sequenceAfterRead = NativeMethods.GetClipboardSequenceNumber();
                if (sequenceAfterRead != 0 && sequenceAfterRead != sequence)
                {
                    return;
                }

                _lastProcessedSequence = sequence;
            }

            if (read.ErrorMessage is not null)
            {
                ReportStatus(read.ErrorMessage, isError: true);
                return;
            }

            // 同一次变化同时包含文本与图片时优先保存图片。
            if (read.Image is not null)
            {
                await IngestImageAsync(read.Image, sequence);
                return;
            }

            if (read.Text is not null)
            {
                await IngestTextAsync(read.Text, sequence);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportStatus($"处理剪贴板内容失败：{ex.Message}", isError: true);
        }
    }

    private async Task IngestTextAsync(string text, uint sequence)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (text.Length > MaxTextLength)
        {
            ReportStatus(
                $"文本长度 {text.Length:N0} 个字符，超过 {MaxTextLength:N0} 字符上限，已跳过保存。",
                isError: true);
            return;
        }

        string hash;
        try
        {
            hash = await Task.Run(() => ContentHasher.ComputeSha256(text));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportStatus($"文本哈希计算失败，已跳过保存：{ex.Message}", isError: true);
            return;
        }

        if (_writeGuard.ShouldIgnore(sequence, RecordKind.Text, hash))
        {
            return;
        }

        string? lastHash;
        try
        {
            lastHash = await Task.Run(() => _repository.GetLastHash(RecordKind.Text));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportStatus($"读取最近文本记录失败：{ex.Message}", isError: true);
            return;
        }

        if (string.Equals(lastHash, hash, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!IsSequenceCurrent(sequence))
        {
            return;
        }

        var record = ClipboardRecord.CreateText(text);
        InsertResult insertResult;
        try
        {
            insertResult = await Task.Run(() => _repository.Insert(record));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportStatus($"文本保存失败：{ex.Message}", isError: true);
            return;
        }

        RecordAdded?.Invoke(this, new ClipboardRecordAddedEventArgs
        {
            Record = record,
            InsertResult = insertResult
        });

        if (insertResult.FileCleanup.HasFailures)
        {
            ReportStatus(
                $"文本已保存，但清理旧图片文件失败：{insertResult.FileCleanup.GetErrorMessage()}",
                isError: true);
            return;
        }

        ReportStatus("已保存文本记录。", isError: false);
    }

    private async Task IngestImageAsync(BitmapSource image, uint sequence)
    {
        byte[] pngBytes;
        try
        {
            pngBytes = await Task.Run(() => ImageConverter.EncodePng(image));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportStatus($"图片编码失败，已跳过保存：{ex.Message}", isError: true);
            return;
        }

        if (pngBytes.LongLength > MaxImageBytes)
        {
            ReportStatus(
                $"图片编码后为 {FormatSize(pngBytes.LongLength)}，超过 20 MB 上限，已跳过保存。",
                isError: true);
            return;
        }

        var hash = ContentHasher.ComputeSha256(pngBytes);
        if (_writeGuard.ShouldIgnore(sequence, RecordKind.Image, hash))
        {
            return;
        }

        string? lastHash;
        try
        {
            lastHash = await Task.Run(() => _repository.GetLastHash(RecordKind.Image));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportStatus($"读取最近图片记录失败：{ex.Message}", isError: true);
            return;
        }

        if (string.Equals(lastHash, hash, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!IsSequenceCurrent(sequence))
        {
            return;
        }

        ImageSaveResult saveResult;
        try
        {
            var bytes = pngBytes;
            saveResult = await Task.Run(() => _imageFileStore.SavePng(bytes, DateTime.Now));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportStatus($"图片文件保存失败：{ex.Message}", isError: true);
            return;
        }

        var record = ClipboardRecord.CreateImage(
            saveResult.RelativePath,
            image.PixelWidth,
            image.PixelHeight,
            pngBytes.LongLength,
            saveResult.ContentHash);

        InsertResult insertResult;
        try
        {
            insertResult = await Task.Run(() => _repository.Insert(record));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var cleanupNote = await TryDeleteNewImageAsync(saveResult);
            ReportStatus($"图片记录保存失败：{ex.Message}{cleanupNote}", isError: true);
            return;
        }

        RecordAdded?.Invoke(this, new ClipboardRecordAddedEventArgs
        {
            Record = record,
            InsertResult = insertResult
        });

        if (insertResult.FileCleanup.HasFailures)
        {
            ReportStatus(
                $"图片已保存，但清理旧图片文件失败：{insertResult.FileCleanup.GetErrorMessage()}",
                isError: true);
            return;
        }

        ReportStatus($"已保存图片记录（{record.ImageWidth} × {record.ImageHeight} px）。", isError: false);
    }

    private async Task<string> TryDeleteNewImageAsync(ImageSaveResult saveResult)
    {
        if (!saveResult.CreatedNew)
        {
            return string.Empty;
        }

        try
        {
            await Task.Run(() => _imageFileStore.Delete(saveResult.RelativePath));
            return string.Empty;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return $"；清理本次新建图片文件也失败：{ex.Message}";
        }
    }

    /// <summary>保存前确认剪贴板没有再次变化，避免把过期读取结果写入历史。</summary>
    private static bool IsSequenceCurrent(uint sequence)
    {
        if (sequence == 0)
        {
            return true;
        }

        var current = NativeMethods.GetClipboardSequenceNumber();
        return current == 0 || current == sequence;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1024 * 1024)
        {
            return $"{bytes / (1024d * 1024d):0.##} MB";
        }

        return $"{bytes / 1024d:0.#} KB";
    }

    private void ReportStatus(string message, bool isError)
    {
        StatusMessage?.Invoke(this, new IngestStatusEventArgs
        {
            Message = message,
            IsError = isError
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _debounceTimer.Stop();
        _debounceTimer.Tick -= OnDebounceTick;
    }
}
