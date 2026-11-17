using LiteClip.App.Infrastructure;

namespace LiteClip.App.Models;

/// <summary>
/// 文本与图片共用的剪贴板历史记录。图片只保存相对路径与元数据。
/// </summary>
public sealed class ClipboardRecord
{
    public long Id { get; set; }

    public required RecordKind Kind { get; init; }

    /// <summary>文本记录的完整原文；图片记录为 null。</summary>
    public string? TextContent { get; init; }

    /// <summary>文本为 UTF-8 原文的 SHA-256；图片为 PNG 文件字节的 SHA-256。</summary>
    public required string ContentHash { get; set; }

    /// <summary>相对于数据根目录的路径，例如 images/2026/11/3a/&lt;hash&gt;.png。</summary>
    public string? ImageRelativePath { get; init; }

    public int? ImageWidth { get; init; }

    public int? ImageHeight { get; init; }

    public long? ImageSizeBytes { get; init; }

    public long CreatedAtUtcTicks { get; init; } = DateTime.UtcNow.Ticks;

    public bool Pinned { get; set; }

    public long? PinnedAtUtcTicks { get; set; }

    public DateTime CreatedAtUtc => new(CreatedAtUtcTicks, DateTimeKind.Utc);

    public static ClipboardRecord CreateText(string text, DateTime? createdAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        return new ClipboardRecord
        {
            Kind = RecordKind.Text,
            TextContent = text,
            ContentHash = ContentHasher.ComputeSha256(text),
            CreatedAtUtcTicks = (createdAtUtc ?? DateTime.UtcNow).Ticks
        };
    }

    public static ClipboardRecord CreateImage(
        string relativePath,
        int width,
        int height,
        long sizeBytes,
        string contentHash,
        DateTime? createdAtUtc = null)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new ArgumentException("图片相对路径不能为空。", nameof(relativePath));
        }

        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "图片宽度必须大于 0。");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "图片高度必须大于 0。");
        }

        if (sizeBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeBytes), "图片文件大小必须大于 0。");
        }

        if (!ContentHasher.IsSha256Hex(contentHash))
        {
            throw new ArgumentException("SHA-256 必须是 64 位十六进制字符串。", nameof(contentHash));
        }

        return new ClipboardRecord
        {
            Kind = RecordKind.Image,
            ContentHash = contentHash.ToLowerInvariant(),
            ImageRelativePath = relativePath,
            ImageWidth = width,
            ImageHeight = height,
            ImageSizeBytes = sizeBytes,
            CreatedAtUtcTicks = (createdAtUtc ?? DateTime.UtcNow).Ticks
        };
    }
}
