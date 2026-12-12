using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GitHubAccelerator.Core.Hosts;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.App.Tests;

public class MainWindowSwitchTests
{
    [Fact]
    public void SwitchTrackTurnsGreenWhenAccelerationIsEnabled()
    {
        TestHelpers.RunSta(() =>
        {
            var managed = HostsFileComposer.Apply(
                "# base\r\n",
                new[] { new HostsEntry("github.com", IPAddress.Parse("140.82.112.3")) },
                DateTimeOffset.Now);

            using var harness = new VmHarness(managed);
            Assert.True(harness.ViewModel.IsEnabled);

            var app = new GitHubAccelerator.App.App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var window = new MainWindow(harness.ViewModel);
            try
            {
                window.Show();
                window.UpdateLayout();

                var button = Assert.IsType<Button>(window.FindName("PowerSwitch"));
                button.ApplyTemplate();
                var track = Assert.IsType<Border>(button.Template.FindName("Track", button));
                var brush = Assert.IsType<SolidColorBrush>(track.Background);
                Assert.Equal(Color.FromRgb(0x2E, 0xA0, 0x43), brush.Color);
            }
            finally
            {
                window.AllowClose = true;
                window.Close();
                app.Shutdown();
            }
        });
    }
}
