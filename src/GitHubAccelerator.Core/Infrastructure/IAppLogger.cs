namespace GitHubAccelerator.Core.Infrastructure;

public interface IAppLogger
{
    void Info(string message);
    void Warn(string message);
    void Error(string message);
}

public sealed class NullLogger : IAppLogger
{
    public static readonly NullLogger Instance = new();

    private NullLogger()
    {
    }

    public void Info(string message)
    {
    }

    public void Warn(string message)
    {
    }

    public void Error(string message)
    {
    }
}
