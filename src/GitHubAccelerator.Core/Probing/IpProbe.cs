using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Probing;

public sealed class IpProbe : IIpProbe
{
    private static readonly TimeSpan TcpTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan TlsTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan Port22Timeout = TimeSpan.FromSeconds(1.5);

    public Task<IpProbeResult> ProbeHttpsAsync(DomainSpec domain, IPAddress ip, CancellationToken ct) =>
        domain.Kind == DomainKind.Ssh ? ProbeSshAsync(domain, ip, ct) : ProbeTlsAsync(domain, ip, ct);

    public async Task<bool> ProbePort22Async(IPAddress ip, CancellationToken ct)
    {
        try
        {
            using var tcp = new TcpClient(ip.AddressFamily);
            await ConnectAsync(tcp, ip, 22, Port22Timeout, ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            return false;
        }
    }

    private static async Task<IpProbeResult> ProbeTlsAsync(
        DomainSpec domain,
        IPAddress ip,
        CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        TcpClient? tcp = null;
        try
        {
            tcp = new TcpClient(ip.AddressFamily);
            await ConnectAsync(tcp, ip, 443, TcpTimeout, ct).ConfigureAwait(false);
            var tcpMs = stopwatch.ElapsedMilliseconds;
            var tlsWatch = Stopwatch.StartNew();

            try
            {
                using var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
                using var tlsCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                tlsCts.CancelAfter(TlsTimeout);

                await ssl.AuthenticateAsClientAsync(
                        new SslClientAuthenticationOptions { TargetHost = domain.Host },
                        tlsCts.Token)
                    .ConfigureAwait(false);

                var tlsMs = tlsWatch.ElapsedMilliseconds;
                return new IpProbeResult(domain.Host, ip, ProbeState.Ok, tcpMs, tlsMs, tcpMs + tlsMs);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return TlsFailed(domain.Host, ip, tcpMs, tlsWatch.ElapsedMilliseconds);
            }
            catch (Exception ex) when (ex is AuthenticationException or IOException or SocketException)
            {
                return TlsFailed(domain.Host, ip, tcpMs, tlsWatch.ElapsedMilliseconds);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return TcpFailed(domain.Host, ip, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            return TcpFailed(domain.Host, ip, stopwatch.ElapsedMilliseconds);
        }
        finally
        {
            tcp?.Dispose();
        }
    }

    private static async Task<IpProbeResult> ProbeSshAsync(
        DomainSpec domain,
        IPAddress ip,
        CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var tcp = new TcpClient(ip.AddressFamily);
            await ConnectAsync(tcp, ip, 443, TcpTimeout, ct).ConfigureAwait(false);

            var buffer = new byte[64];
            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            readCts.CancelAfter(TlsTimeout);
            var read = await tcp.GetStream().ReadAsync(buffer.AsMemory(), readCts.Token).ConfigureAwait(false);
            var elapsed = stopwatch.ElapsedMilliseconds;
            var banner = Encoding.ASCII.GetString(buffer, 0, read);
            var state = banner.StartsWith("SSH-", StringComparison.Ordinal)
                ? ProbeState.SshBannerOk
                : ProbeState.SshFailed;
            return new IpProbeResult(domain.Host, ip, state, elapsed, 0, elapsed);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new IpProbeResult(domain.Host, ip, ProbeState.SshFailed, stopwatch.ElapsedMilliseconds, 0, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            return new IpProbeResult(domain.Host, ip, ProbeState.SshFailed, stopwatch.ElapsedMilliseconds, 0, stopwatch.ElapsedMilliseconds);
        }
    }

    private static async Task ConnectAsync(
        TcpClient client,
        IPAddress ip,
        int port,
        TimeSpan timeout,
        CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        await client.ConnectAsync(ip, port, cts.Token).ConfigureAwait(false);
    }

    private static IpProbeResult TlsFailed(string host, IPAddress ip, long tcpMs, long tlsMs) =>
        new(host, ip, ProbeState.TlsFailed, tcpMs, tlsMs, tcpMs + tlsMs);

    private static IpProbeResult TcpFailed(string host, IPAddress ip, long tcpMs) =>
        new(host, ip, ProbeState.TcpFailed, tcpMs, 0, tcpMs);
}
