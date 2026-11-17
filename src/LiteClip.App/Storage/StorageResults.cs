using LiteClip.App.Models;

namespace LiteClip.App.Storage;

/// <summary>图片文件清理失败的详细信息。失败信息必须保留并返回给调用方。</summary>
public sealed class FileCleanupFailure
{
    public required long RecordId { get; init; }

    public required string RelativePath { get; init; }

    public required string ErrorMessage { get; init; }
}

public sealed class FileCleanupResult
{
    public static FileCleanupResult Empty { get; } = new(Array.Empty<FileCleanupFailure>());

    public FileCleanupResult(IReadOnlyList<FileCleanupFailure> failures)
    {
        Failures = failures ?? throw new ArgumentNullException(nameof(failures));
    }

    public IReadOnlyList<FileCleanupFailure> Failures { get; }

    public bool HasFailures => Failures.Count > 0;

    public string GetErrorMessage()
    {
        return string.Join(Environment.NewLine, Failures.Select(failure => $"{failure.RelativePath}：{failure.ErrorMessage}"));
    }
}

public sealed class InsertResult
{
    public required long Id { get; init; }

    public required IReadOnlyList<ClipboardRecord> RemovedRecords { get; init; }

    public required FileCleanupResult FileCleanup { get; init; }
}

public sealed class TrimResult
{
    public required IReadOnlyList<ClipboardRecord> RemovedRecords { get; init; }

    public required FileCleanupResult FileCleanup { get; init; }
}

public enum DeleteStatus
{
    Deleted,
    NotFound
}

public sealed class DeleteResult
{
    public required DeleteStatus Status { get; init; }

    public ClipboardRecord? DeletedRecord { get; init; }

    public FileCleanupFailure? FileCleanupFailure { get; init; }
}
