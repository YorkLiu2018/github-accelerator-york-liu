namespace GitHubAccelerator.Core.Infrastructure;

public static class AppPaths
{
    public static string ProgramDataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "GitHubAccelerator");

    public static string ConfigPath => Path.Combine(ProgramDataRoot, "config.json");

    public static string BackupDirectory => Path.Combine(ProgramDataRoot, "backups");

    public static string LogDirectory => Path.Combine(ProgramDataRoot, "logs");

    public static string LocalAppDataLogDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GitHubAccelerator",
        "logs");

    public static string HostsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System),
        "drivers",
        "etc",
        "hosts");
}
