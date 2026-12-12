using System.Net.Http;
using GitHubAccelerator.Core.Config;
using GitHubAccelerator.Core.Dns;
using GitHubAccelerator.Core.Hosts;
using GitHubAccelerator.Core.Infrastructure;
using GitHubAccelerator.Core.Models;
using GitHubAccelerator.Core.Probing;
using GitHubAccelerator.Core.Services;

var command = (args.FirstOrDefault() ?? "help").ToLowerInvariant();
var logger = new ConsoleLogger();
var http = new HttpClient(new SocketsHttpHandler { UseProxy = false })
{
    Timeout = Timeout.InfiniteTimeSpan,
};
var config = ConfigStore.Load(AppPaths.ConfigPath);
var hosts = new HostsFileManager(AppPaths.HostsPath, AppPaths.BackupDirectory, logger);
var service = new AcceleratorService(
    new DohIpResolver(http, logger),
    new IpProbe(),
    hosts,
    new DnsFlushService(logger),
    new HttpVerifier(http, logger),
    logger,
    config);

switch (command)
{
    case "probe":
    {
        Console.WriteLine("正在解析候选 IP 并测速（约 5–15 秒）...");
        var outcomes = await service.ProbeAllAsync(new ConsoleProgress(), CancellationToken.None);
        PrintOutcomes(outcomes);
        var github = outcomes.FirstOrDefault(outcome => outcome.Domain.Host == "github.com");
        return github?.IsAccelerated == true ? 0 : 1;
    }

    case "verify":
    {
        var checks = await new HttpVerifier(http, logger).VerifyAsync(CancellationToken.None);
        Console.WriteLine($"{"检查项",-62} {"结果",-6} {"HTTP",-6} 说明");
        foreach (var check in checks)
        {
            Console.WriteLine($"{check.Url,-62} {(check.Success ? "OK" : "失败"),-6} {check.StatusCode?.ToString() ?? "-",-6} {check.Error}");
        }

        return checks.Any(check => check.Url.Contains("github.com/robots.txt") && check.Success) ? 0 : 1;
    }

    case "status":
    {
        var enabled = hosts.IsManagedBlockPresent();
        Console.WriteLine(enabled ? "加速状态：已开启（hosts 中存在托管块）" : "加速状态：未开启");
        foreach (var entry in hosts.ReadManagedEntries())
        {
            Console.WriteLine($"  {entry.Address} {entry.Host}");
        }

        return 0;
    }

    case "apply":
    {
        Console.WriteLine("正在开启加速（需要管理员权限）...");
        var result = await service.EnableAsync(new ConsoleProgress(), CancellationToken.None);
        PrintResult(result);
        return result.Succeeded ? 0 : 1;
    }

    case "restore":
    {
        var result = await hosts.RestoreAsync(CancellationToken.None);
        if (result.Success)
        {
            Console.WriteLine(result.Changed ? "已移除 hosts 托管块。" : "hosts 中没有托管块，无需还原。");
        }
        else
        {
            Console.WriteLine($"还原失败：{result.Error}");
        }

        return result.Success ? 0 : 1;
    }

    default:
        Console.WriteLine("""
            GitHub 加速器诊断工具

            用法: GitHubAccelerator.Cli <command>

            commands:
              probe     解析候选 IP 并实测 TCP/TLS，输出每个域名的结果（无需管理员）
              verify    通过 HTTP 验证 GitHub 连通性
              status    显示 hosts 托管块状态
              apply     开启加速并写入 hosts（需要管理员）
              restore   移除 hosts 托管块（需要管理员）
            """);
        return command == "help" ? 0 : 1;
}

static void PrintOutcomes(IReadOnlyList<DomainProbeOutcome> outcomes)
{
    Console.WriteLine();
    Console.WriteLine($"{"域名",-36} {"状态",-12} {"IP",-22} {"延迟",-8} 说明");
    Console.WriteLine(new string('-', 100));
    foreach (var outcome in outcomes)
    {
        var state = outcome.State switch
        {
            ProbeState.Ok => "OK",
            ProbeState.TlsFailed => "TLS 失败",
            ProbeState.TcpFailed => "不可达",
            ProbeState.SshBannerOk => "SSH OK",
            ProbeState.SshFailed => "SSH 失败",
            _ => outcome.State.ToString(),
        };
        var ip = outcome.SelectedAddress?.ToString() ?? "-";
        var latency = outcome.LatencyMs is null ? "-" : $"{outcome.LatencyMs}ms";
        Console.WriteLine($"{outcome.Domain.Host,-36} {state,-12} {ip,-22} {latency,-8} {outcome.Message}");
    }

    Console.WriteLine();
}

static void PrintResult(AccelerationResult result)
{
    PrintOutcomes(result.Outcomes);
    if (result.Verification is not null)
    {
        Console.WriteLine("验证结果：");
        foreach (var check in result.Verification)
        {
            Console.WriteLine($"  {(check.Success ? "OK" : "失败")}  {check.Url}  {check.StatusCode?.ToString() ?? ""} {check.Error}");
        }
    }

    Console.WriteLine();
    Console.WriteLine(result.Succeeded
        ? (result.PartiallySucceeded ? "结果：部分成功（github.com 未加速，请查看上表）" : "结果：成功")
        : $"结果：失败 - {result.Error}");
}

internal sealed class ConsoleLogger : IAppLogger
{
    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message) => Write("ERROR", message);

    private static void Write(string level, string message) =>
        Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] [{level}] {message}");
}

internal sealed class ConsoleProgress : IProgress<AccelerationProgress>
{
    private readonly object _lock = new();
    private string? _lastStage;

    public void Report(AccelerationProgress value)
    {
        lock (_lock)
        {
            if (value.Stage != _lastStage)
            {
                _lastStage = value.Stage;
                Console.WriteLine($"  {value.Stage}...");
            }
        }
    }
}
