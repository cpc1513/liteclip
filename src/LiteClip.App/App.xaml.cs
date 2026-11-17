using System.ComponentModel;
using System.Windows;
using LiteClip.App.Images;
using LiteClip.App.Services;
using LiteClip.App.Storage;
using LiteClip.App.ViewModels;

namespace LiteClip.App;

public partial class App : Application
{
    private ClipboardMonitor? _monitor;
    private ClipboardIngestService? _ingestService;
    private TrayIconService? _trayIcon;
    private MainWindow? _mainWindow;
    private bool _isExiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            var paths = new AppPaths();
            new DatabaseInitializer(paths).Initialize();

            var imageFileStore = new ImageFileStore(paths);
            var repository = new RecordRepository(paths, imageFileStore);
            var writeGuard = new ClipboardWriteGuard();
            var ingestService = new ClipboardIngestService(
                repository,
                imageFileStore,
                writeGuard,
                Dispatcher);
            _ingestService = ingestService;

            var viewModel = new MainViewModel(
                paths,
                repository,
                new ThumbnailService(),
                ingestService,
                new ClipboardWriter(writeGuard));

            var mainWindow = new MainWindow(viewModel);
            _mainWindow = mainWindow;
            MainWindow = mainWindow;
            mainWindow.Closing += OnMainWindowClosing;
            mainWindow.Show();

            _trayIcon = new TrayIconService(ShowMainWindow, ExitApplication);
            SessionEnding += (_, _) => _isExiting = true;

            _ = viewModel.LoadAsync();

            _monitor = new ClipboardMonitor();
            _monitor.ClipboardChanged += (_, _) => ingestService.NotifyClipboardChanged();
            _monitor.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"轻剪 LiteClip 启动失败：{ex.Message}",
                "轻剪 LiteClip",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_isExiting)
        {
            return;
        }

        // 关闭按钮隐藏到托盘，继续监听剪贴板；退出请使用托盘菜单。
        e.Cancel = true;
        _mainWindow?.Hide();
        _trayIcon?.NotifyHidden();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
    }

    private void ExitApplication()
    {
        _isExiting = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayIcon?.Dispose();
        _monitor?.Dispose();
        _ingestService?.Dispose();
        base.OnExit(e);
    }
}
