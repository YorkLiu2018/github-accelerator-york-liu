using System.Net;
using System.Text;
using GitHubAccelerator.Core.Hosts;
using GitHubAccelerator.Core.Infrastructure;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Tests;

public class HostsFileManagerTests : IDisposable
{
    private static readonly HostsEntry[] Entries =
    {
        new("github.com", IPAddress.Parse("140.82.112.3")),
        new("api.github.com", IPAddress.Parse("20.205.243.168")),
    };

    private readonly string _root;
    private readonly string _hostsPath;
    private readonly string _backupDirectory;

    public HostsFileManagerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ghaccel-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _hostsPath = Path.Combine(_root, "hosts");
        _backupDirectory = Path.Combine(_root, "backups");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task ApplyWritesManagedBlockAndCreatesBackup()
    {
        var original = Encoding.UTF8.GetBytes("# original\r\n127.0.0.1 localhost\r\n");
        await File.WriteAllBytesAsync(_hostsPath, original);
        var manager = CreateManager();

        var result = await manager.ApplyAsync(Entries, CancellationToken.None);

        Assert.True(result.Success, result.Error);
        var text = await File.ReadAllTextAsync(_hostsPath);
        Assert.True(HostsFileComposer.ContainsManagedBlock(text));
        Assert.Contains("140.82.112.3 github.com", text);
        var backups = Directory.GetFiles(_backupDirectory, "hosts-*.bak");
        Assert.Single(backups);
        Assert.Equal(original, await File.ReadAllBytesAsync(backups[0]));
    }

    [Fact]
    public async Task RestorePreservesCrlfContent()
    {
        await AssertRoundTripAsync(Encoding.UTF8.GetBytes("a\r\nb\r\n"));
    }

    [Fact]
    public async Task RestorePreservesLfContentWithoutTrailingNewline()
    {
        await AssertRoundTripAsync(Encoding.UTF8.GetBytes("a\nb"));
    }

    [Fact]
    public async Task RestorePreservesUtf8Bom()
    {
        var bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble();
        await AssertRoundTripAsync(bom.Concat(Encoding.UTF8.GetBytes("bom\r\nline\r\n")).ToArray());
    }

    [Fact]
    public async Task RestorePreservesLatin1Bytes()
    {
        await AssertRoundTripAsync(Encoding.Latin1.GetBytes("café\r\n140.82.1.1 github.com\r\n"));
    }

    [Fact]
    public async Task RestoreRemovesManagedBlockAndKeepsOriginalConflictLines()
    {
        const string originalText = "140.82.1.1 github.com\r\n# keep\r\n";
        var original = Encoding.UTF8.GetBytes(originalText);
        await File.WriteAllBytesAsync(_hostsPath, original);
        var manager = CreateManager();
        await manager.ApplyAsync(Entries, CancellationToken.None);

        var applied = await File.ReadAllTextAsync(_hostsPath);
        Assert.Contains(HostsFileComposer.DisabledPrefix, applied);

        var result = await manager.RestoreAsync(CancellationToken.None);

        Assert.True(result.Success, result.Error);
        Assert.True(result.Changed);
        Assert.Equal(original, await File.ReadAllBytesAsync(_hostsPath));
    }

    [Fact]
    public async Task RestoreWhenNoBlockExistsIsANoOp()
    {
        var original = Encoding.UTF8.GetBytes("127.0.0.1 localhost\r\n");
        await File.WriteAllBytesAsync(_hostsPath, original);
        var manager = CreateManager();

        var result = await manager.RestoreAsync(CancellationToken.None);

        Assert.True(result.Success, result.Error);
        Assert.False(result.Changed);
        Assert.Equal(original, await File.ReadAllBytesAsync(_hostsPath));
        Assert.False(manager.IsManagedBlockPresent());
    }

    [Fact]
    public async Task ApplyKeepsAtMostTenBackups()
    {
        await File.WriteAllTextAsync(_hostsPath, "# original\r\n");
        var manager = CreateManager();

        for (var i = 0; i < 12; i++)
        {
            var result = await manager.ApplyAsync(Entries, CancellationToken.None);
            Assert.True(result.Success, result.Error);
        }

        Assert.Equal(10, Directory.GetFiles(_backupDirectory, "hosts-*.bak").Length);
    }

    [Fact]
    public async Task ApplyFailsWithoutChangingFileWhenHostsIsLocked()
    {
        var original = Encoding.UTF8.GetBytes("127.0.0.1 localhost\r\n");
        await File.WriteAllBytesAsync(_hostsPath, original);
        var manager = CreateManager();

        using (new FileStream(_hostsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = await manager.ApplyAsync(Entries, CancellationToken.None);
            Assert.False(result.Success);
            Assert.False(string.IsNullOrWhiteSpace(result.Error));
        }

        Assert.Equal(original, await File.ReadAllBytesAsync(_hostsPath));
    }

    private async Task AssertRoundTripAsync(byte[] original)
    {
        await File.WriteAllBytesAsync(_hostsPath, original);
        var manager = CreateManager();

        var apply = await manager.ApplyAsync(Entries, CancellationToken.None);
        Assert.True(apply.Success, apply.Error);
        Assert.True(manager.IsManagedBlockPresent());

        var restore = await manager.RestoreAsync(CancellationToken.None);
        Assert.True(restore.Success, restore.Error);
        Assert.Equal(original, await File.ReadAllBytesAsync(_hostsPath));
    }

    private HostsFileManager CreateManager() =>
        new(_hostsPath, _backupDirectory, NullLogger.Instance);
}
