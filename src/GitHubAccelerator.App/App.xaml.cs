using System.Net.Http;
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
    private MainViewModel? _viewModel;

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);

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

        var window = new MainWindow(_viewModel);
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        _viewModel?.Shutdown();
        base.OnExit(e);
    }
}
