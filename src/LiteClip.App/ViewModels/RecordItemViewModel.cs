using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;
using LiteClip.App.Images;
using LiteClip.App.Models;
using LiteClip.App.Storage;

namespace LiteClip.App.ViewModels;

/// <summary>单条历史记录的显示模型。缩略图按需加载一次，移除时释放引用。</summary>
public sealed class RecordItemViewModel : INotifyPropertyChanged
{
    private const int PreviewLength = 300;
    private const int ToolTipLength = 2000;

    private readonly AppPaths _paths;
    private readonly ThumbnailService _thumbnailService;
    private BitmapSource? _thumbnail;
    private string _thumbnailMessage = "加载中…";
    private bool _thumbnailRequested;

    public RecordItemViewModel(
        ClipboardRecord record,
        AppPaths paths,
        ThumbnailService thumbnailService)
    {
        Record = record ?? throw new ArgumentNullException(nameof(record));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _thumbnailService = thumbnailService ?? throw new ArgumentNullException(nameof(thumbnailService));
    }

    public ClipboardRecord Record { get; }

    public long Id => Record.Id;

    public bool IsText => Record.Kind == RecordKind.Text;

    public bool IsImage => Record.Kind == RecordKind.Image;

    public bool IsPinned => Record.Pinned;

    public string TypeLabel => IsText ? "文本" : "图片";

    public string PinActionText => Record.Pinned ? "取消置顶" : "置顶";

    public string TextPreview => Record.TextContent is { } text ? BuildPreview(text) : string.Empty;

    public string TextToolTip => BuildToolTip(Record.TextContent);

    public string ImageDimensions => Record is { ImageWidth: int width, ImageHeight: int height }
        ? $"{width} × {height} px"
        : "尺寸未知";

    public string TimeText => Record.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    public BitmapSource? Thumbnail => _thumbnail;

    public string ThumbnailMessage => _thumbnailMessage;

    public bool HasThumbnail => _thumbnail is not null;

    public bool ShowThumbnailMessage => IsImage && _thumbnail is null;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>首次显示图片记录时加载缩略图；重复调用不会再读文件。</summary>
    public async Task EnsureThumbnailAsync()
    {
        if (!IsImage || _thumbnailRequested)
        {
            return;
        }

        _thumbnailRequested = true;

        try
        {
            if (string.IsNullOrWhiteSpace(Record.ImageRelativePath))
            {
                SetThumbnailMessage("图片路径缺失");
                return;
            }

            string absolutePath;
            try
            {
                absolutePath = _paths.ResolveImagePath(Record.ImageRelativePath);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                SetThumbnailMessage("图片路径无效");
                return;
            }

            var width = Record.ImageWidth ?? 0;
            var height = Record.ImageHeight ?? 0;
            var result = await Task.Run(() => _thumbnailService.Load(absolutePath, width, height));

            switch (result.Status)
            {
                case ThumbnailStatus.Success when result.Image is not null:
                    _thumbnail = result.Image;
                    OnPropertyChanged(nameof(Thumbnail));
                    OnPropertyChanged(nameof(HasThumbnail));
                    SetThumbnailMessage(string.Empty);
                    break;

                case ThumbnailStatus.Missing:
                    SetThumbnailMessage("图片文件缺失");
                    break;

                default:
                    SetThumbnailMessage("图片加载失败");
                    break;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetThumbnailMessage("图片加载失败");
        }
    }

    /// <summary>置顶状态在数据库更新成功后调用，用于刷新按钮文字与置顶标记。</summary>
    public void NotifyPinChanged()
    {
        OnPropertyChanged(nameof(IsPinned));
        OnPropertyChanged(nameof(PinActionText));
    }

    /// <summary>记录被移出列表时释放位图引用，避免内存持续占用。</summary>
    public void Release()
    {
        _thumbnail = null;
        _thumbnailRequested = false;
        _thumbnailMessage = "加载中…";

        OnPropertyChanged(nameof(Thumbnail));
        OnPropertyChanged(nameof(HasThumbnail));
        OnPropertyChanged(nameof(ShowThumbnailMessage));
        OnPropertyChanged(nameof(ThumbnailMessage));
    }

    private void SetThumbnailMessage(string message)
    {
        _thumbnailMessage = message;
        OnPropertyChanged(nameof(ThumbnailMessage));
        OnPropertyChanged(nameof(ShowThumbnailMessage));
    }

    private static string BuildPreview(string text)
    {
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return normalized.Length <= PreviewLength
            ? normalized
            : normalized[..PreviewLength] + "…";
    }

    private static string BuildToolTip(string? text)
    {
        if (text is null)
        {
            return string.Empty;
        }

        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return normalized.Length <= ToolTipLength
            ? normalized
            : normalized[..ToolTipLength] + "\n…（仅显示前 " + ToolTipLength.ToString("N0") + " 个字符）";
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
