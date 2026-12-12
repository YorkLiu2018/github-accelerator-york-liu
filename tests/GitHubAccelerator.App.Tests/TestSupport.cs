using System.IO;
using System.Net;
using System.Runtime.ExceptionServices;
using GitHubAccelerator.App.ViewModels;
using GitHubAccelerator.Core;
using GitHubAccelerator.Core.Config;
using GitHubAccelerator.Core.Dns;
using GitHubAccelerator.Core.Hosts;
using GitHubAccelerator.Core.Infrastructure;
using GitHubAccelerator.Core.Models;
using GitHubAccelerator.Core.Probing;
using GitHubAccelerator.Core.Services;

namespace GitHubAccelerator.App.Tests;

internal sealed class VmHarness : IDisposable
{
    public VmHarness(string initialHostsText = "# base\r\n")
    {
        Root = Path.Combine(Path.GetTempPath(), "ghaccel-app-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        HostsPath = Path.Combine(Root, "hosts");
        File.WriteAllText(HostsPath, initialHostsText);
        ConfigPath = Path.Combine(Root, "config.json");

        var config = new AppConfig();
        Hosts = new HostsFileManager(HostsPath, Path.Combine(Root, "backups"), NullLogger.Instance);
        Service = new AcceleratorService(
            Resolver,
            Probe,
            Hosts,
            Flush,
            Verifier,
            NullLogger.Instance,
            config,
            DomainCatalog.All);
        ViewModel = new MainViewModel(
            Service,
            Hosts,
            config,
            ConfigPath,
            new ObservableLogger(NullLogger.Instance));
    }

    public string Root { get; }

    public string HostsPath { get; }

    public string ConfigPath { get; }

    public FakeResolver Resolver { get; } = new();

    public FakeProbe Probe { get; } = new();

    public FakeFlush Flush { get; } = new();

    public FakeVerifier Verifier { get; } = new();

    public HostsFileManager Hosts { get; }

    public AcceleratorService Service { get; }

    public MainViewModel ViewModel { get; }

    public void Dispose()
    {
        ViewModel.Shutdown();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

internal sealed class FakeResolver : IIpResolver
{
    public Dictionary<string, IReadOnlyList<IPAddress>> Answers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<IReadOnlyList<IPAddress>> ResolveAsync(DomainSpec domain, bool includeIpv6, CancellationToken ct)
    {
        if (Answers.TryGetValue(domain.Host, out var answers))
        {
            return Task.FromResult(answers);
        }

        IReadOnlyList<IPAddress> seeds = domain.SeedIps
            .Select(IPAddress.Parse)
            .Take(1)
            .ToArray();
        return Task.FromResult(seeds);
    }
}

internal sealed class FakeProbe : IIpProbe
{
    public HashSet<IPAddress> FailedTcp { get; } = new();

    public HashSet<IPAddress> FailedTls { get; } = new();

    public Task<IpProbeResult> ProbeHttpsAsync(DomainSpec domain, IPAddress ip, CancellationToken ct)
    {
        if (FailedTcp.Contains(ip))
        {
            return Task.FromResult(new IpProbeResult(domain.Host, ip, ProbeState.TcpFailed, 0, 0, 0));
        }

        if (FailedTls.Contains(ip))
        {
            return Task.FromResult(new IpProbeResult(domain.Host, ip, ProbeState.TlsFailed, 20, 0, 20));
        }

        var state = domain.Kind == DomainKind.Ssh ? ProbeState.SshBannerOk : ProbeState.Ok;
        return Task.FromResult(new IpProbeResult(domain.Host, ip, state, 10, 30, 40));
    }

    public Task<bool> ProbePort22Async(IPAddress ip, CancellationToken ct) => Task.FromResult(true);
}

internal sealed class FakeFlush : IDnsFlushService
{
    public int Calls { get; set; }

    public Task<bool> FlushAsync(CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(true);
    }
}

internal sealed class FakeVerifier : IHttpVerifier
{
    public int Calls { get; set; }

    public Task<IReadOnlyList<VerifyCheck>> VerifyAsync(CancellationToken ct)
    {
        Calls++;
        IReadOnlyList<VerifyCheck> checks = new[]
        {
            new VerifyCheck("https://github.com/robots.txt", true, 200, 10, null),
        };
        return Task.FromResult(checks);
    }
}

internal static class TestHelpers
{
    public static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();

        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}
