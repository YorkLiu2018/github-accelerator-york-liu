using System.Globalization;
using System.Text;

namespace GitHubAccelerator.Core.Infrastructure;

public sealed class FileLogger : IAppLogger
{
    private readonly string _directory;
    private readonly object _lock = new();

    public FileLogger(string directory, int retentionDays = 7)
    {
        _directory = directory;
        TryCleanup(retentionDays);
    }

    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message) => Write("ERROR", message);

    private void Write(string level, string message)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            var now = DateTime.Now;
            var line = $"[{now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}{Environment.NewLine}";
            lock (_lock)
            {
                File.AppendAllText(
                    Path.Combine(_directory, $"{now:yyyy-MM-dd}.log"),
                    line,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (NotSupportedException)
        {
        }
    }

    private void TryCleanup(int retentionDays)
    {
        try
        {
            if (!Directory.Exists(_directory))
            {
                return;
            }

            var cutoff = DateTime.Today.AddDays(-retentionDays);
            foreach (var file in Directory.GetFiles(_directory, "*.log"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (DateTime.TryParseExact(
                        name,
                        "yyyy-MM-dd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var date)
                    && date < cutoff)
                {
                    File.Delete(file);
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
