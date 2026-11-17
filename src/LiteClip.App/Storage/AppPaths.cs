using System.IO;

namespace LiteClip.App.Storage;

/// <summary>应用的本地数据路径。数据目录始终位于源码目录之外。</summary>
public sealed class AppPaths
{
    public const string DatabaseFileName = "cliphistory.db";
    public const string ImagesFolderName = "images";

    public AppPaths(string? rootDirectory = null)
    {
        var root = string.IsNullOrWhiteSpace(rootDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LiteClip")
            : rootDirectory;

        RootDirectory = Path.GetFullPath(root);
    }

    public string RootDirectory { get; }

    public string DatabasePath => Path.Combine(RootDirectory, DatabaseFileName);

    public string ImagesDirectory => Path.Combine(RootDirectory, ImagesFolderName);

    public void EnsureCreated()
    {
        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(ImagesDirectory);
    }

    /// <summary>把数据库中的相对路径解析为绝对路径，并拒绝跳出图片目录的路径。</summary>
    public string ResolveImagePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new ArgumentException("图片相对路径不能为空。", nameof(relativePath));
        }

        var normalized = relativePath.Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalized))
        {
            throw new ArgumentException("图片路径必须是相对路径。", nameof(relativePath));
        }

        var imagesRoot = Path.GetFullPath(ImagesDirectory);
        var fullPath = Path.GetFullPath(Path.Combine(RootDirectory, normalized));
        var requiredPrefix = imagesRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(requiredPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("图片路径超出数据目录范围。", nameof(relativePath));
        }

        return fullPath;
    }
}
