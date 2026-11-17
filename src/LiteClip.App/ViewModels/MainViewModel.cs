using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using LiteClip.App.Images;
using LiteClip.App.Infrastructure;
using LiteClip.App.Models;
using LiteClip.App.Services;
using LiteClip.App.Storage;

namespace LiteClip.App.ViewModels;

public sealed record RecordFilterOption(string Label, RecordKind? Kind);

/// <summary>时间筛选：Days 为 null 表示全部；0 表示今天；其余表示含今天在内的最近 N 天。</summary>
public sealed record TimeFilterOption(string Label, int? Days);

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly AppPaths _paths;
    private readonly RecordRepository _repository;
    private readonly ThumbnailService _thumbnailService;
    private readonly ClipboardWriter _clipboardWriter;
    private readonly List<RecordItemViewModel> _allRecords = new();
    private RecordFilterOption _selectedFilter;
    private TimeFilterOption _selectedTimeFilter;
    private string _searchKeyword = string.Empty;
    private string _statusMessage = string.Empty;
    private bool _statusIsError;

    public MainViewModel(
        AppPaths paths,
        RecordRepository repository,
        ThumbnailService thumbnailService,
        ClipboardIngestService ingestService,
        ClipboardWriter clipboardWriter)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _thumbnailService = thumbnailService ?? throw new ArgumentNullException(nameof(thumbnailService));
        _clipboardWriter = clipboardWriter ?? throw new ArgumentNullException(nameof(clipboardWriter));
        ArgumentNullException.ThrowIfNull(ingestService);

        FilterOptions = new[]
        {
            new RecordFilterOption("全部", null),
            new RecordFilterOption("文本", RecordKind.Text),
            new RecordFilterOption("图片", RecordKind.Image)
        };
        _selectedFilter = FilterOptions[0];

        TimeFilterOptions = new[]
        {
            new TimeFilterOption("全部时间", null),
            new TimeFilterOption("今天", 0),
            new TimeFilterOption("最近 7 天", 7),
            new TimeFilterOption("最近 30 天", 30)
        };
        _selectedTimeFilter = TimeFilterOptions[0];

        CopyCommand = new RelayCommand(parameter =>
        {
            if (parameter is RecordItemViewModel item)
            {
                _ = CopyAsync(item);
            }
        });
        TogglePinCommand = new RelayCommand(parameter =>
        {
            if (parameter is RecordItemViewModel item)
            {
                _ = TogglePinAsync(item);
            }
        });
        DeleteCommand = new RelayCommand(parameter =>
        {
            if (parameter is RecordItemViewModel item)
            {
                _ = DeleteAsync(item);
            }
        });

        ingestService.RecordAdded += OnRecordAdded;
        ingestService.StatusMessage += OnIngestStatusMessage;
        Records.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    public ObservableCollection<RecordItemViewModel> Records { get; } = new();

    public IReadOnlyList<RecordFilterOption> FilterOptions { get; }

    public IReadOnlyList<TimeFilterOption> TimeFilterOptions { get; }

    public ICommand CopyCommand { get; }

    public ICommand TogglePinCommand { get; }

    public ICommand DeleteCommand { get; }

    public bool IsEmpty => Records.Count == 0;

    public string EmptyMessage => _allRecords.Count == 0
        ? "剪贴板历史为空。复制文本或图片后会自动出现在这里。"
        : "没有符合当前筛选或搜索条件的记录。";

    public RecordFilterOption SelectedFilter
    {
        get => _selectedFilter;
        set
        {
            if (value is null || ReferenceEquals(value, _selectedFilter))
            {
                return;
            }

            _selectedFilter = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public TimeFilterOption SelectedTimeFilter
    {
        get => _selectedTimeFilter;
        set
        {
            if (value is null || ReferenceEquals(value, _selectedTimeFilter))
            {
                return;
            }

            _selectedTimeFilter = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public string SearchKeyword
    {
        get => _searchKeyword;
        set
        {
            if (SetField(ref _searchKeyword, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(IsSearchEmpty));
                ApplyFilter();
            }
        }
    }

    public bool IsSearchEmpty => string.IsNullOrWhiteSpace(SearchKeyword);

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetField(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public bool StatusIsError
    {
        get => _statusIsError;
        private set => SetField(ref _statusIsError, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public async Task LoadAsync()
    {
        try
        {
            var records = await Task.Run(_repository.GetAll);

            _allRecords.Clear();
            foreach (var record in records)
            {
                _allRecords.Add(new RecordItemViewModel(record, _paths, _thumbnailService));
            }

            ApplyFilter();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetStatus($"读取历史记录失败：{ex.Message}", isError: true);
        }
    }

    private void ApplyFilter()
    {
        IEnumerable<RecordItemViewModel> query = _allRecords;

        if (SelectedFilter.Kind is RecordKind kind)
        {
            query = query.Where(item => item.Record.Kind == kind);
        }

        if (SelectedTimeFilter.Days is int days)
        {
            // 按本地日期筛选，包含今天：今天为当天，最近 N 天为含今天在内的 N 个自然日。
            var cutoff = days == 0 ? DateTime.Today : DateTime.Today.AddDays(-(days - 1));
            query = query.Where(item => item.Record.CreatedAtUtc.ToLocalTime().Date >= cutoff);
        }

        var keyword = SearchKeyword.Trim();
        if (keyword.Length > 0)
        {
            // 关键字只匹配文本内容，图片记录不参与搜索。
            query = query.Where(item =>
                item.IsText
                && item.Record.TextContent is not null
                && item.Record.TextContent.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        var sorted = query
            .OrderByDescending(item => item.Record.Pinned)
            .ThenByDescending(item => item.Record.CreatedAtUtcTicks)
            .ThenByDescending(item => item.Id)
            .ToList();

        Records.Clear();
        foreach (var item in sorted)
        {
            Records.Add(item);
        }

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyMessage));
    }

    private async Task CopyAsync(RecordItemViewModel item)
    {
        if (item.IsText)
        {
            var text = item.Record.TextContent;
            if (text is null)
            {
                SetStatus("文本内容缺失，无法复制。", isError: true);
                return;
            }

            try
            {
                _clipboardWriter.WriteText(text, item.Record.ContentHash);
                SetStatus("文本已复制。", isError: false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                SetStatus($"文本复制失败：{ex.Message}", isError: true);
            }

            return;
        }

        if (string.IsNullOrWhiteSpace(item.Record.ImageRelativePath))
        {
            SetStatus("图片路径缺失，无法复制。", isError: true);
            return;
        }

        string absolutePath;
        try
        {
            absolutePath = _paths.ResolveImagePath(item.Record.ImageRelativePath);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetStatus($"图片路径无效：{ex.Message}", isError: true);
            return;
        }

        // 全分辨率解码原始 PNG，不使用缩略图。maxSize 传 null 表示不缩小。
        var result = await Task.Run(() => _thumbnailService.Load(absolutePath, 0, 0, maxSize: null));

        if (result.Status == ThumbnailStatus.Missing)
        {
            SetStatus("图片文件缺失，无法复制。", isError: true);
            return;
        }

        if (result.Status != ThumbnailStatus.Success || result.Image is null)
        {
            SetStatus($"图片加载失败：{result.ErrorMessage ?? "未知错误"}", isError: true);
            return;
        }

        try
        {
            _clipboardWriter.WriteImage(result.Image, item.Record.ContentHash);
            SetStatus("图片已复制。", isError: false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetStatus($"图片复制失败：{ex.Message}", isError: true);
        }
    }

    private async Task TogglePinAsync(RecordItemViewModel item)
    {
        var targetPinned = !item.Record.Pinned;

        try
        {
            var updated = await Task.Run(() => _repository.SetPinned(item.Id, targetPinned));
            if (!updated)
            {
                SetStatus("记录不存在，可能已被删除。", isError: true);
                return;
            }

            item.Record.Pinned = targetPinned;
            item.NotifyPinChanged();
            ApplyFilter();
            SetStatus(targetPinned ? "记录已置顶。" : "已取消置顶。", isError: false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetStatus($"{(targetPinned ? "置顶" : "取消置顶")}失败：{ex.Message}", isError: true);
        }
    }

    private async Task DeleteAsync(RecordItemViewModel item)
    {
        try
        {
            var result = await Task.Run(() => _repository.Delete(item.Id));

            RemoveItem(item);

            if (result.Status == DeleteStatus.NotFound)
            {
                SetStatus("记录不存在，可能已被删除。", isError: true);
                return;
            }

            if (result.FileCleanupFailure is { } failure)
            {
                SetStatus($"记录已删除，但图片文件清理失败：{failure.ErrorMessage}", isError: true);
                return;
            }

            SetStatus("记录已删除。", isError: false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetStatus($"删除失败：{ex.Message}", isError: true);
        }
    }

    private void OnRecordAdded(object? sender, ClipboardRecordAddedEventArgs e)
    {
        foreach (var removed in e.InsertResult.RemovedRecords)
        {
            var existing = _allRecords.FirstOrDefault(item => item.Id == removed.Id);
            if (existing is not null)
            {
                RemoveItem(existing);
            }
        }

        _allRecords.Add(new RecordItemViewModel(e.Record, _paths, _thumbnailService));
        ApplyFilter();
    }

    private void RemoveItem(RecordItemViewModel item)
    {
        item.Release();
        _allRecords.Remove(item);
        Records.Remove(item);
        OnPropertyChanged(nameof(EmptyMessage));
    }

    private void OnIngestStatusMessage(object? sender, IngestStatusEventArgs e)
    {
        SetStatus(e.Message, e.IsError);
    }

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        StatusIsError = isError;
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
