using GitHubAccelerator.Core.Config;

namespace GitHubAccelerator.Core.Tests;

public class ConfigStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ghaccel-config-" + Guid.NewGuid().ToString("N"));

    public ConfigStoreTests() => Directory.CreateDirectory(_root);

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
    public void LoadMissingFileReturnsDefaults()
    {
        var config = ConfigStore.Load(Path.Combine(_root, "missing.json"));

        Assert.Equal(new AppConfig(), config);
    }

    [Fact]
    public void SaveThenLoadRoundTrips()
    {
        var path = Path.Combine(_root, "config.json");
        var config = new AppConfig
        {
            EnableIpv6 = false,
            AutoRefreshEnabled = false,
            AutoRefreshMinutes = 60,
            MinimizeToTrayOnClose = false,
        };

        ConfigStore.Save(path, config);
        var loaded = ConfigStore.Load(path);

        Assert.Equal(config, loaded);
    }

    [Fact]
    public void LoadCorruptJsonReturnsDefaults()
    {
        var path = Path.Combine(_root, "config.json");
        File.WriteAllText(path, "{ this is not json ");

        var config = ConfigStore.Load(path);

        Assert.Equal(new AppConfig(), config);
    }

    [Fact]
    public void DefaultsMatchTheSpec()
    {
        var config = new AppConfig();

        Assert.True(config.EnableIpv6);
        Assert.True(config.AutoRefreshEnabled);
        Assert.Equal(30, config.AutoRefreshMinutes);
        Assert.True(config.MinimizeToTrayOnClose);
    }
}
