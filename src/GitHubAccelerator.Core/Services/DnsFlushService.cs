using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using GitHubAccelerator.Core.Infrastructure;

namespace GitHubAccelerator.Core.Services;

public sealed class DnsFlushService : IDnsFlushService
{
    private readonly IAppLogger _logger;

    public DnsFlushService(IAppLogger logger) => _logger = logger;

    public async Task<bool> FlushAsync(CancellationToken ct)
    {
        var ipconfigOk = false;
        try
        {
            using var process = Process.Start(new ProcessStartInfo("ipconfig", "/flushdns")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });

            if (process is not null)
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                ipconfigOk = process.ExitCode == 0;
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            _logger.Warn($"ipconfig /flushdns 失败: {ex.Message}");
        }

        var apiOk = false;
        try
        {
            apiOk = DnsFlushResolverCache();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _logger.Warn($"DnsFlushResolverCache 不可用: {ex.Message}");
        }

        if (!ipconfigOk && !apiOk)
        {
            _logger.Warn("DNS 缓存刷新失败");
        }

        return ipconfigOk || apiOk;
    }

    [DllImport("dnsapi.dll", SetLastError = true)]
    private static extern bool DnsFlushResolverCache();
}
