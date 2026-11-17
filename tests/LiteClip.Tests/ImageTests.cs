using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiteClip.App.Images;
using LiteClip.App.Models;
using LiteClip.App.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LiteClip.Tests;

/// <summary>
/// 图片存储与容量清理测试。全部使用临时目录和程序生成的简单 PNG，
/// 不读取用户真实图片，也不依赖系统剪贴板。
/// </summary>
public sealed class ImageTests : IDisposable
{
    private readonly string _root;
    private readonly AppPaths _paths;
    private readonly ImageFileStore _imageStore;
    private readonly RecordRepository _repository;

    public ImageTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "LiteClipImageTests", Guid.NewGuid().ToString("N"));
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
    public void SameImageBytes_ProduceSameHashAndReuseOnePngFile()
    {
        var firstPng = CreatePng(12, 8, seed: 1);
        var secondPng = CreatePng(12, 8, seed: 1);
        Assert.Equal(firstPng, secondPng);

        var first = _imageStore.SavePng(firstPng, DateTime.Now.AddMinutes(-2));
        var second = _imageStore.SavePng(secondPng, DateTime.Now.AddMinutes(-1));

        Assert.Equal(first.ContentHash, second.ContentHash);
        Assert.Equal(first.RelativePath, second.RelativePath);
        Assert.True(first.CreatedNew);
        Assert.False(second.CreatedNew);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(first.AbsolutePath)!));

        var record = ClipboardRecord.CreateImage(
            first.RelativePath,
            width: 12,
            height: 8,
            sizeBytes: firstPng.Length,
            contentHash: first.ContentHash);
        _repository.Insert(record);

        // 连续去重依赖“最近一条同类型记录哈希”，同一图片的哈希必须稳定一致。
        Assert.Equal(first.ContentHash, _repository.GetLastHash(RecordKind.Image));
    }

    [Fact]
    public void DifferentImages_ProduceDifferentHashesAndSeparateRecords()
    {
        var firstPng = CreatePng(12, 8, seed: 1);
        var secondPng = CreatePng(12, 8, seed: 2);
        Assert.NotEqual(firstPng, secondPng);

        var first = _imageStore.SavePng(firstPng, DateTime.Now.AddMinutes(-2));
        var second = _imageStore.SavePng(secondPng, DateTime.Now.AddMinutes(-1));

        Assert.NotEqual(first.ContentHash, second.ContentHash);
        Assert.NotEqual(first.RelativePath, second.RelativePath);

        _repository.Insert(ClipboardRecord.CreateImage(
            first.RelativePath, 12, 8, firstPng.Length, first.ContentHash, DateTime.UtcNow.AddMinutes(-2)));
        _repository.Insert(ClipboardRecord.CreateImage(
            second.RelativePath, 12, 8, secondPng.Length, second.ContentHash, DateTime.UtcNow.AddMinutes(-1)));

        var images = _repository.Query(RecordKind.Image);
        Assert.Equal(2, images.Count);
        Assert.Equal(2, images.Select(record => record.ImageRelativePath).Distinct().Count());
        Assert.Equal(2, images.Select(record => record.ContentHash).Distinct().Count());
    }

    [Fact]
    public void ImageRecord_RoundTripsKindPathDimensionsAndHash()
    {
        const int width = 13;
        const int height = 7;
        var png = CreatePng(width, height, seed: 3);
        var saved = _imageStore.SavePng(png, DateTime.Now.AddMinutes(-1));

        var record = ClipboardRecord.CreateImage(
            saved.RelativePath,
            width,
            height,
            png.Length,
            saved.ContentHash,
            DateTime.UtcNow.AddMinutes(-1));
        var id = _repository.Insert(record).Id;

        var stored = Assert.Single(_repository.GetAll());
        Assert.Equal(id, stored.Id);
        Assert.Equal(RecordKind.Image, stored.Kind);
        Assert.Null(stored.TextContent);
        Assert.Equal(saved.RelativePath, stored.ImageRelativePath);
        Assert.Equal(width, stored.ImageWidth);
        Assert.Equal(height, stored.ImageHeight);
        Assert.Equal(png.Length, stored.ImageSizeBytes);
        Assert.Equal(saved.ContentHash, stored.ContentHash);
        Assert.True(File.Exists(_paths.ResolveImagePath(stored.ImageRelativePath!)));
    }

    [Fact]
    public void CapacityTrim_KeepsPinnedImageAndDeletesUnpinnedPng()
    {
        var pinned = CreateImageRecord(seed: 10, DateTime.UtcNow.AddMinutes(-5), out var pinnedPath, maxUnpinnedRecords: 2);
        Assert.True(_repository.SetPinned(pinned.Id, pinned: true));

        var unpinned = CreateImageRecord(seed: 11, DateTime.UtcNow.AddMinutes(-4), out var unpinnedPath, maxUnpinnedRecords: 2);
        _repository.Insert(
            ClipboardRecord.CreateText("middle-text", DateTime.UtcNow.AddMinutes(-3)),
            maxUnpinnedRecords: 2);
        var newest = CreateImageRecord(seed: 12, DateTime.UtcNow.AddMinutes(-2), out _, maxUnpinnedRecords: 2);

        Assert.True(File.Exists(pinnedPath));
        Assert.False(File.Exists(unpinnedPath));

        var all = _repository.GetAll();
        Assert.Equal(3, all.Count);
        Assert.Contains(all, record => record.Id == pinned.Id && record.Pinned);
        Assert.DoesNotContain(all, record => record.Id == unpinned.Id);
        Assert.Contains(all, record => record.Id == newest.Id);
    }

    [Fact]
    public void Delete_RemovesImageRecordAndItsPngFile()
    {
        var image = CreateImageRecord(seed: 20, DateTime.UtcNow.AddMinutes(-1), out var imagePath);

        var result = _repository.Delete(image.Id);

        Assert.Equal(DeleteStatus.Deleted, result.Status);
        Assert.Null(result.FileCleanupFailure);
        Assert.Empty(_repository.GetAll());
        Assert.False(File.Exists(imagePath));
    }

    [Fact]
    public void MissingImageFile_DoesNotBreakDatabaseOrOtherRecords()
    {
        var first = CreateImageRecord(seed: 30, DateTime.UtcNow.AddMinutes(-2), out var firstPath);
        var second = CreateImageRecord(seed: 31, DateTime.UtcNow.AddMinutes(-1), out var secondPath);

        File.Delete(firstPath);
        Assert.False(File.Exists(firstPath));

        var all = _repository.GetAll();
        Assert.Equal(2, all.Count);
        Assert.Equal(2, _repository.Query(RecordKind.Image).Count);
        Assert.True(File.Exists(secondPath));

        var deleteFirst = _repository.Delete(first.Id);
        Assert.Equal(DeleteStatus.Deleted, deleteFirst.Status);
        Assert.Null(deleteFirst.FileCleanupFailure);

        var remaining = Assert.Single(_repository.GetAll());
        Assert.Equal(second.Id, remaining.Id);
        Assert.True(File.Exists(secondPath));
    }

    private ClipboardRecord CreateImageRecord(
        int seed,
        DateTime createdAtUtc,
        out string absolutePath,
        int maxUnpinnedRecords = RecordRepository.DefaultMaxUnpinnedRecords)
    {
        const int width = 14;
        const int height = 9;

        var png = CreatePng(width, height, seed);
        var saved = _imageStore.SavePng(png, createdAtUtc.ToLocalTime());
        absolutePath = _paths.ResolveImagePath(saved.RelativePath);

        var record = ClipboardRecord.CreateImage(
            saved.RelativePath,
            width,
            height,
            png.Length,
            saved.ContentHash,
            createdAtUtc);
        _repository.Insert(record, maxUnpinnedRecords);
        return record;
    }

    /// <summary>在 STA 线程生成确定性的简单 PNG，避免依赖用户图片或外部文件。</summary>
    private static byte[] CreatePng(int width, int height, int seed)
    {
        byte[]? png = null;
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            try
            {
                var pixels = new byte[width * height * 4];
                new Random(seed).NextBytes(pixels);
                for (var index = 3; index < pixels.Length; index += 4)
                {
                    pixels[index] = 255;
                }

                var bitmap = BitmapSource.Create(
                    width,
                    height,
                    96,
                    96,
                    PixelFormats.Bgra32,
                    palette: null,
                    pixels,
                    stride: width * 4);
                bitmap.Freeze();

                png = ImageConverter.EncodePng(bitmap);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw new InvalidOperationException("生成测试 PNG 失败。", failure);
        }

        return png!;
    }
}
