using System.IO;
using LiteClip.App.Images;
using LiteClip.App.Infrastructure;
using LiteClip.App.Models;
using Microsoft.Data.Sqlite;

namespace LiteClip.App.Storage;

/// <summary>SQLite 中的剪贴板历史存储。图片文件的新增与清理由 ImageFileStore 配合完成。</summary>
public sealed class RecordRepository
{
    public const int DefaultMaxUnpinnedRecords = 200;

    private const string SelectColumns = """
        SELECT Id, Kind, TextContent, ContentHash, ImageRelativePath,
               ImageWidth, ImageHeight, ImageSizeBytes,
               CreatedAtUtc, Pinned, PinnedAtUtc
        FROM ClipboardRecords
        """;

    private readonly AppPaths _paths;
    private readonly ImageFileStore _imageFileStore;

    public RecordRepository(AppPaths paths, ImageFileStore? imageFileStore = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _imageFileStore = imageFileStore ?? new ImageFileStore(paths);
    }

    /// <summary>按置顶优先、复制时间倒序读取全部记录。</summary>
    public IReadOnlyList<ClipboardRecord> GetAll()
    {
        using var connection = DatabaseInitializer.OpenConnection(_paths);
        DatabaseInitializer.ConfigureConnection(connection);

        using var command = connection.CreateCommand();
        command.CommandText = $"{SelectColumns} ORDER BY Pinned DESC, CreatedAtUtc DESC, Id DESC;";

        using var reader = command.ExecuteReader();
        var records = new List<ClipboardRecord>();
        while (reader.Read())
        {
            records.Add(ReadRecord(reader));
        }

        return records;
    }

    /// <summary>按类型筛选并在内存中按文本子串搜索；有关键字时只返回命中的文本记录。</summary>
    public IReadOnlyList<ClipboardRecord> Query(RecordKind? kind = null, string? keyword = null)
    {
        IEnumerable<ClipboardRecord> records = GetAll();

        if (kind is not null)
        {
            records = records.Where(record => record.Kind == kind.Value);
        }

        if (!string.IsNullOrEmpty(keyword))
        {
            records = records.Where(record =>
                record.Kind == RecordKind.Text
                && record.TextContent is not null
                && record.TextContent.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        return records.ToList();
    }

    /// <summary>读取最近一条同类型记录的哈希，供连续去重判断使用。</summary>
    public string? GetLastHash(RecordKind kind)
    {
        using var connection = DatabaseInitializer.OpenConnection(_paths);
        DatabaseInitializer.ConfigureConnection(connection);

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ContentHash
            FROM ClipboardRecords
            WHERE Kind = @kind
            ORDER BY CreatedAtUtc DESC, Id DESC
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("@kind", ToDatabaseValue(kind));

        return command.ExecuteScalar() as string;
    }

    public long CountUnpinned()
    {
        using var connection = DatabaseInitializer.OpenConnection(_paths);
        return CountUnpinned(connection, transaction: null);
    }

    /// <summary>新增记录，并在同一事务内把未置顶记录裁剪到上限。</summary>
    public InsertResult Insert(ClipboardRecord record, int maxUnpinnedRecords = DefaultMaxUnpinnedRecords)
    {
        ArgumentNullException.ThrowIfNull(record);
        ValidateRecord(record);
        ValidateLimit(maxUnpinnedRecords);

        record.PinnedAtUtcTicks = record.Pinned
            ? record.PinnedAtUtcTicks ?? DateTime.UtcNow.Ticks
            : null;

        using var connection = DatabaseInitializer.OpenConnection(_paths);
        DatabaseInitializer.ConfigureConnection(connection);
        using var transaction = connection.BeginTransaction(deferred: false);

        long id;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO ClipboardRecords
                    (Kind, TextContent, ContentHash, ImageRelativePath,
                     ImageWidth, ImageHeight, ImageSizeBytes,
                     CreatedAtUtc, Pinned, PinnedAtUtc)
                VALUES
                    (@kind, @text, @hash, @relativePath,
                     @width, @height, @size,
                     @createdAt, @pinned, @pinnedAt)
                RETURNING Id;
                """;
            command.Parameters.AddWithValue("@kind", ToDatabaseValue(record.Kind));
            AddNullableParameter(command, "@text", record.TextContent);
            command.Parameters.AddWithValue("@hash", record.ContentHash);
            AddNullableParameter(command, "@relativePath", record.ImageRelativePath);
            AddNullableParameter(command, "@width", record.ImageWidth);
            AddNullableParameter(command, "@height", record.ImageHeight);
            AddNullableParameter(command, "@size", record.ImageSizeBytes);
            command.Parameters.AddWithValue("@createdAt", record.CreatedAtUtcTicks);
            command.Parameters.AddWithValue("@pinned", record.Pinned ? 1 : 0);
            AddNullableParameter(command, "@pinnedAt", record.PinnedAtUtcTicks);

            id = Convert.ToInt64(command.ExecuteScalar());
        }

        var removedRecords = TrimUnpinnedCore(connection, transaction, maxUnpinnedRecords);
        transaction.Commit();

        record.Id = id;
        var fileCleanup = CleanupImageFiles(removedRecords);

        return new InsertResult
        {
            Id = id,
            RemovedRecords = removedRecords,
            FileCleanup = fileCleanup
        };
    }

    public bool SetPinned(long id, bool pinned)
    {
        using var connection = DatabaseInitializer.OpenConnection(_paths);
        DatabaseInitializer.ConfigureConnection(connection);
        using var transaction = connection.BeginTransaction(deferred: false);

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE ClipboardRecords
            SET Pinned = @pinned, PinnedAtUtc = @pinnedAt
            WHERE Id = @id;
            """;
        command.Parameters.AddWithValue("@pinned", pinned ? 1 : 0);
        AddNullableParameter(command, "@pinnedAt", pinned ? DateTime.UtcNow.Ticks : null);
        command.Parameters.AddWithValue("@id", id);

        var updated = command.ExecuteNonQuery() > 0;
        transaction.Commit();
        return updated;
    }

    /// <summary>删除记录；数据库删除成功后再删除对应 PNG 文件，文件失败信息原样返回。</summary>
    public DeleteResult Delete(long id)
    {
        using var connection = DatabaseInitializer.OpenConnection(_paths);
        DatabaseInitializer.ConfigureConnection(connection);
        using var transaction = connection.BeginTransaction(deferred: false);

        var record = SelectById(connection, transaction, id);
        if (record is null)
        {
            transaction.Rollback();
            return new DeleteResult { Status = DeleteStatus.NotFound };
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM ClipboardRecords WHERE Id = @id;";
            command.Parameters.AddWithValue("@id", id);
            command.ExecuteNonQuery();
        }

        transaction.Commit();

        var fileCleanupFailure = TryDeleteImageFile(record);

        return new DeleteResult
        {
            Status = DeleteStatus.Deleted,
            DeletedRecord = record,
            FileCleanupFailure = fileCleanupFailure
        };
    }

    /// <summary>手动执行一次容量清理，只删除未置顶记录。</summary>
    public TrimResult TrimUnpinned(int maxUnpinnedRecords = DefaultMaxUnpinnedRecords)
    {
        ValidateLimit(maxUnpinnedRecords);

        using var connection = DatabaseInitializer.OpenConnection(_paths);
        DatabaseInitializer.ConfigureConnection(connection);
        using var transaction = connection.BeginTransaction(deferred: false);

        var removedRecords = TrimUnpinnedCore(connection, transaction, maxUnpinnedRecords);
        transaction.Commit();

        return new TrimResult
        {
            RemovedRecords = removedRecords,
            FileCleanup = CleanupImageFiles(removedRecords)
        };
    }

    private static ClipboardRecord? SelectById(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"{SelectColumns} WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadRecord(reader) : null;
    }

    private static List<ClipboardRecord> TrimUnpinnedCore(
        SqliteConnection connection,
        SqliteTransaction transaction,
        int maxUnpinnedRecords)
    {
        var count = CountUnpinned(connection, transaction);
        var excess = count - maxUnpinnedRecords;
        if (excess <= 0)
        {
            return new List<ClipboardRecord>();
        }

        var removedRecords = SelectOldestUnpinned(connection, transaction, excess);
        foreach (var record in removedRecords)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM ClipboardRecords WHERE Id = @id AND Pinned = 0;";
            command.Parameters.AddWithValue("@id", record.Id);
            command.ExecuteNonQuery();
        }

        return removedRecords;
    }

    private static long CountUnpinned(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM ClipboardRecords WHERE Pinned = 0;";
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static List<ClipboardRecord> SelectOldestUnpinned(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long limit)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            {SelectColumns}
            WHERE Pinned = 0
            ORDER BY CreatedAtUtc ASC, Id ASC
            LIMIT @limit;
            """;
        command.Parameters.AddWithValue("@limit", limit);

        using var reader = command.ExecuteReader();
        var records = new List<ClipboardRecord>();
        while (reader.Read())
        {
            records.Add(ReadRecord(reader));
        }

        return records;
    }

    private FileCleanupResult CleanupImageFiles(IReadOnlyList<ClipboardRecord> records)
    {
        var failures = new List<FileCleanupFailure>();

        foreach (var record in records)
        {
            var failure = TryDeleteImageFile(record);
            if (failure is not null)
            {
                failures.Add(failure);
            }
        }

        return failures.Count == 0 ? FileCleanupResult.Empty : new FileCleanupResult(failures);
    }

    private FileCleanupFailure? TryDeleteImageFile(ClipboardRecord record)
    {
        if (record.Kind != RecordKind.Image || string.IsNullOrWhiteSpace(record.ImageRelativePath))
        {
            return null;
        }

        var relativePath = record.ImageRelativePath!;

        // 相同内容的图片会复用同一个 PNG 文件，仍有记录引用时必须保留文件。
        if (HasRecordReferencingImage(relativePath))
        {
            return null;
        }

        try
        {
            _imageFileStore.Delete(relativePath);
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new FileCleanupFailure
            {
                RecordId = record.Id,
                RelativePath = relativePath,
                ErrorMessage = ex.Message
            };
        }
    }

    private bool HasRecordReferencingImage(string relativePath)
    {
        using var connection = DatabaseInitializer.OpenConnection(_paths);
        DatabaseInitializer.ConfigureConnection(connection);

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM ClipboardRecords WHERE ImageRelativePath = @path;";
        command.Parameters.AddWithValue("@path", relativePath);

        return Convert.ToInt64(command.ExecuteScalar()) > 0;
    }

    private static ClipboardRecord ReadRecord(SqliteDataReader reader)
    {
        var kind = reader.GetString(1) switch
        {
            "text" => RecordKind.Text,
            "image" => RecordKind.Image,
            var value => throw new InvalidDataException($"数据库中存在未知的记录类型：{value}。")
        };

        return new ClipboardRecord
        {
            Id = reader.GetInt64(0),
            Kind = kind,
            TextContent = ReadNullableString(reader, 2),
            ContentHash = reader.GetString(3),
            ImageRelativePath = ReadNullableString(reader, 4),
            ImageWidth = ReadNullableInt32(reader, 5),
            ImageHeight = ReadNullableInt32(reader, 6),
            ImageSizeBytes = ReadNullableInt64(reader, 7),
            CreatedAtUtcTicks = reader.GetInt64(8),
            Pinned = reader.GetInt64(9) != 0,
            PinnedAtUtcTicks = ReadNullableInt64(reader, 10)
        };
    }

    private static void ValidateRecord(ClipboardRecord record)
    {
        if (!ContentHasher.IsSha256Hex(record.ContentHash))
        {
            throw new ArgumentException("ContentHash 必须是 64 位十六进制字符串。", nameof(record));
        }

        record.ContentHash = record.ContentHash.ToLowerInvariant();

        if (record.CreatedAtUtcTicks <= 0)
        {
            throw new ArgumentException("创建时间必须大于 0。", nameof(record));
        }

        switch (record.Kind)
        {
            case RecordKind.Text:
                if (record.TextContent is null)
                {
                    throw new ArgumentException("文本记录必须包含文本内容。", nameof(record));
                }

                if (record.ImageRelativePath is not null
                    || record.ImageWidth is not null
                    || record.ImageHeight is not null
                    || record.ImageSizeBytes is not null)
                {
                    throw new ArgumentException("文本记录不能包含图片字段。", nameof(record));
                }

                break;

            case RecordKind.Image:
                if (record.TextContent is not null)
                {
                    throw new ArgumentException("图片记录不能包含文本内容。", nameof(record));
                }

                if (string.IsNullOrWhiteSpace(record.ImageRelativePath))
                {
                    throw new ArgumentException("图片记录必须包含相对路径。", nameof(record));
                }

                if (record.ImageWidth is not > 0 || record.ImageHeight is not > 0)
                {
                    throw new ArgumentException("图片记录必须包含有效的宽高。", nameof(record));
                }

                if (record.ImageSizeBytes is not > 0)
                {
                    throw new ArgumentException("图片记录必须包含有效的文件大小。", nameof(record));
                }

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(record), "未知的记录类型。");
        }
    }

    private static void ValidateLimit(int maxUnpinnedRecords)
    {
        if (maxUnpinnedRecords < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxUnpinnedRecords),
                "未置顶记录上限不能为负数。");
        }
    }

    private static string ToDatabaseValue(RecordKind kind)
    {
        return kind switch
        {
            RecordKind.Text => "text",
            RecordKind.Image => "image",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), "未知的记录类型。")
        };
    }

    private static void AddNullableParameter(SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }

    private static string? ReadNullableString(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static int? ReadNullableInt32(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);
    }

    private static long? ReadNullableInt64(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
    }
}
