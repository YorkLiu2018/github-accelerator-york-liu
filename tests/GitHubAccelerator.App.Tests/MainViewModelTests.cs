using System.IO;
using System.Net;
using GitHubAccelerator.App.ViewModels;

namespace GitHubAccelerator.App.Tests;

public class MainViewModelTests
{
    [Fact]
    public async Task RestoreCommandRecoversDisabledLinesWhenNoManagedBlockIsPresent()
    {
        const string initial = "#!GHACCEL_DISABLED! 140.82.1.1 github.com\r\n";
        using var harness = new VmHarness(initial);
        Assert.False(harness.ViewModel.IsEnabled);

        harness.ViewModel.RestoreCommand.Execute(null);
        var command = Assert.IsType<AsyncRelayCommand>(harness.ViewModel.RestoreCommand);
        Assert.NotNull(command.ExecutionTask);
        await command.ExecutionTask!;

        Assert.Equal("140.82.1.1 github.com\r\n", File.ReadAllText(harness.HostsPath));
        Assert.Equal(1, harness.Flush.Calls);
    }

    [Fact]
    public async Task FailedEnableDoesNotRenderDomainsAsAccelerated()
    {
        using var harness = new VmHarness();
        harness.Resolver.Answers["github.com"] = new[] { IPAddress.Parse("140.82.112.3") };

        using (new FileStream(harness.HostsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            harness.ViewModel.ToggleCommand.Execute(null);
            var command = Assert.IsType<AsyncRelayCommand>(harness.ViewModel.ToggleCommand);
            Assert.NotNull(command.ExecutionTask);
            await command.ExecutionTask!;
        }

        Assert.False(harness.ViewModel.IsEnabled);
        Assert.DoesNotContain(harness.ViewModel.Domains, row => row.StateKind == "Ok");
        Assert.Contains(harness.ViewModel.Domains, row => row.StateText == "未加速");
    }
}
