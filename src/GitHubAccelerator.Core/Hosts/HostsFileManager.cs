using System.Text;
using GitHubAccelerator.Core.Infrastructure;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Hosts;

public sealed record HostsApplyResult(bool Success, string? Error, string? BackupPath);

public sealed record HostsRestoreResult(bool Success, bool Changed, string? Error);

public sealed class HostsFileManager
{
    private const int MaxBackups = 10;

    private readonly string _hostsPath;
    private readonly string _backupDirectory;
    private readonly IAppLogger _logger;

    public HostsFileManager(string hostsPath, string backupDirectory, IAppLogger logger)
    {
        _hostsPath = hostsPath;
        _backupDirectory = backupDirectory;
        _logger = logger;
    }

    public Task<HostsApplyResult> ApplyAsync(IReadOnlyList<HostsEntry> entries, CancellationToken ct) =>
        Task.Run(() => ApplyCore(entries), ct);

    public Task<HostsRestoreResult> RestoreAsync(CancellationToken ct) =>
        Task.Run(RestoreCore, ct);

    public bool IsManagedBlockPresent()
    {
        try
        {
            return File.Exists(_hostsPath) && HostsFileComposer.ContainsManagedBlock(ReadText().Text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public IReadOnlyList<HostsEntry> ReadManagedEntries()
    {
        try
        {
            return File.Exists(_hostsPath)
                ? HostsFileComposer.ReadManagedEntries(ReadText().Text)
                : Array.Empty<HostsEntry>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<HostsEntry>();
        }
    }

    private HostsApplyResult ApplyCore(IReadOnlyList<HostsEntry> entries)
    {
        try
        {
            var file = ReadText();
            var updated = HostsFileComposer.Apply(file.Text, entries, DateTimeOffset.Now);

            string? backupPath = null;
            if (File.Exists(_hostsPath))
            {
                backupPath = CreateBackup();
            }

            WriteAtomic(updated, file.Encoding, file.HasBom);
            _logger.Info($"已写入 {entries.Count} 条 hosts 记录（备份：{backupPath ?? "无"}）");
            return new HostsApplyResult(true, null, backupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.Error($"写入 hosts 失败: {ex.Message}");
            return new HostsApplyResult(false, ex.Message, null);
        }
    }

    private HostsRestoreResult RestoreCore()
    {
        try
        {
            var file = ReadText();
            var restored = HostsFileComposer.RemoveManagedBlock(file.Text, out var changed);
            if (!changed)
            {
                return new HostsRestoreResult(true, false, null);
            }

            WriteAtomic(restored, file.Encoding, file.HasBom);
            _logger.Info("已移除托管 hosts 块");
            return new HostsRestoreResult(true, true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.Error($"还原 hosts 失败: {ex.Message}");
            return new HostsRestoreResult(false, false, ex.Message);
        }
    }

    private (string Text, Encoding Encoding, bool HasBom) ReadText()
    {
        if (!File.Exists(_hostsPath))
        {
            return (string.Empty, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), false);
        }

        var bytes = File.ReadAllBytes(_hostsPath);
        var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var offset = hasBom ? 3 : 0;

        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return (strictUtf8.GetString(bytes, offset, bytes.Length - offset), new UTF8Encoding(false), hasBom);
        }
        catch (DecoderFallbackException)
        {
            return (Encoding.Latin1.GetString(bytes), Encoding.Latin1, false);
        }
    }

    private void WriteAtomic(string text, Encoding encoding, bool hasBom)
    {
        var directory = Path.GetDirectoryName(_hostsPath)!;
        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, "hosts.ghaccel-" + Guid.NewGuid().ToString("N") + ".tmp");

        var body = encoding.GetBytes(text);
        byte[] payload;
        if (hasBom)
        {
            payload = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(body).ToArray();
        }
        else
        {
            payload = body;
        }

        File.WriteAllBytes(tempPath, payload);
        try
        {
            if (File.Exists(_hostsPath))
            {
                File.Replace(tempPath, _hostsPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, _hostsPath);
            }
        }
        catch
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (IOException)
            {
            }

            throw;
        }
    }

    private string CreateBackup()
    {
        Directory.CreateDirectory(_backupDirectory);
        var path = Path.Combine(_backupDirectory, $"hosts-{DateTime.Now:yyyyMMdd-HHmmss-fff}.bak");
        var suffix = 1;
        while (File.Exists(path))
        {
            path = Path.Combine(_backupDirectory, $"hosts-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{suffix++}.bak");
        }

        File.Copy(_hostsPath, path);
        PruneBackups();
        return path;
    }

    private void PruneBackups()
    {
        var expired = Directory.GetFiles(_backupDirectory, "hosts-*.bak")
            .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase)
            .Skip(MaxBackups)
            .ToList();

        foreach (var path in expired)
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
