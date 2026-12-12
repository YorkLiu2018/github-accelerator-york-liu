using System.Net;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GitHubAccelerator.App.ViewModels;
using GitHubAccelerator.Core.Hosts;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.App.Tests;

public class MainWindowSwitchTests
{
    [Fact]
    public void SwitchTrackReflectsEnableAndDisableTransitions()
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

            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));

            var window = new MainWindow(harness.ViewModel);
            try
            {
                window.Show();
                window.UpdateLayout();

                var button = Assert.IsType<Button>(window.FindName("PowerSwitch"));
                button.ApplyTemplate();
                var track = Assert.IsType<Border>(button.Template.FindName("Track", button));
                var stateLabel = Assert.IsType<TextBlock>(button.Template.FindName("StateLabel", button));

                AssertSwitch(track, stateLabel, enabled: true);

                ExecuteAndWait(dispatcher, harness.ViewModel.ToggleCommand);
                window.UpdateLayout();
                Assert.False(harness.ViewModel.IsEnabled);
                AssertSwitch(track, stateLabel, enabled: false);

                ExecuteAndWait(dispatcher, harness.ViewModel.ToggleCommand);
                window.UpdateLayout();
                Assert.True(harness.ViewModel.IsEnabled);
                AssertSwitch(track, stateLabel, enabled: true);
            }
            finally
            {
                window.AllowClose = true;
                window.Close();
                app.Shutdown();
            }
        });
    }

    private static void AssertSwitch(Border track, TextBlock stateLabel, bool enabled)
    {
        var expectedColor = enabled
            ? Color.FromRgb(0x2E, 0xA0, 0x43)
            : Color.FromRgb(0x21, 0x26, 0x2D);
        Assert.Equal(expectedColor, Assert.IsType<SolidColorBrush>(track.Background).Color);
        Assert.Equal(enabled ? "开" : "关", stateLabel.Text);
    }

    private static void ExecuteAndWait(Dispatcher dispatcher, System.Windows.Input.ICommand command)
    {
        var frame = new DispatcherFrame();
        Task? execution = null;

        dispatcher.BeginInvoke(new Action(() =>
        {
            command.Execute(null);
            execution = Assert.IsType<AsyncRelayCommand>(command).ExecutionTask;
            execution!.ContinueWith(
                _ => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)),
                TaskScheduler.Default);
        }));

        Dispatcher.PushFrame(frame);

        Assert.NotNull(execution);
        execution!.GetAwaiter().GetResult();
    }
}
