using GitHubAccelerator.Core.Infrastructure;

namespace GitHubAccelerator.App.ViewModels;

public sealed class ObservableLogger : IAppLogger
{
    private readonly IAppLogger _inner;

    public ObservableLogger(IAppLogger inner) => _inner = inner;

    public event Action<string>? Logged;

    public void Info(string message)
    {
        _inner.Info(message);
        Logged?.Invoke($"[{DateTime.Now:HH:mm:ss}] {message}");
    }

    public void Warn(string message)
    {
        _inner.Warn(message);
        Logged?.Invoke($"[{DateTime.Now:HH:mm:ss}] {message}");
    }

    public void Error(string message)
    {
        _inner.Error(message);
        Logged?.Invoke($"[{DateTime.Now:HH:mm:ss}] {message}");
    }
}
