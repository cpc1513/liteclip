using System.IO;
using System.Text;
using LiteClip.App.Images;
using LiteClip.App.Models;
using LiteClip.App.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LiteClip.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string _root;
    private readonly AppPaths _paths;
    private readonly ImageFileStore _imageStore;
    private readonly RecordRepository _repository;

    public StorageTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "LiteClipTests", Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(_root);
        new DatabaseInitializer(_paths).Initialize();
        _imageStore = new ImageFileStore(_paths);
        _repository = new RecordRepository(_paths, _imageStore);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Initialize_CreatesDatabaseSchemaAndImagesDirectory()
    {
        Assert.True(File.Exists(_paths.DatabasePath));
        Assert.True(Directory.Exists(_paths.ImagesDirectory));

        using var connection = new SqliteConnection($"Data Source={_paths.DatabasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";

        Assert.Equal(1L, Convert.ToInt64(command.ExecuteScalar()));

        new DatabaseInitializer(_paths).Initialize();
    }

    [Fact]
    public void InsertText_OrdersByNewestAndSupportsKindFilterAndSearchOnly()
    {
        var older = ClipboardRecord.CreateText("Report 2025", DateTime.UtcNow.AddMinutes(-2));
        var newer = ClipboardRecord.CreateText("瀛ｅ害鎶ュ憡 2026", DateTime.UtcNow.AddMinutes(-1));

        _repository.Insert(older);
        var newerResult = _repository.Insert(newer);

        var all = _repository.GetAll();
        Assert.Equal(2, all.Count);
        Assert.Equal(newerResult.Id, all[0].Id);
        Assert.Equal("瀛ｅ害鎶ュ憡 2026", all[0].TextContent);

        var search = _repository.Query(keyword: "report");
        Assert.Single(search);
        Assert.Equal("Report 2025", search[0].TextContent);

        Assert.Empty(_repository.Query(RecordKind.Image));
        Assert.Equal(2, _repository.Query(RecordKind.Text).Count);
        Assert.Equal(2, _repository.Query().Count);
    }

    [Fact]
    public void GetLastHash_IgnoresRecordsOfTheOtherKind()
    {
        var text = ClipboardRecord.CreateText("hello", DateTime.UtcNow.AddMinutes(-3));
        _repository.Insert(text);

        var image = CreateAndInsertImage("last-hash-image", DateTime.UtcNow.AddMinutes(-2));
        Assert.NotNull(image);

        Assert.Equal(text.ContentHash, _repository.GetLastHash(RecordKind.Text));
        Assert.Equal(image!.ContentHash, _repository.GetLastHash(RecordKind.Image));
    }

    [Fact]
    public void SameText_ProducesSameHashForConsecutiveDeduplication()
    {
        var first = ClipboardRecord.CreateText("repeat-me", DateTime.UtcNow.AddMinutes(-2));
        var second = ClipboardRecord.CreateText("repeat-me", DateTime.UtcNow.AddMinutes(-1));

        Assert.Equal(first.ContentHash, second.ContentHash);

        _repository.Insert(first);
        Assert.Equal(second.ContentHash, _repository.GetLastHash(RecordKind.Text));
    }

    [Fact]
    public void Query_WithKeyword_ExcludesImageRecords()
    {
        _repository.Insert(
            ClipboardRecord.CreateText("alpha report", DateTime.UtcNow.AddMinutes(-2)));
        CreateAndInsertImage("image-without-text", DateTime.UtcNow.AddMinutes(-1));

        var matches = _repository.Query(keyword: "report");

        var only = Assert.Single(matches);
        Assert.Equal(RecordKind.Text, only.Kind);
        Assert.Empty(_repository.Query(keyword: "no-such-keyword"));
    }

    [Fact]
    public void Delete_RemovesTextRecord()
    {
        var id = _repository.Insert(
            ClipboardRecord.CreateText("delete-text", DateTime.UtcNow.AddMinutes(-1))).Id;

        var result = _repository.Delete(id);

        Assert.Equal(DeleteStatus.Deleted, result.Status);
        Assert.Empty(_repository.GetAll());
        Assert.Empty(_repository.Query(RecordKind.Text));
    }

    [Fact]
    public void InsertImage_StoresRelativePathAndKeepsFile()
    {
        var image = CreateAndInsertImage("relative-path-image", DateTime.UtcNow.AddMinutes(-1));

        Assert.NotNull(image);
        Assert.StartsWith("images/", image!.ImageRelativePath, StringComparison.Ordinal);
        Assert.True(File.Exists(_paths.ResolveImagePath(image.ImageRelativePath!)));

        var stored = Assert.Single(_repository.Query(RecordKind.Image));
        Assert.Null(stored.TextContent);
        Assert.Equal(image.ContentHash, stored.ContentHash);
        Assert.Equal(image.ImageWidth, stored.ImageWidth);
        Assert.Equal(image.ImageHeight, stored.ImageHeight);
        Assert.Equal(image.ImageSizeBytes, stored.ImageSizeBytes);
    }

    [Fact]
    public void SetPinned_MovesPinnedRecordToTop()
    {
        var older = ClipboardRecord.CreateText("older", DateTime.UtcNow.AddMinutes(-2));
        var newer = ClipboardRecord.CreateText("newer", DateTime.UtcNow.AddMinutes(-1));
        var olderId = _repository.Insert(older).Id;
        var newerId = _repository.Insert(newer).Id;

        Assert.True(_repository.SetPinned(olderId, pinned: true));

        var all = _repository.GetAll();
        Assert.Equal(olderId, all[0].Id);
        Assert.True(all[0].Pinned);
        Assert.NotNull(all[0].PinnedAtUtcTicks);

        Assert.True(_repository.SetPinned(olderId, pinned: false));
        Assert.Equal(newerId, _repository.GetAll()[0].Id);
    }

    [Fact]
    public void Delete_RemovesRecordAndImageFile()
    {
        var image = CreateAndInsertImage("delete-me", DateTime.UtcNow.AddMinutes(-1));
        Assert.NotNull(image);
        var absolutePath = _paths.ResolveImagePath(image!.ImageRelativePath!);
        Assert.True(File.Exists(absolutePath));

        var result = _repository.Delete(image.Id);

        Assert.Equal(DeleteStatus.Deleted, result.Status);
        Assert.Null(result.FileCleanupFailure);
        Assert.Empty(_repository.GetAll());
        Assert.False(File.Exists(absolutePath));
    }

    [Fact]
    public void Insert_TrimsUnpinnedRecordsAndDeletesOldestImageFile()
    {
        var oldest = CreateAndInsertImage("trim-oldest", DateTime.UtcNow.AddMinutes(-5), maxUnpinnedRecords: 2);
        Assert.NotNull(oldest);
        var oldestPath = _paths.ResolveImagePath(oldest!.ImageRelativePath!);

        CreateAndInsertImage("trim-middle", DateTime.UtcNow.AddMinutes(-4), maxUnpinnedRecords: 2);
        var newest = CreateAndInsertImage("trim-newest", DateTime.UtcNow.AddMinutes(-3), maxUnpinnedRecords: 2);

        Assert.Equal(2, _repository.GetAll().Count);
        Assert.False(File.Exists(oldestPath));
        Assert.NotNull(newest);
        Assert.Equal(newest!.Id, _repository.GetAll()[0].Id);
    }

    [Fact]
    public void TrimUnpinned_DoesNotDeletePinnedRecords()
    {
        var pinned = ClipboardRecord.CreateText("keep me", DateTime.UtcNow.AddMinutes(-5));
        var pinnedId = _repository.Insert(pinned, maxUnpinnedRecords: 1).Id;
        Assert.True(_repository.SetPinned(pinnedId, pinned: true));

        _repository.Insert(ClipboardRecord.CreateText("a", DateTime.UtcNow.AddMinutes(-4)), maxUnpinnedRecords: 1);
        _repository.Insert(ClipboardRecord.CreateText("b", DateTime.UtcNow.AddMinutes(-3)), maxUnpinnedRecords: 1);

        var all = _repository.GetAll();
        Assert.Equal(2, all.Count);
        Assert.Equal(pinnedId, all[0].Id);
        Assert.Equal(1, _repository.CountUnpinned());
    }

    [Fact]
    public void Delete_ReturnsFileCleanupFailureInsteadOfIgnoringIt()
    {
        var image = CreateAndInsertImage("readonly-file", DateTime.UtcNow.AddMinutes(-1));
        Assert.NotNull(image);
        var absolutePath = _paths.ResolveImagePath(image!.ImageRelativePath!);

        File.SetAttributes(absolutePath, FileAttributes.ReadOnly);
        try
        {
            var result = _repository.Delete(image.Id);

            Assert.Equal(DeleteStatus.Deleted, result.Status);
            Assert.NotNull(result.FileCleanupFailure);
            Assert.False(string.IsNullOrWhiteSpace(result.FileCleanupFailure!.ErrorMessage));
            Assert.Equal(image.ImageRelativePath, result.FileCleanupFailure.RelativePath);
            Assert.True(File.Exists(absolutePath));
        }
        finally
        {
            File.SetAttributes(absolutePath, FileAttributes.Normal);
        }
    }

    [Fact]
    public void AppPaths_RejectsImagePathsOutsideDataDirectory()
    {
        Assert.Throws<ArgumentException>(() => _paths.ResolveImagePath("images/../../outside.png"));
        Assert.Throws<ArgumentException>(() => _paths.ResolveImagePath("other/outside.png"));
        Assert.Throws<ArgumentException>(() => _paths.ResolveImagePath(Path.GetFullPath("C:\\outside.png")));
    }

    [Fact]
    public void Insert_TrimsOldestUnpinnedAcrossTextAndImageKinds()
    {
        var oldestTextId = _repository.Insert(
            ClipboardRecord.CreateText("oldest-text", DateTime.UtcNow.AddMinutes(-6)),
            maxUnpinnedRecords: 3).Id;
        var middleImage = CreateAndInsertImage("middle-image", DateTime.UtcNow.AddMinutes(-5), maxUnpinnedRecords: 3);
        Assert.NotNull(middleImage);
        var newerTextId = _repository.Insert(
            ClipboardRecord.CreateText("newer-text", DateTime.UtcNow.AddMinutes(-4)),
            maxUnpinnedRecords: 3).Id;
        var newestTextId = _repository.Insert(
            ClipboardRecord.CreateText("newest-text", DateTime.UtcNow.AddMinutes(-3)),
            maxUnpinnedRecords: 3).Id;

        var all = _repository.GetAll();
        Assert.Equal(3, all.Count);
        Assert.DoesNotContain(all, record => record.Id == oldestTextId);
        Assert.Contains(all, record => record.Id == middleImage!.Id);
        Assert.Contains(all, record => record.Id == newerTextId);
        Assert.Contains(all, record => record.Id == newestTextId);
    }

    [Fact]
    public void Insert_ReportsTrimFileCleanupFailureAndDoesNotRetryIt()
    {
        var oldestImage = CreateAndInsertImage("trim-failure", DateTime.UtcNow.AddMinutes(-10), maxUnpinnedRecords: 2);
        Assert.NotNull(oldestImage);
        var imagePath = _paths.ResolveImagePath(oldestImage!.ImageRelativePath!);
        File.SetAttributes(imagePath, FileAttributes.ReadOnly);

        try
        {
            _repository.Insert(
                ClipboardRecord.CreateText("second", DateTime.UtcNow.AddMinutes(-9)),
                maxUnpinnedRecords: 2);
            var third = _repository.Insert(
                ClipboardRecord.CreateText("third", DateTime.UtcNow.AddMinutes(-8)),
                maxUnpinnedRecords: 2);

            Assert.Equal(2, _repository.GetAll().Count);
            Assert.True(third.FileCleanup.HasFailures);
            Assert.Contains(
                third.FileCleanup.Failures,
                failure => failure.RelativePath == oldestImage.ImageRelativePath);
            Assert.True(File.Exists(imagePath));

            // 记录已从数据库删除，孤儿文件不会被下一次插入反复尝试清理。
            var fourth = _repository.Insert(
                ClipboardRecord.CreateText("fourth", DateTime.UtcNow.AddMinutes(-7)),
                maxUnpinnedRecords: 2);
            Assert.False(fourth.FileCleanup.HasFailures);
            Assert.True(File.Exists(imagePath));
        }
        finally
        {
            File.SetAttributes(imagePath, FileAttributes.Normal);
        }
    }

    [Fact]
    public void Delete_KeepsSharedPngFileUntilLastReferencingRecordIsRemoved()
    {
        var first = CreateAndInsertImage("shared-bytes", DateTime.UtcNow.AddMinutes(-2));
        var second = CreateAndInsertImage("shared-bytes", DateTime.UtcNow.AddMinutes(-1));
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first!.ImageRelativePath, second!.ImageRelativePath);

        var imagePath = _paths.ResolveImagePath(first.ImageRelativePath!);
        Assert.True(File.Exists(imagePath));

        var firstDelete = _repository.Delete(first.Id);
        Assert.Equal(DeleteStatus.Deleted, firstDelete.Status);
        Assert.Null(firstDelete.FileCleanupFailure);
        Assert.True(File.Exists(imagePath));

        var secondDelete = _repository.Delete(second.Id);
        Assert.Equal(DeleteStatus.Deleted, secondDelete.Status);
        Assert.False(File.Exists(imagePath));
        Assert.Empty(_repository.GetAll());
    }

    private ClipboardRecord? CreateAndInsertImage(
        string content,
        DateTime createdAtUtc,
        int maxUnpinnedRecords = RecordRepository.DefaultMaxUnpinnedRecords)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        var saved = _imageStore.SavePng(bytes, createdAtUtc.ToLocalTime());
        var record = ClipboardRecord.CreateImage(
            saved.RelativePath,
            width: 12,
            height: 8,
            sizeBytes: bytes.Length,
            contentHash: saved.ContentHash,
            createdAtUtc: createdAtUtc);

        _repository.Insert(record, maxUnpinnedRecords);
        return record;
    }
}
