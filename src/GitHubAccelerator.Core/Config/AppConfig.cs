namespace GitHubAccelerator.Core.Config;

public sealed record AppConfig
{
    public bool EnableIpv6 { get; set; } = true;

    public bool AutoRefreshEnabled { get; set; } = true;

    public int AutoRefreshMinutes { get; set; } = 30;

    public bool MinimizeToTrayOnClose { get; set; } = true;
}
