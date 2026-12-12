using System.Net.Http;
using GitHubAccelerator.App.Tray;
using GitHubAccelerator.App.ViewModels;
using GitHubAccelerator.Core.Config;
using GitHubAccelerator.Core.Dns;
using GitHubAccelerator.Core.Hosts;
using GitHubAccelerator.Core.Infrastructure;
using GitHubAccelerator.Core.Probing;
using GitHubAccelerator.Core.Services;

namespace GitHubAccelerator.App;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private MainViewModel? _viewModel;
    private MainWindow? _window;
    private TrayIconController? _tray;

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(
            initiallyOwned: true,
            name: @"Global\GitHubAccelerator.SingleInstance",
            createdNew: out var createdNew);

        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "GitHub 加速器已在运行，请在系统托盘中打开。",
                "GitHub 加速器",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            Shutdown();
            return;
        }

        var fileLogger = new FileLogger(AppPaths.LogDirectory);
        var logger = new ObservableLogger(fileLogger);
        var config = ConfigStore.Load(AppPaths.ConfigPath);

        var http = new HttpClient(new SocketsHttpHandler { UseProxy = false })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        var hosts = new HostsFileManager(AppPaths.HostsPath, AppPaths.BackupDirectory, logger);
        var service = new AcceleratorService(
            new DohIpResolver(http, logger),
            new IpProbe(),
            hosts,
            new DnsFlushService(logger),
            new HttpVerifier(http, logger),
            logger,
            config);

        _viewModel = new MainViewModel(service, hosts, config, AppPaths.ConfigPath, logger);
        _window = new MainWindow(_viewModel);
        MainWindow = _window;

        _tray = new TrayIconController(
            showWindow: ShowMainWindow,
            toggle: () => _viewModel.ToggleCommand.Execute(null),
            exit: ExitApplication,
            enabled: _viewModel.IsEnabled);

        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.IsEnabled))
            {
                _tray?.SetEnabled(_viewModel.IsEnabled);
            }
        };

        _window.HiddenToTray += (_, _) => _tray?.ShowMinimizedBalloon();
        _window.Show();
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        _tray?.Dispose();
        _tray = null;
        _viewModel?.Shutdown();

        if (_singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        base.OnExit(e);
    }

    private void ShowMainWindow()
    {
        if (_window is null)
        {
            return;
        }

        _window.Show();
        if (_window.WindowState == System.Windows.WindowState.Minimized)
        {
            _window.WindowState = System.Windows.WindowState.Normal;
        }

        _window.Activate();
    }

    private void ExitApplication()
    {
        if (_window is not null)
        {
            _window.AllowClose = true;
        }

        _viewModel?.Shutdown();
        _tray?.Dispose();
        _tray = null;
        Shutdown();
    }
}
