using Microsoft.Data.Sqlite;

namespace LiteClip.App.Storage;

/// <summary>创建数据目录、SQLite 文件与首版表结构。</summary>
public sealed class DatabaseInitializer
{
    public const int CurrentSchemaVersion = 1;

    private readonly AppPaths _paths;

    public DatabaseInitializer(AppPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public void Initialize()
    {
        _paths.EnsureCreated();

        using var connection = OpenConnection(_paths);
        ConfigureConnection(connection);

        var version = GetSchemaVersion(connection);
        if (version == CurrentSchemaVersion)
        {
            return;
        }

        if (version != 0)
        {
            throw new NotSupportedException($"不支持的数据库结构版本：{version}。");
        }

        CreateSchema(connection);
        SetSchemaVersion(connection);
    }

    internal static SqliteConnection OpenConnection(AppPaths paths)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = paths.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    internal static void ConfigureConnection(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            PRAGMA busy_timeout = 3000;
            """;
        command.ExecuteNonQuery();
    }

    private static int GetSchemaVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static void SetSchemaVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA user_version = {CurrentSchemaVersion};";
        command.ExecuteNonQuery();
    }

    private static void CreateSchema(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS ClipboardRecords (
                Id                INTEGER PRIMARY KEY AUTOINCREMENT,
                Kind              TEXT    NOT NULL CHECK (Kind IN ('text', 'image')),
                TextContent       TEXT    NULL,
                ContentHash       TEXT    NOT NULL CHECK (length(ContentHash) = 64),
                ImageRelativePath TEXT    NULL,
                ImageWidth        INTEGER NULL CHECK (ImageWidth  IS NULL OR ImageWidth  > 0),
                ImageHeight       INTEGER NULL CHECK (ImageHeight IS NULL OR ImageHeight > 0),
                ImageSizeBytes    INTEGER NULL CHECK (ImageSizeBytes IS NULL OR ImageSizeBytes > 0),
                CreatedAtUtc      INTEGER NOT NULL,
                Pinned            INTEGER NOT NULL DEFAULT 0 CHECK (Pinned IN (0, 1)),
                PinnedAtUtc       INTEGER NULL,
                CHECK (
                    (Kind = 'text'
                        AND TextContent IS NOT NULL
                        AND ImageRelativePath IS NULL
                        AND ImageWidth IS NULL AND ImageHeight IS NULL AND ImageSizeBytes IS NULL)
                    OR
                    (Kind = 'image'
                        AND TextContent IS NULL
                        AND ImageRelativePath IS NOT NULL
                        AND ImageWidth IS NOT NULL AND ImageHeight IS NOT NULL AND ImageSizeBytes IS NOT NULL)
                ),
                CHECK (
                    (Pinned = 0 AND PinnedAtUtc IS NULL) OR
                    (Pinned = 1 AND PinnedAtUtc IS NOT NULL)
                )
            );

            CREATE INDEX IF NOT EXISTS IX_Records_Pinned_Created
                ON ClipboardRecords (Pinned DESC, CreatedAtUtc DESC, Id DESC);

            CREATE INDEX IF NOT EXISTS IX_Records_Kind_Created
                ON ClipboardRecords (Kind, CreatedAtUtc DESC);

            CREATE INDEX IF NOT EXISTS IX_Records_ContentHash
                ON ClipboardRecords (ContentHash);
            """;
        command.ExecuteNonQuery();
        transaction.Commit();
    }
}
