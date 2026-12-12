using GitHubAccelerator.Core.Infrastructure;

namespace GitHubAccelerator.Core.Tests;

public class FileLoggerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ghaccel-log-" + Guid.NewGuid().ToString("N"));

    public FileLoggerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void WritesMessagesToTodaysLogFile()
    {
        var logger = new FileLogger(_root);

        logger.Info("hello-info");
        logger.Warn("hello-warn");

        var log = File.ReadAllText(Path.Combine(_root, $"{DateTime.Now:yyyy-MM-dd}.log"));
        Assert.Contains("hello-info", log);
        Assert.Contains("hello-warn", log);
        Assert.Contains("[WARN]", log);
    }

    [Fact]
    public void DeletesLogsOlderThanRetentionPeriod()
    {
        var old = Path.Combine(_root, $"{DateTime.Now.AddDays(-8):yyyy-MM-dd}.log");
        var fresh = Path.Combine(_root, $"{DateTime.Now.AddDays(-1):yyyy-MM-dd}.log");
        File.WriteAllText(old, "old");
        File.WriteAllText(fresh, "fresh");

        _ = new FileLogger(_root, retentionDays: 7);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
    }

    [Fact]
    public void DoesNotThrowWhenLogDirectoryIsInvalid()
    {
        var filePath = Path.Combine(_root, "not-a-directory");
        File.WriteAllText(filePath, "x");
        var logger = new FileLogger(filePath);

        var exception = Record.Exception(() => logger.Info("boom"));

        Assert.Null(exception);
    }
}
